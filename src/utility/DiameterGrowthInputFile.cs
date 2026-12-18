using Landis.Core;
using Landis.SpatialModeling;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace Landis.Library.DensityCohorts
{
    /// <summary>
    /// Reads the diameter growth input file and its site maps, and turns on DiameterGrowth.
    /// <code>
    /// LandisData  "Diameter Growth Parameters"
    /// GrowthPeriod    10                &lt;&lt; years the coefficients predict DDS over
    /// ElevationMap    elevation.img     &lt;&lt; meters
    /// SiteIndexMap    site_index.img    &lt;&lt; in the units the LnSI coefficient was fitted in (FVS: feet)
    /// SlopeMap        slope.img         &lt;&lt; optional, degrees; used when establishment does not supply slope
    /// AspectMap       aspect.img        &lt;&lt; optional, degrees from north; give with SlopeMap
    /// DensityTaperStartRD  0.55         &lt;&lt; optional: site RD where DDS starts to taper (off if absent)
    /// DensityTaperMinimum  0.3          &lt;&lt; optional: DDS multiplier reached at GSO4 (default 0.3)
    /// SpeciesCoefficients
    /// &lt;&lt; Species  Intercept LnDbh DbhSq BalLnDbh Bal LnBA BA RD RelDbh LnSI Elev ElevSq Slope SlopeSq SlopeSinAsp SlopeCosAsp BarkB0 BarkB1 MinDia Multiplier
    /// </code>
    /// Species left out of the table keep the age-diameter table.
    /// </summary>
    public class DiameterGrowthInputFile
    {
        public const string LandisDataValue = "Diameter Growth Parameters";

        public static readonly string[] CoefficientColumns =
        {
            "Intercept", "LnDbh", "DbhSq", "BalLnDbh", "Bal", "LnBA", "BA", "RD", "RelDbh", "LnSI",
            "Elev", "ElevSq", "Slope", "SlopeSq", "SlopeSinAsp", "SlopeCosAsp", "BarkB0", "BarkB1", "MinDia", "Multiplier"
        };

        public double GrowthPeriod;
        public string ElevationMap;
        public string SiteIndexMap;
        public string SlopeMap;
        public string AspectMap;
        public double DensityTaperStartRD = -1.0;
        public double DensityTaperMinimum = 0.3;
        public DiameterGrowthCoefficients[] Species;

        //---------------------------------------------------------------------
        /// <summary>
        /// Reads the input file and the site maps, and turns on DiameterGrowth.
        /// </summary>
        /// <param name="slopeAspect">Optional slope and aspect (degrees) per site from another source,
        /// such as the establishment library. When null, SlopeMap and AspectMap are used if given;
        /// otherwise slope and aspect are 0.</param>
        public static DiameterGrowthInputFile Initialize(ICore core, string path, Func<ActiveSite, double[]> slopeAspect)
        {
            core.UI.WriteLine("   Loading diameter growth parameters from \"{0}\" ...", path);
            DiameterGrowthInputFile input = Read(path, core.Species);

            ISiteVar<DiameterGrowthSite> sites = core.Landscape.NewSiteVar<DiameterGrowthSite>();
            ReadMap(core, sites, input.ElevationMap, "elevation", -500.0, 9000.0, (ref DiameterGrowthSite s, double v) => s.Elevation = v);
            ReadMap(core, sites, input.SiteIndexMap, "site index", 0.0, 1000.0, (ref DiameterGrowthSite s, double v) => s.SiteIndex = v);

            if (slopeAspect != null)
            {
                core.UI.WriteLine("   Diameter growth: slope and aspect from the establishment input maps.");
                foreach (ActiveSite site in core.Landscape)
                {
                    double[] sa = slopeAspect(site);
                    DiameterGrowthSite s = sites[site];
                    s.Slope = sa[0];
                    s.Aspect = sa[1];
                    sites[site] = s;
                }
            }
            else if (input.SlopeMap != null)
            {
                ReadMap(core, sites, input.SlopeMap, "slope", 0.0, 90.0, (ref DiameterGrowthSite s, double v) => s.Slope = v);
                ReadMap(core, sites, input.AspectMap, "aspect", 0.0, 360.0, (ref DiameterGrowthSite s, double v) => s.Aspect = v);
            }
            else
            {
                core.UI.WriteLine("   WARNING: Diameter growth: no slope or aspect maps; slope and aspect terms are 0.");
            }

            foreach (ActiveSite site in core.Landscape)
            {
                if (sites[site].SiteIndex <= 0)
                    throw new ApplicationException(string.Format(
                        "Diameter growth: site index must be > 0 at site row {0}, column {1}.", site.Location.Row, site.Location.Column));
            }

            DiameterGrowth.Initialize(input.GrowthPeriod, input.Species, sites);
            DiameterGrowth.SetDensityTaper(input.DensityTaperStartRD, input.DensityTaperMinimum);
            if (input.DensityTaperStartRD >= 0)
                core.UI.WriteLine("   Diameter growth density taper: 1 at RD {0}, {1} at GSO4.",
                                  input.DensityTaperStartRD, input.DensityTaperMinimum);
            return input;
        }

        //---------------------------------------------------------------------
        public static DiameterGrowthInputFile Read(string path, ISpeciesDataset speciesDataset)
        {
            if (!File.Exists(path))
                throw new FileNotFoundException("Diameter growth input file not found: " + path, path);

            var input = new DiameterGrowthInputFile();
            input.Species = new DiameterGrowthCoefficients[speciesDataset.Count];
            string baseDir = Path.GetDirectoryName(Path.GetFullPath(path));

            bool sawLandisData = false;
            bool inSpeciesTable = false;
            string[] lines = File.ReadAllLines(path);

            for (int i = 0; i < lines.Length; i++)
            {
                int lineNumber = i + 1;
                List<string> tokens = Tokenize(lines[i]);
                if (tokens.Count == 0)
                    continue;
                string key = tokens[0];

                if (!sawLandisData)
                {
                    if (!Is(key, "LandisData") || tokens.Count < 2 || !string.Equals(tokens[1], LandisDataValue, StringComparison.OrdinalIgnoreCase))
                        throw Error(path, lineNumber, "Expected: LandisData \"" + LandisDataValue + "\"");
                    sawLandisData = true;
                    continue;
                }

                if (Is(key, "SpeciesCoefficients"))
                {
                    inSpeciesTable = true;
                    continue;
                }

                if (inSpeciesTable)
                {
                    ISpecies species = speciesDataset[key];
                    if (species == null)
                        throw Error(path, lineNumber, "Unknown species: " + key);
                    if (input.Species[species.Index] != null)
                        throw Error(path, lineNumber, "Species listed more than once: " + key);
                    if (tokens.Count - 1 != CoefficientColumns.Length)
                        throw Error(path, lineNumber, string.Format("Expected {0} values after the species name ({1})",
                                                                    CoefficientColumns.Length, string.Join(" ", CoefficientColumns)));

                    double[] v = new double[CoefficientColumns.Length];
                    for (int c = 0; c < v.Length; c++)
                        v[c] = ParseDouble(tokens[c + 1], CoefficientColumns[c], path, lineNumber);

                    var coefficients = new DiameterGrowthCoefficients
                    {
                        Intercept = v[0], LnDbh = v[1], DbhSquared = v[2], BalOverLnDbh = v[3], Bal = v[4],
                        LnBA = v[5], BA = v[6], RD = v[7], RelDbh = v[8], LnSI = v[9],
                        Elev = v[10], ElevSquared = v[11], Slope = v[12], SlopeSquared = v[13],
                        SlopeSinAsp = v[14], SlopeCosAsp = v[15], BarkB0 = v[16], BarkB1 = v[17],
                        MinDiameter = v[18], Multiplier = v[19]
                    };
                    if (coefficients.BarkB0 <= 0)
                        throw Error(path, lineNumber, "BarkB0 must be > 0 for " + key);
                    if (coefficients.MinDiameter < 0)
                        throw Error(path, lineNumber, "MinDia must be >= 0 for " + key);
                    if (coefficients.Multiplier < 0)
                        throw Error(path, lineNumber, "Multiplier must be >= 0 for " + key);

                    input.Species[species.Index] = coefficients;
                    continue;
                }

                if (tokens.Count != 2)
                    throw Error(path, lineNumber, "Expected a parameter name followed by one value");
                string value = tokens[1];

                if (Is(key, "GrowthPeriod")) input.GrowthPeriod = ParseDouble(value, key, path, lineNumber);
                else if (Is(key, "ElevationMap")) input.ElevationMap = Resolve(baseDir, value);
                else if (Is(key, "SiteIndexMap")) input.SiteIndexMap = Resolve(baseDir, value);
                else if (Is(key, "SlopeMap")) input.SlopeMap = Resolve(baseDir, value);
                else if (Is(key, "AspectMap")) input.AspectMap = Resolve(baseDir, value);
                else if (Is(key, "DensityTaperStartRD")) input.DensityTaperStartRD = ParseDouble(value, key, path, lineNumber);
                else if (Is(key, "DensityTaperMinimum")) input.DensityTaperMinimum = ParseDouble(value, key, path, lineNumber);
                else throw Error(path, lineNumber, "Unknown parameter: " + key);
            }

            if (!sawLandisData)
                throw Error(path, 0, "File is empty");
            if (input.GrowthPeriod <= 0)
                throw Error(path, 0, "GrowthPeriod is required and must be > 0");
            if (input.ElevationMap == null)
                throw Error(path, 0, "Missing required parameter ElevationMap");
            if (input.SiteIndexMap == null)
                throw Error(path, 0, "Missing required parameter SiteIndexMap");
            if (input.DensityTaperStartRD >= 0 && (input.DensityTaperMinimum < 0 || input.DensityTaperMinimum > 1))
                throw Error(path, 0, "DensityTaperMinimum must be between 0 and 1");
            if ((input.SlopeMap == null) != (input.AspectMap == null))
                throw Error(path, 0, "SlopeMap and AspectMap must be given together");

            return input;
        }

        //---------------------------------------------------------------------
        private delegate void SiteSetter(ref DiameterGrowthSite site, double value);

        private static void ReadMap(ICore core, ISiteVar<DiameterGrowthSite> sites, string path, string description,
                                    double min, double max, SiteSetter set)
        {
            core.UI.WriteLine("   Reading {0} map \"{1}\" ...", description, path);
            IInputRaster<DiameterGrowthPixel> map;
            try
            {
                map = core.OpenRaster<DiameterGrowthPixel>(path);
            }
            catch (FileNotFoundException)
            {
                throw new ApplicationException(string.Format("Diameter growth: {0} map not found: {1}", description, path));
            }

            using (map)
            {
                DiameterGrowthPixel pixel = map.BufferPixel;
                foreach (Site site in core.Landscape.AllSites)
                {
                    map.ReadBufferPixel();
                    if (!site.IsActive)
                        continue;

                    double value = pixel.MapCode.Value;
                    if (value < min || value > max)
                        throw new ApplicationException(string.Format(
                            "Diameter growth: {0} value {1} is not between {2} and {3} in {4}. Site row {5}, column {6}.",
                            description, value, min, max, path, site.Location.Row, site.Location.Column));

                    DiameterGrowthSite s = sites[site];
                    set(ref s, value);
                    sites[site] = s;
                }
            }
        }

        //---------------------------------------------------------------------
        // Splits on whitespace, keeps "quoted strings" together, and drops ">>" or "<<" comments.
        private static List<string> Tokenize(string line)
        {
            foreach (string marker in new[] { ">>", "<<" })
            {
                int comment = line.IndexOf(marker, StringComparison.Ordinal);
                if (comment >= 0)
                    line = line.Substring(0, comment);
            }

            var tokens = new List<string>();
            int i = 0;
            while (i < line.Length)
            {
                if (char.IsWhiteSpace(line[i])) { i++; continue; }
                if (line[i] == '"')
                {
                    int end = line.IndexOf('"', i + 1);
                    if (end < 0) end = line.Length;
                    tokens.Add(line.Substring(i + 1, end - i - 1));
                    i = end + 1;
                }
                else
                {
                    int start = i;
                    while (i < line.Length && !char.IsWhiteSpace(line[i])) i++;
                    tokens.Add(line.Substring(start, i - start));
                }
            }
            return tokens;
        }

        private static bool Is(string token, string name)
        {
            return string.Equals(token, name, StringComparison.OrdinalIgnoreCase);
        }

        // Map paths are relative to the scenario folder; if that file doesn't exist, try the input file's folder.
        private static string Resolve(string baseDir, string value)
        {
            if (Path.IsPathRooted(value) || File.Exists(value))
                return value;
            string candidate = Path.Combine(baseDir, value);
            return File.Exists(candidate) ? candidate : value;
        }

        private static double ParseDouble(string text, string name, string path, int lineNumber)
        {
            double value;
            if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value))
                throw Error(path, lineNumber, string.Format("{0}: \"{1}\" is not a number", name, text));
            return value;
        }

        private static Exception Error(string path, int lineNumber, string message)
        {
            string where = lineNumber > 0 ? string.Format("{0}, line {1}", path, lineNumber) : path;
            return new ApplicationException("Diameter growth input file " + where + ": " + message);
        }
    }

    /// <summary>A single-band raster pixel of doubles.</summary>
    internal class DiameterGrowthPixel : Pixel
    {
        public Band<double> MapCode = "The numeric value for each raster cell";

        public DiameterGrowthPixel()
        {
            SetBands(MapCode);
        }
    }
}
