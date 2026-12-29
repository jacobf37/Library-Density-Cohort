using Landis.Core;
using Landis.SpatialModeling;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace Landis.Library.DensityCohorts
{
    /// <summary>
    /// Reads an old forest file:
    /// <code>
    /// LandisData  "Old Forest"
    /// StandAge            Oldest               &lt;&lt; Oldest (default), Mean (by basal area) or None
    /// SiteIndexMap        site_index_ft.tif    &lt;&lt; optional; without it every site is productive. 0 = unknown (productive)
    /// LowSiteBelow        45                   &lt;&lt; required with SiteIndexMap, same units as the map
    /// DiameterClasses     2.54 12.7 24.5 60 100   &lt;&lt; lower limits, cm
    /// DiversityOf         BasalArea            &lt;&lt; BasalArea (default) or Trees
    /// HeightLayers        2 8 16 32            &lt;&lt; lower limits, m
    /// MinimumLayerCover   5                    &lt;&lt; percent
    /// OldForestTypes
    /// &gt;&gt; Type  Share  productive: trees/ha, DBH cm, age  low: trees/ha, DBH cm, age  Species
    ///    RedFir  50%    19.77 76.2 150                     12.36 91.44 200             AbieMagn
    /// ScoreParts
    /// &gt;&gt; Part         Weight   Value that scores 1
    ///    LargeTrees   1        1      &lt;&lt; as a multiple of the type's minimum
    ///    ...
    /// CrownParameters
    /// &gt;&gt; Species  P2  P3  P4  HeightSpline  Linear|Power  B1  B2  CrownSpline  D1  D2
    /// </code>
    /// The tables come last, in any order. A stand gets the first type whose species hold more than
    /// the share of its basal area. Every species needs a CrownParameters row.
    /// </summary>
    public static class OldForestInputFile
    {
        private static readonly string[] Names =
        {
            "StandAge", "SiteIndexMap", "LowSiteBelow", "DiameterClasses", "DiversityOf", "HeightLayers", "MinimumLayerCover"
        };
        private static readonly string[] Tables = { "OldForestTypes", "ScoreParts", "CrownParameters" };

        public static OldForest Read(string path, ICore core)
        {
            if (!File.Exists(path))
                throw new ApplicationException(string.Format("Old forest file not found: {0}", path));
            core.UI.WriteLine("   Loading old forest definition from \"{0}\" ...", path);

            OldForest input = new OldForest(core) { Crowns = new OldForestCrown[core.Species.Count] };
            HashSet<string> seen = new HashSet<string>();
            HashSet<OldForestPart> parts = new HashSet<OldForestPart>();
            string siteIndexMap = null, table = null;
            bool sawLandisData = false;
            int n = 0;
            foreach (string text in File.ReadLines(path))
            {
                n++;
                List<string> w = DiameterGrowthInputFile.Tokenize(text);
                if (w.Count == 0)
                    continue;
                if (!sawLandisData)
                {
                    if (w.Count != 2 || w[0] != "LandisData" || w[1] != "Old Forest")
                        throw Error(path, n, "Expected LandisData \"Old Forest\"");
                    sawLandisData = true;
                    continue;
                }
                if (Names.Contains(w[0]) || Tables.Contains(w[0]))
                {
                    if (!seen.Add(w[0]))
                        throw Error(path, n, w[0] + " appears more than once");
                    if (Tables.Contains(w[0]))
                    {
                        if (w.Count > 1)
                            throw Error(path, n, "Unexpected data after " + w[0]);
                        table = w[0];
                        continue;
                    }
                    if (table != null)
                        throw Error(path, n, w[0] + " must come before the tables");
                    if (w.Count < 2)
                        throw Error(path, n, "Missing value for " + w[0]);
                    if (w.Count > 2 && w[0] != "DiameterClasses" && w[0] != "HeightLayers")
                        throw Error(path, n, "Unexpected data after " + w[1]);
                    switch (w[0])
                    {
                        case "StandAge":
                            input.StandAge = Choice<OldForestAge>(path, n, w[1]);
                            break;
                        case "SiteIndexMap":
                            siteIndexMap = w[1];
                            break;
                        case "LowSiteBelow":
                            input.LowSiteBelow = Number(path, n, w[1], 0, false);
                            break;
                        case "DiameterClasses":
                            input.DiameterClassLimits = Limits(path, n, w);
                            break;
                        case "DiversityOf":
                            if (w[1] != "Trees" && w[1] != "BasalArea")
                                throw Error(path, n, "DiversityOf must be BasalArea or Trees");
                            input.DiversityOfTrees = w[1] == "Trees";
                            break;
                        case "HeightLayers":
                            input.HeightLayers = Limits(path, n, w);
                            break;
                        case "MinimumLayerCover":
                            input.MinimumLayerCover = Number(path, n, w[1], 0, false);
                            if (input.MinimumLayerCover >= 100)
                                throw Error(path, n, "MinimumLayerCover must be below 100 percent");
                            break;
                    }
                }
                else if (table == "OldForestTypes")
                    input.Types.Add(ReadType(path, n, w, core.Species, input.Types));
                else if (table == "ScoreParts")
                {
                    if (w.Count != 3)
                        throw Error(path, n, "Expected a part, its weight and the value that scores 1");
                    OldForestPart part = Choice<OldForestPart>(path, n, w[0]);
                    if (!parts.Add(part))
                        throw Error(path, n, w[0] + " appears more than once");
                    input.Weights[(int)part] = Number(path, n, w[1], 0, true);
                    input.References[(int)part] = Number(path, n, w[2], 0, false);
                }
                else if (table == "CrownParameters")
                    ReadCrown(path, n, w, core.Species, input.Crowns);
                else
                    throw Error(path, n, "Unknown parameter " + w[0]);
            }

            if (!sawLandisData)
                throw Error(path, 0, "File is empty");
            foreach (string name in new string[] { "DiameterClasses", "HeightLayers", "MinimumLayerCover" }.Concat(Tables))
                if (!seen.Contains(name))
                    throw Error(path, 0, "Missing " + name);
            if ((siteIndexMap != null) != seen.Contains("LowSiteBelow"))
                throw Error(path, 0, "SiteIndexMap and LowSiteBelow must be given together");
            if (input.Types.Count == 0)
                throw Error(path, 0, "OldForestTypes has no types");
            foreach (OldForestPart part in Enum.GetValues(typeof(OldForestPart)))
                if (!parts.Contains(part))
                    throw Error(path, 0, "ScoreParts has no row for " + part + " (use weight 0 to leave it out)");
            if (input.Weights.Sum() <= 0)
                throw Error(path, 0, "At least one part of the score needs a weight above 0");
            foreach (ISpecies species in core.Species)
                if (input.Crowns[species.Index] == null)
                    throw Error(path, 0, "CrownParameters has no row for " + species.Name);

            if (siteIndexMap != null)
                input.SiteIndex = ReadMap(core, siteIndexMap);
            return input;
        }

        //---------------------------------------------------------------------

        private static OldForestType ReadType(string path, int n, List<string> w, ISpeciesDataset species, List<OldForestType> types)
        {
            if (w.Count < 9)
                throw Error(path, n, "Expected a type name, a share, trees/ha, DBH and age for productive and for low sites, and species names");
            OldForestType type = new OldForestType { Name = w[0], Species = new bool[species.Count] };
            if (types.Any(t => t.Name == w[0]))
                throw Error(path, n, w[0] + " is listed twice");
            if (!w[1].EndsWith("%"))
                throw Error(path, n, "\"" + w[1] + "\" is not a share of basal area, such as 50%");
            type.MinimumShare = Number(path, n, w[1].TrimEnd('%'), 0, true) / 100;
            if (type.MinimumShare >= 1)
                throw Error(path, n, "The share must be below 100%");
            type.Productive = Minimum(path, n, w, 2);
            type.Low = Minimum(path, n, w, 5);
            for (int i = 8; i < w.Count; i++)
            {
                ISpecies s = FindSpecies(path, n, w[i], species);
                if (type.Species[s.Index])
                    throw Error(path, n, w[i] + " appears more than once");
                type.Species[s.Index] = true;
            }
            return type;
        }

        private static OldForestMinimum Minimum(string path, int n, List<string> w, int first)
        {
            return new OldForestMinimum
            {
                TreesPerHectare = Number(path, n, w[first], 0, false),
                Diameter = Number(path, n, w[first + 1], 0, false),
                Age = Number(path, n, w[first + 2], 0, true)
            };
        }

        private static void ReadCrown(string path, int n, List<string> w, ISpeciesDataset dataset, OldForestCrown[] crowns)
        {
            if (w.Count != 11)
                throw Error(path, n, "Expected a species, P2, P3, P4, HeightSpline, Linear or Power, B1, B2, CrownSpline, D1 and D2");
            ISpecies species = FindSpecies(path, n, w[0], dataset);
            if (crowns[species.Index] != null)
                throw Error(path, n, w[0] + " appears more than once");
            if (w[5] != "Linear" && w[5] != "Power")
                throw Error(path, n, "The crown width equation must be Linear or Power, not \"" + w[5] + "\"");
            crowns[species.Index] = new OldForestCrown
            {
                P2 = Number(path, n, w[1], 0, false),
                P3 = Number(path, n, w[2], 0, false),
                P4 = Number(path, n, w[3], double.NegativeInfinity, true),
                HeightSpline = Number(path, n, w[4], 0.3, false),
                Power = w[5] == "Power",
                B1 = Number(path, n, w[6], double.NegativeInfinity, true),
                B2 = Number(path, n, w[7], 0, false),
                CrownSpline = Number(path, n, w[8], 0, true),
                D1 = Number(path, n, w[9], 0, true),
                D2 = Number(path, n, w[10], 0, true)
            };
        }

        //---------------------------------------------------------------------

        private static ISiteVar<float> ReadMap(ICore core, string path)
        {
            core.UI.WriteLine("   Reading site index map \"{0}\" ...", path);
            IInputRaster<DiameterGrowthPixel> map;
            try
            {
                map = core.OpenRaster<DiameterGrowthPixel>(path);
            }
            catch (FileNotFoundException)
            {
                throw new ApplicationException("Old forest: site index map not found: " + path);
            }
            ISiteVar<float> values = core.Landscape.NewSiteVar<float>();
            using (map)
            {
                if (map.Dimensions != core.Landscape.Dimensions)
                    throw new ApplicationException("Old forest: the site index map does not have the landscape's rows and columns: " + path);
                DiameterGrowthPixel pixel = map.BufferPixel;
                foreach (Site site in core.Landscape.AllSites)
                {
                    map.ReadBufferPixel();
                    if (site.IsActive)
                        values[site] = (float)pixel.MapCode.Value;
                }
            }
            return values;
        }

        //---------------------------------------------------------------------

        private static ISpecies FindSpecies(string path, int n, string name, ISpeciesDataset dataset)
        {
            ISpecies species = dataset[name];
            if (species == null)
                throw Error(path, n, "\"" + name + "\" is not a species name");
            return species;
        }

        private static T Choice<T>(string path, int n, string word) where T : struct
        {
            string[] names = Enum.GetNames(typeof(T));
            if (!names.Contains(word))
                throw Error(path, n, "\"" + word + "\" is not one of: " + string.Join(", ", names));
            return (T)Enum.Parse(typeof(T), word);
        }

        /// <summary>A number above the minimum, or equal to it if orEqual.</summary>
        private static double Number(string path, int n, string word, double minimum, bool orEqual)
        {
            double value;
            if (!double.TryParse(word, NumberStyles.Float, CultureInfo.InvariantCulture, out value) || double.IsNaN(value) || double.IsInfinity(value))
                throw Error(path, n, "\"" + word + "\" is not a number");
            if (value < minimum || (value == minimum && !orEqual))
                throw Error(path, n, string.Format(CultureInfo.InvariantCulture, "{0} must be {1} {2}", word, orEqual ? "at least" : "above", minimum));
            return value;
        }

        private static double[] Limits(string path, int n, List<string> w)
        {
            double[] limits = w.Skip(1).Select(word => Number(path, n, word, 0, true)).ToArray();
            for (int i = 1; i < limits.Length; i++)
                if (limits[i] <= limits[i - 1])
                    throw Error(path, n, w[0] + " must increase");
            return limits;
        }

        private static Exception Error(string path, int line, string message)
        {
            return new ApplicationException(line > 0 ? string.Format("Old forest file {0}, line {1}: {2}", path, line, message)
                                                     : string.Format("Old forest file {0}: {1}", path, message));
        }
    }
}
