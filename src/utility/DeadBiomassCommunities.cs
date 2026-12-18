using Landis.Utilities;
using System;
using System.Collections.Generic;

namespace Landis.Library.DensityCohorts
{
    /// <summary>
    /// The dead biomass pools of a site (g m-2).
    /// </summary>
    public struct DeadBiomassPools
    {
        public double Litter;
        public double FWD;
        public double CWD1;
        public double CWD2;
        public double CWD3;
    }

    /// <summary>
    /// Initial dead biomass communities: starting pool amounts by map code.
    /// </summary>
    public class DeadBiomassCommunities
    {
        private readonly Dictionary<uint, DeadBiomassPools> communities = new Dictionary<uint, DeadBiomassPools>();

        public void Add(uint mapCode, DeadBiomassPools pools)
        {
            communities[mapCode] = pools;
        }

        /// <summary>
        /// Finds the pools for a map code; false if the map code is not in
        /// the file.
        /// </summary>
        public bool TryFind(uint mapCode, out DeadBiomassPools pools)
        {
            return communities.TryGetValue(mapCode, out pools);
        }
    }

    /// <summary>
    /// Reads initial dead biomass communities:
    /// <code>
    /// LandisData  "Dead Biomass Communities"
    /// MapCode  1
    /// Litter   150      &lt;&lt; g m-2
    /// FWD      60
    /// CWD1     300
    /// MapCode  2
    /// </code>
    /// Each map code lists any of the pools Litter, FWD, CWD1, CWD2 and
    /// CWD3, in any order; pools not listed start at 0.
    /// </summary>
    public class DeadBiomassCommunitiesParser
        : Landis.TextParser<DeadBiomassCommunities>
    {
        public static readonly string[] PoolNames = { "Litter", "FWD", "CWD1", "CWD2", "CWD3" };

        public override string LandisDataValue
        {
            get { return "Dead Biomass Communities"; }
        }

        protected override DeadBiomassCommunities Parse()
        {
            ReadLandisDataVar();
            DeadBiomassCommunities dataset = new DeadBiomassCommunities();

            InputVar<uint> mapCode = new InputVar<uint>("MapCode");
            InputVar<string> poolName = new InputVar<string>("Pool");
            InputVar<double> amount = new InputVar<double>("Amount (g m-2)");
            Dictionary<uint, int> mapCodeLineNumbers = new Dictionary<uint, int>();

            while (!AtEndOfInput)
            {
                int mapCodeLine = LineNumber;
                ReadVar(mapCode);
                int previous;
                if (mapCodeLineNumbers.TryGetValue(mapCode.Value.Actual, out previous))
                    throw new InputValueException(mapCode.Value.String,
                                                  "The map code {0} was previously used on line {1}",
                                                  mapCode.Value.Actual, previous);
                mapCodeLineNumbers[mapCode.Value.Actual] = mapCodeLine;

                double[] values = new double[PoolNames.Length];
                Dictionary<int, int> poolLineNumbers = new Dictionary<int, int>();

                while (!AtEndOfInput && CurrentName != mapCode.Name)
                {
                    StringReader line = new StringReader(CurrentLine);
                    ReadValue(poolName, line);
                    int pool = Array.FindIndex(PoolNames, n => string.Equals(n, poolName.Value.Actual, StringComparison.OrdinalIgnoreCase));
                    if (pool < 0)
                        throw new InputValueException(poolName.Value.String,
                                                      "\"{0}\" is not a dead biomass pool; expected one of {1}",
                                                      poolName.Value.String, string.Join(", ", PoolNames));
                    if (poolLineNumbers.TryGetValue(pool, out previous))
                        throw new InputValueException(poolName.Value.String,
                                                      "The pool {0} was previously given on line {1}",
                                                      PoolNames[pool], previous);
                    poolLineNumbers[pool] = LineNumber;

                    ReadValue(amount, line);
                    if (amount.Value.Actual < 0 || double.IsNaN(amount.Value.Actual) || double.IsInfinity(amount.Value.Actual))
                        throw new InputValueException(amount.Value.String,
                                                      "{0} is not a number >= 0", amount.Value.String);
                    CheckNoDataAfter("the " + PoolNames[pool] + " amount", line);
                    values[pool] = amount.Value.Actual;
                    GetNextLine();
                }

                dataset.Add(mapCode.Value.Actual, new DeadBiomassPools
                {
                    Litter = values[0], FWD = values[1], CWD1 = values[2], CWD2 = values[3], CWD3 = values[4]
                });
            }

            return dataset;
        }
    }
}
