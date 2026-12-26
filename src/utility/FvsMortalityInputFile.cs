using Landis.Core;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace Landis.Library.DensityCohorts
{
    /// <summary>
    /// Reads the FVS-style mortality input file and turns on FvsMortality.
    /// <code>
    /// LandisData  "Mortality Parameters"
    /// &lt;&lt; Species  B0  B1  VarAdj  [SeedlingRate]
    /// AbieConc     4.3   0.011   0.55
    /// </code>
    /// Optional line, anywhere after LandisData: BackgroundInDenseStands  yes|no  (default no). With yes,
    /// cohorts above the GSO3 density line lose at least their background mortality.
    /// Optional drought multiplier on background mortality (see DroughtMortality), after the species rows:
    /// <code>
    /// DroughtMortality       yes       &lt;&lt; yes or no (default no; with no, the lines below are read but not used)
    /// DroughtReferenceYears  1991 2020
    /// DroughtLagYears        3
    /// DroughtDeficitMin      -1.2
    /// DroughtDeficitMax      1.4
    /// DroughtCoefficients              &lt;&lt; last in the file; species not listed have no drought effect
    /// &lt;&lt; Species  Effect  Baseline
    /// AbieConc     0.5     0.1
    /// </code>
    /// Optional line <c>DensityMortalityUpperLimit 1.5</c>: the upper line of density mortality as a multiple of GSO4 (1 or more, default 1).
    /// Optional extra mortality of small trees (see FvsMortality), after the species rows and before any
    /// DroughtCoefficients:
    /// <code>
    /// SmallTreeScale            0.7     &lt;&lt; inches: how fast it fades with DBH
    /// SmallTreeDensityExponent  1.5     &lt;&lt; power of site RD
    /// SmallTreeCoefficients             &lt;&lt; species not listed have none
    /// &lt;&lt; Species  Rate
    /// AbieBals     0.06
    /// </code>
    /// Background annual rate = 1 / (1 + exp(B0 + B1 * DBH_inches)). VarAdj is FVS's species
    /// weight in density-related mortality. SeedlingRate (optional, for all species or none) is the
    /// annual mortality rate, 0 to 1, of trees below 1 inch DBH. Every species must be listed. Text after "&gt;&gt;" is a comment.
    /// </summary>
    public static class FvsMortalityInputFile
    {
        public const string LandisDataValue = "Mortality Parameters";

        public static void Initialize(ICore core, string path)
        {
            core.UI.WriteLine("   Loading FVS-style mortality parameters from \"{0}\" ...", path);
            if (!File.Exists(path))
                throw new FileNotFoundException("Mortality input file not found: " + path, path);

            FvsMortalityCoefficients[] coefficients = new FvsMortalityCoefficients[core.Species.Count];
            bool sawLandisData = false;
            int lineNumber = 0;
            int columns = 0;
            bool backgroundInDenseStands = false;
            double densityUpperLimit = 1.0;
            bool drought = false, inDroughtTable = false;
            int[] droughtYears = null;
            int droughtLag = 0;
            double droughtMin = double.NaN, droughtMax = double.NaN;
            DroughtMortalityCoefficients[] droughtCoefficients = new DroughtMortalityCoefficients[core.Species.Count];
            bool inSmallTreeTable = false;
            double smallTreeScale = double.NaN, smallTreeExponent = double.NaN;
            bool[] smallTreeListed = new bool[core.Species.Count];
            foreach (string raw in File.ReadLines(path))
            {
                lineNumber++;
                string line = raw;
                int comment = line.IndexOf(">>", StringComparison.Ordinal);
                if (comment >= 0)
                    line = line.Substring(0, comment);
                line = line.Trim();
                if (line.Length == 0)
                    continue;
                if (!sawLandisData)
                {
                    if (!line.StartsWith("LandisData", StringComparison.OrdinalIgnoreCase) || !line.Contains(LandisDataValue))
                        throw Error(path, lineNumber, "Expected LandisData  \"" + LandisDataValue + "\"");
                    sawLandisData = true;
                    continue;
                }
                string[] t = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (t[0].Equals("BackgroundInDenseStands", StringComparison.OrdinalIgnoreCase))
                {
                    string value = t.Length == 2 ? t[1].ToLowerInvariant() : "";
                    if (value != "yes" && value != "no")
                        throw Error(path, lineNumber, "Expected: BackgroundInDenseStands yes|no");
                    backgroundInDenseStands = value == "yes";
                    continue;
                }
                if (t[0].Equals("DensityMortalityUpperLimit", StringComparison.OrdinalIgnoreCase))
                {
                    if (t.Length != 2)
                        throw Error(path, lineNumber, "Expected: DensityMortalityUpperLimit <multiple of GSO4>");
                    densityUpperLimit = Number(path, lineNumber, t[1]);
                    if (densityUpperLimit < 1)
                        throw Error(path, lineNumber, "DensityMortalityUpperLimit must be 1 or more");
                    continue;
                }
                if (inDroughtTable)
                {
                    ISpecies droughtSpecies = core.Species[t[0]];
                    if (t.Length != 3 || droughtSpecies == null)
                        throw Error(path, lineNumber, "Expected: Species Effect Baseline");
                    if (droughtCoefficients[droughtSpecies.Index] != null)
                        throw Error(path, lineNumber, t[0] + " is listed more than once in DroughtCoefficients");
                    droughtCoefficients[droughtSpecies.Index] = new DroughtMortalityCoefficients
                        { Effect = Number(path, lineNumber, t[1]), Baseline = Number(path, lineNumber, t[2]) };
                    continue;
                }
                if (t[0].StartsWith("Drought", StringComparison.OrdinalIgnoreCase))
                {
                    string key = t[0].ToLowerInvariant();
                    if (key == "droughtcoefficients" && t.Length == 1)
                        inDroughtTable = true;
                    else if (key == "droughtmortality" && t.Length == 2 && (t[1].ToLowerInvariant() == "yes" || t[1].ToLowerInvariant() == "no"))
                        drought = t[1].ToLowerInvariant() == "yes";
                    else if (key == "droughtreferenceyears" && t.Length == 3)
                        droughtYears = new[] { (int)Number(path, lineNumber, t[1]), (int)Number(path, lineNumber, t[2]) };
                    else if (key == "droughtlagyears" && t.Length == 2)
                        droughtLag = (int)Number(path, lineNumber, t[1]);
                    else if (key == "droughtdeficitmin" && t.Length == 2)
                        droughtMin = Number(path, lineNumber, t[1]);
                    else if (key == "droughtdeficitmax" && t.Length == 2)
                        droughtMax = Number(path, lineNumber, t[1]);
                    else
                        throw Error(path, lineNumber, "Not a valid drought setting: " + line);
                    continue;
                }
                if (t[0].StartsWith("SmallTree", StringComparison.OrdinalIgnoreCase))
                {
                    string key = t[0].ToLowerInvariant();
                    if (key == "smalltreecoefficients" && t.Length == 1)
                        inSmallTreeTable = true;
                    else if (key == "smalltreescale" && t.Length == 2)
                        smallTreeScale = Number(path, lineNumber, t[1]);
                    else if (key == "smalltreedensityexponent" && t.Length == 2)
                        smallTreeExponent = Number(path, lineNumber, t[1]);
                    else
                        throw Error(path, lineNumber, "Not a valid small-tree setting: " + line);
                    continue;
                }
                if (inSmallTreeTable)
                {
                    ISpecies smallTreeSpecies = core.Species[t[0]];
                    if (t.Length != 2 || smallTreeSpecies == null)
                        throw Error(path, lineNumber, "Expected: Species Rate");
                    if (coefficients[smallTreeSpecies.Index] == null)
                        throw Error(path, lineNumber, "SmallTreeCoefficients must come after the species rows");
                    if (smallTreeListed[smallTreeSpecies.Index])
                        throw Error(path, lineNumber, t[0] + " is listed more than once in SmallTreeCoefficients");
                    double smallTreeRate = Number(path, lineNumber, t[1]);
                    if (smallTreeRate < 0)
                        throw Error(path, lineNumber, "Rate must be >= 0");
                    smallTreeListed[smallTreeSpecies.Index] = true;
                    coefficients[smallTreeSpecies.Index].SmallTreeRate = smallTreeRate;
                    continue;
                }
                if (t.Length != 4 && t.Length != 5)
                    throw Error(path, lineNumber, "Expected: Species B0 B1 VarAdj [SeedlingRate]");
                if (columns == 0)
                    columns = t.Length;
                else if (columns != t.Length)
                    throw Error(path, lineNumber, "SeedlingRate must be given for all species or none");
                ISpecies species = core.Species[t[0]];
                if (species == null)
                    throw Error(path, lineNumber, t[0] + " is not a species name");
                if (coefficients[species.Index] != null)
                    throw Error(path, lineNumber, t[0] + " is listed more than once");
                double[] v = new double[] { 0, 0, 0, double.NaN };
                for (int k = 0; k < t.Length - 1; k++)
                    if (!double.TryParse(t[k + 1], NumberStyles.Float, CultureInfo.InvariantCulture, out v[k]))
                        throw Error(path, lineNumber, "\"" + t[k + 1] + "\" is not a number");
                if (v[2] < 0)
                    throw Error(path, lineNumber, "VarAdj must be >= 0");
                if (t.Length == 5 && !(v[3] >= 0 && v[3] <= 1))
                    throw Error(path, lineNumber, "SeedlingRate must be 0 to 1");
                coefficients[species.Index] = new FvsMortalityCoefficients { B0 = v[0], B1 = v[1], VarAdj = v[2], SeedlingRate = v[3] };
            }
            if (!sawLandisData)
                throw Error(path, 0, "File is empty");
            foreach (ISpecies species in core.Species)
                if (coefficients[species.Index] == null)
                    throw Error(path, 0, "No mortality parameters for species " + species.Name);

            FvsMortality.Initialize(coefficients, (int)(core.GenerateUniform() * int.MaxValue));
            core.UI.WriteLine("   Mortality: FVS-style background and density-related (GSO3 to GSO4) mortality.");
            FvsMortality.DensityUpperLimit = densityUpperLimit;
            if (densityUpperLimit != 1.0)
                core.UI.WriteLine("   Upper limit of density mortality: {0} x GSO4.", densityUpperLimit);
            FvsMortality.BackgroundInDenseStands = backgroundInDenseStands;
            if (backgroundInDenseStands)
                core.UI.WriteLine("   Background mortality also applies above GSO3.");
            if (inSmallTreeTable)
            {
                if (!(smallTreeScale > 0) || !(smallTreeExponent >= 0) || !backgroundInDenseStands)
                    throw Error(path, 0, "SmallTreeCoefficients needs SmallTreeScale (above 0), SmallTreeDensityExponent (0 or more) and BackgroundInDenseStands yes");
                FvsMortality.SetSmallTreeMortality(smallTreeScale, smallTreeExponent);
                core.UI.WriteLine("   Small trees: extra mortality rising with site RD.");
            }
            DroughtMortality.Disable();
            if (drought)
            {
                if (droughtYears == null || droughtLag < 1 || double.IsNaN(droughtMin) || double.IsNaN(droughtMax) || !inDroughtTable)
                    throw Error(path, 0, "DroughtMortality yes needs DroughtReferenceYears, DroughtLagYears (1 or more), DroughtDeficitMin, DroughtDeficitMax and DroughtCoefficients");
                DroughtMortality.Initialize(droughtCoefficients, droughtYears[0], droughtYears[1], droughtLag, droughtMin, droughtMax);
                core.UI.WriteLine("   Background mortality changes with moisture deficit (reference years {0}-{1}).", droughtYears[0], droughtYears[1]);
            }
            if (FvsMortality.SeedlingMortality)
                core.UI.WriteLine("   Seedling mortality: annual species rates below 1 inch DBH.");
        }

        private static double Number(string path, int line, string text)
        {
            double value;
            if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) || double.IsNaN(value) || double.IsInfinity(value))
                throw Error(path, line, "\"" + text + "\" is not a number");
            return value;
        }

        private static ApplicationException Error(string path, int line, string message)
        {
            return new ApplicationException(string.Format("Mortality input file {0}{1}: {2}", path,
                                            line > 0 ? ", line " + line : "", message));
        }
    }
}
