using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Landis.Core;
using Landis.SpatialModeling;

namespace Landis.Library.DensityCohorts
{
    /// <summary>
    /// How much tree mortality is written out (the MortalityLog input parameter).
    /// </summary>
    public enum MortalityLogMode
    {
        /// <summary>No mortality output.</summary>
        None,
        /// <summary>One row per timestep, ecoregion, species and cause (Density_Mortality_Summary.csv). The default.</summary>
        Summary,
        /// <summary>One row per cohort, timestep and cause (Density_Mortality_Log.csv), as before.</summary>
        Cohort
    }

    /// <summary>
    /// Records trees killed by natural mortality, self-thinning, FVS-style mortality and
    /// disturbances, and writes them in the chosen form.
    /// </summary>
    public static class MortalityLog
    {
        public const string SummaryFileName = "Density_Mortality_Summary.csv";
        private const int CohortRowsPerWrite = 100000;

        private static readonly object sync = new object();
        private static string summaryPath;
        private static int[] activeSitesByEcoregion;
        private static double cellHa;
        //  [time, ecoregion name, species name, cause, diameter class] -> dead trees, dead basal
        //  area (m2). Without size classes the class is always 0 and is not written.
        private static readonly Dictionary<Tuple<int, string, string, string, int>, double[]> totals =
            new Dictionary<Tuple<int, string, string, string, int>, double[]>();
        private static readonly List<SummaryLogMortality> pendingRows = new List<SummaryLogMortality>();

        public static MortalityLogMode Mode { get; private set; } = MortalityLogMode.None;

        /// <summary>Split the summary by diameter class (the MortalitySizeClasses parameter)?</summary>
        public static bool SizeClasses { get; private set; }

        /// <summary>Parses the MortalityLog parameter (None, Summary or Cohort; case ignored).</summary>
        public static MortalityLogMode Parse(string value)
        {
            MortalityLogMode mode;
            if (string.IsNullOrWhiteSpace(value) || !Enum.TryParse(value.Trim(), true, out mode))
                throw new ArgumentException("MortalityLog must be None, Summary or Cohort; found \"" + value + "\"");
            return mode;
        }

        /// <summary>
        /// Starts the log. In Cohort mode the Density_Mortality_Log.csv table must already be
        /// set up (MetadataHandler.InitializeMetadata with makeTable true).
        /// </summary>
        public static void Initialize(MortalityLogMode mode)
        {
            Initialize(mode, false);
        }

        /// <summary>
        /// Starts the log. With sizeClasses, the summary has a row for each diameter class
        /// (DiameterClasses) of the dead trees; the other modes are not affected.
        /// </summary>
        public static void Initialize(MortalityLogMode mode, bool sizeClasses)
        {
            Mode = mode;
            SizeClasses = sizeClasses;
            ICore core = EcoregionData.ModelCore;
            cellHa = core.CellLength * core.CellLength / 10000.0;
            activeSitesByEcoregion = new int[core.Ecoregions.Count];
            foreach (ActiveSite site in core.Landscape)
                activeSitesByEcoregion[core.Ecoregion[site].Index]++;

            if (mode == MortalityLogMode.Summary)
            {
                summaryPath = Path.GetFullPath(SummaryFileName);
                File.WriteAllText(summaryPath,
                    "Time,EcoName,Species,MortalityCause," + (sizeClasses ? "MinDBH_cm," : "") + "DeadTrees,DeadTreesPerHa,DeadBasalAreaM2PerHa" + Environment.NewLine);
            }
        }

