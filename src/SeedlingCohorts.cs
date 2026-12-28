//  Optional seedling cohorts: trees below 1 inch (2.54 cm) DBH as a number per species and site,
//  with no DBH, age, biomass, basal area or relative density. Each succession step some
//  seedlings are recruited, as a new cohort of saplings starting at RecruitDBH; the rest
//  survive as seedlings or die. Without the input file nothing changes.
//
//  A site has three stages per species:
//    New          established this step from seed (or serotiny). One step later some can be
//                 recruited (NewRecruitment, by default none) and the survivors (NewSurvival) become established seedlings.
//    Established  the seedlings FIA counts (its tally has a minimum height); resprouts and the
//                 initial communities' trees below 2.54 cm start here.
//    Planted      planted seedlings, with their own survival and recruitment for one step;
//                 the survivors that are not recruited become established seedlings.
//
//  Recruitment over PeriodYears falls with the stand's basal area (m2/ha, start of the step):
//    Recruitment x ((max(BA, MinimumBA) + BAOffset) / (ReferenceBA + BAOffset)) ^ Exponent

using Landis.Core;
using Landis.SpatialModeling;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace Landis.Library.DensityCohorts
{
    public enum SeedlingStage { New = 0, Established = 1, Planted = 2 }

    /// <summary>Seedling parameters of one species. Rates are shares (0-1) per PeriodYears.</summary>
    public class SeedlingSpecies
    {
        public double Recruitment;         // established seedlings recruited, at the reference basal area
        public double Exponent;            // 0 or negative: change with basal area
        public double Survival;            // of established seedlings that are not recruited
        public double NewSurvival;         // new seedlings that become established (per succession step)
        public double PlantedSurvival;     // planted seedlings alive after PeriodYears
        public double PlantedRecruitment;  // share of those that are recruited, in the open
        public ushort RecruitAge;          // age given to a new sapling cohort
    }

    //-------------------------------------------------------------------------

    /// <summary>The seedlings of one site: trees per cell by stage and species.</summary>
    public class SeedlingPool
    {
        private readonly int[] trees;
        private readonly int species;

        public SeedlingPool(int speciesCount)
        {
            species = speciesCount;
            trees = new int[3 * speciesCount];
        }

        public SeedlingPool(SeedlingPool other)
        {
            species = other.species;
            trees = (int[])other.trees.Clone();
        }

        public int this[SeedlingStage stage, int speciesIndex]
        {
            get { return trees[(int)stage * species + speciesIndex]; }
            set { trees[(int)stage * species + speciesIndex] = Math.Max(0, value); }
        }

        public void Add(SeedlingStage stage, int speciesIndex, int number)
        {
            if (number > 0)
                this[stage, speciesIndex] = (int)Math.Min(int.MaxValue, (long)this[stage, speciesIndex] + number);
        }

        public int Total(int speciesIndex)
        {
            return (int)Math.Min(int.MaxValue, (long)trees[speciesIndex] + trees[species + speciesIndex] + trees[2 * species + speciesIndex]);
        }

        public long Total()
        {
            long total = 0;
            foreach (int n in trees)
                total += n;
            return total;
        }
    }

    //-------------------------------------------------------------------------

    public static class SeedlingCohorts
    {
        public const string LandisDataValue = "Seedling Cohort Parameters";
        public const string LogFile = "Density_Seedling_Log.csv";
        public const double SaplingDbhCm = 2.54;

        /// <summary>True when the input file is given.</summary>
        public static bool Enabled { get; private set; }

        public static double PeriodYears { get; private set; }
        /// <summary>DBH (cm) at which seedlings become saplings.</summary>
        public static double RecruitDbh { get; private set; }
        /// <summary>Recruitment of new seedlings one step after they came in, as a share of that of established ones.</summary>
        public static double NewRecruitment { get; private set; }
        /// <summary>Share of the step that new saplings grow after reaching RecruitDbh.</summary>
        public static double RecruitGrowthFraction { get; private set; }
        public static double BAOffset { get; private set; }
        public static double MinimumBA { get; private set; }
        public static double ReferenceBA { get; private set; }
        /// <summary>DBH (cm) a fire extension sees when it decides whether seedlings die.</summary>
        public static double FireDbh { get; private set; }
        /// <summary>Share of seedlings lost when a harvest removes all of a site's basal area.</summary>
        public static double HarvestLoss { get; private set; }

        private static SeedlingSpecies[] parameters;
        private static Random random = new Random();

        //  Trees since the last log row, by ecoregion and species
        private static double[,] recruited, died, disturbed;

        public static SeedlingSpecies Parameters(ISpecies species) { return parameters[species.Index]; }

        //---------------------------------------------------------------------

        /// <summary>Recruitment factor for a basal area (m2/ha): 1 at ReferenceBA.</summary>
        public static double BasalAreaFactor(SeedlingSpecies p, double basalArea)
        {
            return Math.Pow((Math.Max(basalArea, MinimumBA) + BAOffset) / (ReferenceBA + BAOffset), p.Exponent);
        }

        /// <summary>Share of established seedlings recruited over a number of years.</summary>
        public static double RecruitmentShare(SeedlingSpecies p, double basalArea, double years)
        {
            return OverYears(Math.Min(1.0, p.Recruitment * BasalAreaFactor(p, basalArea)), years);
        }

        private static double OverYears(double share, double years)
        {
            return years == PeriodYears ? share : 1.0 - Math.Pow(1.0 - share, years / PeriodYears);
        }

        private static int Draw(double expected)
        {
            int whole = (int)Math.Floor(expected);
            return random.NextDouble() < expected - whole ? whole + 1 : whole;
        }

        //---------------------------------------------------------------------

        /// <summary>
        /// One succession step of a site's seedlings. Returns the seedlings recruited by species
        /// index, or null if there are none; the caller makes them cohorts.
        /// </summary>
        /// <param name="basalArea">Basal area (m2/ha) at the start of the step.</param>
        internal static int[] Step(SeedlingPool pool, IEcoregion ecoregion, double basalArea, int years)
        {
            int[] recruits = null;
            for (int s = 0; s < parameters.Length; s++)
            {
                if (pool.Total(s) == 0)
                    continue;
                SeedlingSpecies p = parameters[s];
                int established = pool[SeedlingStage.Established, s];
                int fresh = pool[SeedlingStage.New, s];
                int planted = pool[SeedlingStage.Planted, s];

                double share = RecruitmentShare(p, basalArea, years);
                int recruit = Math.Min(established, Draw(established * share));
                int stay = Math.Min(established - recruit, Draw((established - recruit) * Math.Pow(p.Survival, years / PeriodYears)));

                int plantedAlive = Math.Min(planted, Draw(planted * Math.Pow(p.PlantedSurvival, years / PeriodYears)));
                double open = Math.Min(1.0, BasalAreaFactor(p, basalArea) / BasalAreaFactor(p, 0.0));
                int plantedRecruit = Math.Min(plantedAlive, Draw(plantedAlive * OverYears(p.PlantedRecruitment * open, years)));

                int newRecruit = Math.Min(fresh, Draw(fresh * share * NewRecruitment));
                int grown = Math.Min(fresh - newRecruit, Draw((fresh - newRecruit) * p.NewSurvival));

                pool[SeedlingStage.New, s] = 0;
                pool[SeedlingStage.Planted, s] = 0;
                pool[SeedlingStage.Established, s] = stay + plantedAlive - plantedRecruit + grown;

                int total = recruit + plantedRecruit + newRecruit;
                recruited[ecoregion.Index, s] += total;
                died[ecoregion.Index, s] += (double)established + fresh + planted - total - pool[SeedlingStage.Established, s];
                if (total > 0)
                {
                    if (recruits == null)
                        recruits = new int[parameters.Length];
                    recruits[s] = total;
                }
            }
            return recruits;
        }

        /// <summary>
        /// Gives a site at the start of a run the new seedlings that would keep its established
        /// ones steady over a step. Inventories count only seedlings above a minimum height, so
        /// without them recruitment would drop in the second step.
        /// </summary>
        internal static void AddInitialNew(SeedlingPool pool, double basalArea, int years)
        {
            for (int s = 0; s < parameters.Length; s++)
            {
                SeedlingSpecies p = parameters[s];
                int established = pool[SeedlingStage.Established, s];
                if (established == 0 || p.NewSurvival <= 0)
                    continue;
                double stay = (1.0 - RecruitmentShare(p, basalArea, years)) * Math.Pow(p.Survival, years / PeriodYears);
                pool[SeedlingStage.New, s] = (int)Math.Round(established * (1.0 - stay) / p.NewSurvival);
            }
        }

        /// <summary>Kills a share of a species' seedlings, all stages, after a disturbance.</summary>
        internal static void Disturb(SeedlingPool pool, IEcoregion ecoregion, int species, double share)
        {
            if (!(share > 0))
                return;
            foreach (SeedlingStage stage in new[] { SeedlingStage.New, SeedlingStage.Established, SeedlingStage.Planted })
            {
                int n = pool[stage, species];
                if (n == 0)
                    continue;
                int dead = share >= 1 ? n : Math.Min(n, Draw(n * share));
                pool[stage, species] = n - dead;
                disturbed[ecoregion.Index, species] += dead;
            }
        }

        //---------------------------------------------------------------------

        /// <summary>Adds one row per ecoregion and species that has or had seedlings. Numbers are trees.</summary>
        public static void WriteLog(int time, ISiteVar<SiteCohorts> cohorts)
        {
            if (!Enabled)
                return;
            ICore core = EcoregionData.ModelCore;
            double[,,] now = new double[core.Ecoregions.Count, parameters.Length, 3];
            int[] sites = new int[core.Ecoregions.Count];
            foreach (ActiveSite site in core.Landscape)
            {
                int e = core.Ecoregion[site].Index;
                sites[e]++;
                SeedlingPool pool = cohorts[site] == null ? null : cohorts[site].Seedlings;
                if (pool == null)
                    continue;
                for (int s = 0; s < parameters.Length; s++)
                    for (int k = 0; k < 3; k++)
                        now[e, s, k] += pool[(SeedlingStage)k, s];
            }
            using (StreamWriter w = new StreamWriter(LogFile, time > 0))
            {
                if (time == 0)
                    w.WriteLine("Time,EcoName,NumActiveSites,Species,New,Established,Planted,Recruited,Died,KilledByDisturbance");
                for (int e = 0; e < sites.Length; e++)
                    for (int s = 0; s < parameters.Length; s++)
                    {
                        if (now[e, s, 0] + now[e, s, 1] + now[e, s, 2] + recruited[e, s] + died[e, s] + disturbed[e, s] == 0)
                            continue;
                        w.WriteLine(string.Format(CultureInfo.InvariantCulture, "{0},{1},{2},{3},{4:0},{5:0},{6:0},{7:0},{8:0},{9:0}",
                            time, core.Ecoregions[e].Name, sites[e], core.Species[s].Name, now[e, s, 0], now[e, s, 1], now[e, s, 2],
                            recruited[e, s], died[e, s], disturbed[e, s]));
                    }
            }
            Array.Clear(recruited, 0, recruited.Length);
            Array.Clear(died, 0, died.Length);
            Array.Clear(disturbed, 0, disturbed.Length);
        }

        //---------------------------------------------------------------------

        /// <summary>
        /// Reads the input file and turns seedling cohorts on. Needs dynamic diameter growth.
        /// <code>
        /// LandisData  "Seedling Cohort Parameters"
        /// PeriodYears            10     &lt;&lt; years the rates below cover
        /// RecruitDBH             2.54   &lt;&lt; optional, cm (default 2.54, the least allowed)
        /// RecruitGrowthFraction  0.5    &lt;&lt; optional: share of the step new saplings then grow
        /// BAOffset               5      &lt;&lt; optional, m2/ha
        /// MinimumBA              2.5    &lt;&lt; optional, m2/ha: recruitment stops rising below it
        /// ReferenceBA            20     &lt;&lt; optional, m2/ha, for the Recruitment column
        /// SeedlingFireDBH        0.25   &lt;&lt; optional, cm: size a fire sees when it decides if seedlings die
        /// SeedlingHarvestLoss    1      &lt;&lt; optional: share lost when all basal area is cut; in proportion if less
        /// NewRecruitment         0      &lt;&lt; optional: recruitment of new seedlings relative to established ones
        /// SpeciesParameters
        /// &lt;&lt; Species  Recruitment  Exponent  Survival  NewSurvival  PlantedSurvival  PlantedRecruitment  RecruitAge
        /// </code>
        /// </summary>
        public static void Initialize(ICore core, string path, int seed)
        {
            if (!DiameterGrowth.Enabled)
                throw new ApplicationException("Seedling cohorts need a DiameterGrowthInputFile.");
            if (!File.Exists(path))
                throw new FileNotFoundException("Seedling cohort input file not found: " + path, path);
            core.UI.WriteLine("   Loading seedling cohort parameters from \"{0}\" ...", path);

            var values = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase)
            {
                { "PeriodYears", double.NaN }, { "RecruitDBH", SaplingDbhCm }, { "RecruitGrowthFraction", 0.5 }, { "BAOffset", 5 },
                { "MinimumBA", 2.5 }, { "ReferenceBA", 20 }, { "SeedlingFireDBH", 0.25 }, { "SeedlingHarvestLoss", 1 }, { "NewRecruitment", 0 }
            };
            SeedlingSpecies[] table = new SeedlingSpecies[core.Species.Count];
            bool started = false, inTable = false;
            string[] lines = File.ReadAllLines(path);
            for (int i = 0; i < lines.Length; i++)
            {
                List<string> tokens = DiameterGrowthInputFile.Tokenize(lines[i]);
                if (tokens.Count == 0)
                    continue;
                if (!started)
                {
                    if (tokens.Count != 2 || !Same(tokens[0], "LandisData") || !Same(tokens[1], LandisDataValue))
                        throw Error(path, i + 1, "Expected: LandisData \"" + LandisDataValue + "\"");
                    started = true;
                }
                else if (Same(tokens[0], "SpeciesParameters"))
                    inTable = true;
                else if (!inTable)
                {
                    if (tokens.Count != 2 || !values.ContainsKey(tokens[0]))
                        throw Error(path, i + 1, "Unknown parameter, or not one value: " + tokens[0]);
                    values[tokens[0]] = Number(tokens[1], tokens[0], path, i + 1);
                }
                else
                {
                    ISpecies species = core.Species[tokens[0]];
                    if (species == null)
                        throw Error(path, i + 1, "Unknown species: " + tokens[0]);
                    if (table[species.Index] != null)
                        throw Error(path, i + 1, "Species listed more than once: " + tokens[0]);
                    if (tokens.Count != 8)
                        throw Error(path, i + 1, "Expected 7 values after the species name");
                    double[] v = new double[7];
                    for (int c = 0; c < 7; c++)
                        v[c] = Number(tokens[c + 1], "column " + (c + 2), path, i + 1);
                    foreach (int c in new[] { 0, 2, 3, 4, 5 })
                        if (v[c] < 0 || v[c] > 1)
                            throw Error(path, i + 1, "Shares must be between 0 and 1 for " + tokens[0]);
                    if (v[1] > 0)
                        throw Error(path, i + 1, "Exponent must be 0 or negative for " + tokens[0]);
                    if (v[6] < 1 || v[6] >= species.Longevity || v[6] != Math.Floor(v[6]))
                        throw Error(path, i + 1, "RecruitAge must be a whole number from 1 to below longevity for " + tokens[0]);
                    table[species.Index] = new SeedlingSpecies
                    {
                        Recruitment = v[0], Exponent = v[1], Survival = v[2], NewSurvival = v[3],
                        PlantedSurvival = v[4], PlantedRecruitment = v[5], RecruitAge = (ushort)v[6]
                    };
                }
            }
            foreach (ISpecies species in core.Species)
                if (table[species.Index] == null)
                    throw Error(path, 0, "No row for species " + species.Name);
            if (!(values["PeriodYears"] > 0))
                throw Error(path, 0, "PeriodYears is required and must be > 0");
            if (values["RecruitDBH"] < SaplingDbhCm)
                throw Error(path, 0, "RecruitDBH must be at least 2.54 cm");
            if (values["BAOffset"] <= 0 || values["MinimumBA"] < 0 || values["ReferenceBA"] < 0 || values["SeedlingFireDBH"] <= 0)
                throw Error(path, 0, "BAOffset and SeedlingFireDBH must be > 0, MinimumBA and ReferenceBA >= 0");
            foreach (string share in new[] { "RecruitGrowthFraction", "SeedlingHarvestLoss", "NewRecruitment" })
                if (values[share] < 0 || values[share] > 1)
                    throw Error(path, 0, share + " must be between 0 and 1");

            PeriodYears = values["PeriodYears"];
            RecruitDbh = values["RecruitDBH"];
            RecruitGrowthFraction = values["RecruitGrowthFraction"];
            BAOffset = values["BAOffset"];
            MinimumBA = values["MinimumBA"];
            ReferenceBA = values["ReferenceBA"];
            NewRecruitment = values["NewRecruitment"];
            FireDbh = values["SeedlingFireDBH"];
            HarvestLoss = values["SeedlingHarvestLoss"];
            parameters = table;
            random = new Random(seed);
            recruited = new double[core.Ecoregions.Count, table.Length];
            died = new double[core.Ecoregions.Count, table.Length];
            disturbed = new double[core.Ecoregions.Count, table.Length];
            Enabled = true;
        }

        private static bool Same(string a, string b) { return string.Equals(a, b, StringComparison.OrdinalIgnoreCase); }

        private static double Number(string text, string name, string path, int line)
        {
            double v;
            if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out v) || double.IsNaN(v) || double.IsInfinity(v))
                throw Error(path, line, name + ": \"" + text + "\" is not a number");
            return v;
        }

        private static Exception Error(string path, int line, string message)
        {
            return new ApplicationException("Seedling cohort input file " + path + (line > 0 ? ", line " + line : "") + ": " + message);
        }
    }

    //-------------------------------------------------------------------------

    public partial class SiteCohorts
    {
        /// <summary>The site's seedlings, or null if it never had any or seedling cohorts are off.</summary>
        public SeedlingPool Seedlings { get; private set; }

        /// <summary>Adds seedlings to the site. Needs seedling cohorts to be on.</summary>
        public void AddSeedlings(ISpecies species, int number, SeedlingStage stage)
        {
            if (number <= 0)
                return;
            if (Seedlings == null)
                Seedlings = new SeedlingPool(EcoregionData.ModelCore.Species.Count);
            Seedlings.Add(stage, species.Index, number);
        }

        /// <summary>
        /// Kills all of a species' seedlings on the site, every stage (e.g. herbicide). They count
        /// as killed by disturbance in the seedling log.
        /// </summary>
        public void KillSeedlings(ISpecies species)
        {
            if (Seedlings != null)
                SeedlingCohorts.Disturb(Seedlings, Ecoregion, species.Index, 1.0);
        }

        /// <summary>Basal area of the site's cohorts, m2/ha.</summary>
        private double BasalAreaPerHa()
        {
            double sum = 0;
            foreach (List<Cohort> list in cohorts.Values)
                foreach (Cohort c in list)
                    sum += c.Treenumber * (double)c.Diameter * c.Diameter;
            return sum * Math.PI / 40000.0 / EcoregionData.ModelCore.CellArea;
        }

        /// <summary>Turns recruited seedlings into sapling cohorts, after the step's growth, mortality and aging.</summary>
        private void AddRecruits(int[] recruits, float[] diameters)
        {
            for (int s = 0; s < recruits.Length; s++)
            {
                if (recruits[s] == 0)
                    continue;
                ISpecies species = EcoregionData.ModelCore.Species[s];
                Cohort cohort = new Cohort(species, SeedlingCohorts.Parameters(species).RecruitAge, recruits[s], Ecoregion);
                cohort.SiteEcoregion = Ecoregion;
                cohort.SetDiameter(diameters[s]);
                List<Cohort> list;
                if (cohorts.TryGetValue(species, out list))
                    list.Add(cohort);   // not merged: AddNewCohort merges cohorts younger than the timestep
                else
                    cohorts.Add(species, new List<Cohort> { cohort });
            }
        }

        /// <summary>Diameters (cm) of the recruits at the end of the step. Call before the site's cohorts grow.</summary>
        private float[] RecruitDiameters(int[] recruits, int years)
        {
            float[] diameters = new float[recruits.Length];
            for (int s = 0; s < recruits.Length; s++)
                if (recruits[s] > 0)
                    diameters[s] = DiameterGrowth.GrowTree(this, EcoregionData.ModelCore.Species[s], SeedlingCohorts.RecruitDbh,
                                                           SeedlingCohorts.RecruitGrowthFraction * years);
            return diameters;
        }

        /// <summary>
        /// A disturbance's effect on the seedlings, after it has changed the cohorts. Fire: the fire
        /// decides for each species as for a cohort of SeedlingFireDBH. Harvest and land use: a
        /// share in proportion to the basal area removed. Others leave seedlings alone.
        /// </summary>
        private void DisturbSeedlings(ExtensionType type, double basalAreaBefore, Func<Cohort, double> killedShare)
        {
            if (Seedlings == null || type == null)
                return;
            bool fire = type.IsMemberOf("disturbance:fire");
            if (!fire && !IsHarvest(type))
                return;
            double cut = !fire && basalAreaBefore > 0 ? 1.0 - BasalAreaPerHa() / basalAreaBefore : 0.0;
            foreach (ISpecies species in EcoregionData.ModelCore.Species)
            {
                int n = Seedlings.Total(species.Index);
                if (n == 0)
                    continue;
                double share = SeedlingCohorts.HarvestLoss * cut;
                if (fire)
                {
                    Cohort probe = new Cohort(species, 1, n, Ecoregion);
                    probe.SiteEcoregion = Ecoregion;
                    probe.SetDiameter((float)SeedlingCohorts.FireDbh);
                    share = killedShare(probe);
                }
                SeedlingCohorts.Disturb(Seedlings, Ecoregion, species.Index, share);
            }
        }

        private static bool IsHarvest(ExtensionType type)
        {
            return type != null && (type.IsMemberOf("disturbance:harvest") || type.IsMemberOf("disturbance:land use"));
        }
    }
}
