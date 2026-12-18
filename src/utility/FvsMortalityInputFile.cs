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
    /// &lt;&lt; Species  B0  B1  VarAdj
    /// AbieConc     4.3   0.011   0.55
    /// </code>
    /// Background annual rate = 1 / (1 + exp(B0 + B1 * DBH_inches)). VarAdj is FVS's species
    /// weight in density-related mortality. Every species must be listed. Text after "&gt;&gt;" is a comment.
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
                if (t.Length != 4)
                    throw Error(path, lineNumber, "Expected: Species B0 B1 VarAdj");
                ISpecies species = core.Species[t[0]];
                if (species == null)
                    throw Error(path, lineNumber, t[0] + " is not a species name");
                if (coefficients[species.Index] != null)
                    throw Error(path, lineNumber, t[0] + " is listed more than once");
                double[] v = new double[3];
                for (int k = 0; k < 3; k++)
                    if (!double.TryParse(t[k + 1], NumberStyles.Float, CultureInfo.InvariantCulture, out v[k]))
                        throw Error(path, lineNumber, "\"" + t[k + 1] + "\" is not a number");
                if (v[2] < 0)
                    throw Error(path, lineNumber, "VarAdj must be >= 0");
                coefficients[species.Index] = new FvsMortalityCoefficients { B0 = v[0], B1 = v[1], VarAdj = v[2] };
            }
            if (!sawLandisData)
                throw Error(path, 0, "File is empty");
            foreach (ISpecies species in core.Species)
                if (coefficients[species.Index] == null)
                    throw Error(path, 0, "No mortality parameters for species " + species.Name);

            FvsMortality.Initialize(coefficients, (int)(core.GenerateUniform() * int.MaxValue));
            core.UI.WriteLine("   Mortality: FVS-style background and density-related (GSO3 to GSO4) mortality.");
        }

        private static ApplicationException Error(string path, int line, string message)
        {
            return new ApplicationException(string.Format("Mortality input file {0}{1}: {2}", path,
                                            line > 0 ? ", line " + line : "", message));
        }
    }
}