        /// <summary>Records trees of a cohort that died. Call before the cohort is changed or removed.</summary>
        public static void Record(SiteCohorts siteCohorts, ICohort cohort, int deadTrees, string cause)
        {
            if (Mode == MortalityLogMode.None || deadTrees <= 0 || siteCohorts == null)
                return;

            int time = EcoregionData.ModelCore.CurrentTime;
            lock (sync)
            {
                if (Mode == MortalityLogMode.Summary)
                {
                    var key = Tuple.Create(time, siteCohorts.Ecoregion.Name, cohort.Species.Name, cause,
                                           SizeClasses ? DiameterClasses.IndexOf(cohort.Diameter) : 0);
                    double[] t;
                    if (!totals.TryGetValue(key, out t))
                        totals[key] = t = new double[2];
                    double dM = cohort.Diameter / 100.0;
                    t[0] += deadTrees;
                    t[1] += Math.PI / 4.0 * dM * dM * deadTrees;
                }
                else
                {
                    pendingRows.Add(new SummaryLogMortality
                    {
                        Time = time,
                        SiteIndex = siteCohorts.Site.DataIndex,
                        EcoName = siteCohorts.Ecoregion.Name,
                        Species = cohort.Species.Name,
                        Age = cohort.Age,
                        TreeNumber = deadTrees,
                        Diameter = Math.Round(cohort.Diameter, 1),
                        MortalityCause = cause
                    });
                    if (pendingRows.Count >= CohortRowsPerWrite)
                        WriteCohortRows();
                }
            }
        }

        /// <summary>Writes what has been recorded so far. Called by the succession extension.</summary>
        public static void Flush()
        {
            lock (sync)
            {
                if (Mode == MortalityLogMode.Cohort)
                    WriteCohortRows();
                else if (Mode == MortalityLogMode.Summary && totals.Count > 0)
                {
                    ICore core = EcoregionData.ModelCore;
                    Dictionary<string, int> ecoIndex = core.Ecoregions.ToDictionary(e => e.Name, e => e.Index);
                    using (StreamWriter w = new StreamWriter(summaryPath, true))
                    {
                        foreach (var kv in totals.OrderBy(k => k.Key.Item1).ThenBy(k => k.Key.Item2)
                                                 .ThenBy(k => k.Key.Item3).ThenBy(k => k.Key.Item4)
                                                 .ThenBy(k => k.Key.Item5))
                        {
                            double ha = activeSitesByEcoregion[ecoIndex[kv.Key.Item2]] * cellHa;
                            w.WriteLine(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                                "{0},{1},{2},{3},{4}{5},{6:0.####},{7:0.######}",
                                kv.Key.Item1, kv.Key.Item2, kv.Key.Item3, kv.Key.Item4,
                                SizeClasses ? DiameterClasses.Lower(kv.Key.Item5).ToString(System.Globalization.CultureInfo.InvariantCulture) + "," : "",
                                kv.Value[0], ha > 0 ? kv.Value[0] / ha : 0, ha > 0 ? kv.Value[1] / ha : 0));
                        }
                    }
                    totals.Clear();
                }
            }
        }

        private static void WriteCohortRows()
        {
            //  Appended directly in the table's format: MetadataTable.WriteToFile got much
            //  slower as batches grew.
            if (pendingRows.Count > 0 && SiteVars.summaryLogMortality != null)
            {
                var inv = System.Globalization.CultureInfo.InvariantCulture;
                using (StreamWriter w = new StreamWriter(SiteVars.summaryLogMortality.FilePath, true))
                {
                    w.NewLine = "\r\n";
                    foreach (SummaryLogMortality r in pendingRows)
                        w.WriteLine(string.Format(inv, "{0}, {1}, {2}, {3}, {4}, {5}, {6}, {7}, ",
                            r.Time, r.SiteIndex, r.EcoName, r.Species, r.Age, r.TreeNumber, r.Diameter, r.MortalityCause));
                }
            }
            pendingRows.Clear();
        }

        /// <summary>The cause written for trees killed by a disturbance: its type name, e.g. "disturbance:fire".</summary>
        public static string DisturbanceCause(ExtensionType disturbanceType)
        {
            return disturbanceType != null ? disturbanceType.Name : "Disturbance";
        }
    }
}
