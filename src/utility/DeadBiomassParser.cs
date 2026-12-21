using Landis.Library.SnagCohorts;
using Landis.Utilities;
using System.Collections.Generic;

namespace Landis.Library.DensityCohorts
{
    /// <summary>
    /// Reads the dead biomass parameters:
    /// <code>
    /// LandisData  "Dead Biomass Parameters"
    /// MinimumSnagDBH       2.54
    /// CWDMinimumDiameters  7.62  30.48  60.96
    /// LitterDecayRate      0.30
    /// FWDDecayRate         0.10
    /// CWDDecayRate         0.05
    /// ComponentRatios
    /// >> BiomassClass  LeafB0  LeafB1  StemWoodB0  StemWoodB1  StemBarkB0  StemBarkB1
    ///    1   -4.0813  5.8816  -0.3065  -5.4240  -2.0129  -1.6805
    /// SnagSpeciesBiomass
    /// >> SnagSpecies  BiomassClass
    ///    Snag1        11
    /// LeafLongevity
    /// >> Species   Years
    ///    querrubr  1
    ///    pinubank  2.5
    /// FireReductions
    /// >> Severity  Litter  FWD   CWD   Snag  KilledFoliage
    ///    1         0.20    0.10  0.00  0.00  0.10
    ///    10        1.00    0.90  0.40  0.20  1.00
    /// </code>
    /// Biomass classes are the rows of the biomass coefficients file.  A
    /// class missing from ComponentRatios is non-woody.  Every snag species
    /// needs a SnagSpeciesBiomass row.  LeafLongevity is optional; when it
    /// is given, every tree species needs a row, and live cohorts drop
    /// foliage biomass / leaf longevity into the litter pool each year.
    /// FireReductions is optional: the fractions (0-1) of each pool a fire of
    /// each severity (the Fire.Severity site variable) consumes; severities
    /// without a row consume nothing.
    /// </summary>
    public class DeadBiomassParser
        : Landis.TextParser<DeadBiomassParameters>
    {
        private readonly ISnagSpeciesDataset snagSpecies;
        private readonly Landis.Core.ISpeciesDataset treeSpecies;
        private readonly int biomassClassCount;
        private const string LeafLongevityTable = "LeafLongevity";
        private const string FireReductionsTable = "FireReductions";

        public override string LandisDataValue
        {
            get { return "Dead Biomass Parameters"; }
        }

        public DeadBiomassParser(ISnagSpeciesDataset snagSpecies, Landis.Core.ISpeciesDataset treeSpecies,
                                 int biomassClassCount)
        {
            this.snagSpecies = snagSpecies;
            this.treeSpecies = treeSpecies;
            this.biomassClassCount = biomassClassCount;
        }

        //---------------------------------------------------------------------

        protected override DeadBiomassParameters Parse()
        {
            ReadLandisDataVar();
            DeadBiomassParameters p = new DeadBiomassParameters();

            InputVar<double> minimumSnagDBH = new InputVar<double>("MinimumSnagDBH");
            ReadVar(minimumSnagDBH);
            p.MinimumSnagDBH = CheckAtLeast(minimumSnagDBH.Value, 0);

            //  Three increasing diameters on one line
            InputVar<double> cwdMin = new InputVar<double>("CWDMinimumDiameters");
            if (AtEndOfInput || CurrentName != cwdMin.Name)
                throw NewParseException("Expected \"{0}\"", cwdMin.Name);
            StringReader line = new StringReader(CurrentLine);
            InputVar<string> label = new InputVar<string>("label");
            ReadValue(label, line);
            for (int i = 0; i < 3; i++)
            {
                ReadValue(cwdMin, line);
                p.CWDMinimumDiameters[i] = cwdMin.Value.Actual;
                if (cwdMin.Value.Actual <= 0 || (i > 0 && cwdMin.Value.Actual <= p.CWDMinimumDiameters[i - 1]))
                    throw new InputValueException(cwdMin.Value.String,
                                                  "CWDMinimumDiameters must be three increasing diameters > 0");
            }
            CheckNoDataAfter("the CWD3 minimum diameter", line);
            GetNextLine();

            InputVar<double> rate = new InputVar<double>("LitterDecayRate");
            ReadVar(rate);
            p.LitterDecayRate = CheckAtLeast(rate.Value, 0);
            rate = new InputVar<double>("FWDDecayRate");
            ReadVar(rate);
            p.FWDDecayRate = CheckAtLeast(rate.Value, 0);
            rate = new InputVar<double>("CWDDecayRate");
            ReadVar(rate);
            p.CWDDecayRate = CheckAtLeast(rate.Value, 0);

            ReadComponentRatios(p);
            ReadSnagSpecies(p);
            if (!AtEndOfInput && CurrentName == LeafLongevityTable)
                ReadLeafLongevity(p);
            if (!AtEndOfInput && CurrentName == FireReductionsTable)
                ReadFireReductions(p);

            if (!AtEndOfInput)
                throw NewParseException("Unexpected data: \"{0}\"", CurrentLine);
            return p;
        }

        //---------------------------------------------------------------------

        private void ReadComponentRatios(DeadBiomassParameters p)
        {
            const string tableName = "ComponentRatios";
            const string nextTable = "SnagSpeciesBiomass";
            ReadName(tableName);

            InputVar<int> biomassClass = new InputVar<int>("BiomassClass");
            InputVar<double> coef = new InputVar<double>("Component ratio coefficient");
            Dictionary<int, int> lineNumbers = new Dictionary<int, int>();

            while (!AtEndOfInput && CurrentName != nextTable)
            {
                StringReader line = new StringReader(CurrentLine);
                ReadValue(biomassClass, line);
                int bc = biomassClass.Value.Actual;
                if (bc < 1 || bc > biomassClassCount)
                    throw new InputValueException(biomassClass.Value.String,
                                                  "BiomassClass {0} is not between 1 and {1}, the number of classes in the biomass coefficients file",
                                                  bc, biomassClassCount);
                int previous;
                if (lineNumbers.TryGetValue(bc, out previous))
                    throw new InputValueException(biomassClass.Value.String,
                                                  "BiomassClass {0} was previously used on line {1}", bc, previous);
                lineNumbers[bc] = LineNumber;

                double[] values = new double[6];
                for (int i = 0; i < 6; i++)
                {
                    ReadValue(coef, line);
                    values[i] = coef.Value.Actual;
                }
                CheckNoDataAfter("the StemBarkB1 column", line);

                p.ComponentRatios[bc] = new ComponentRatioCoefficients
                {
                    LeafB0 = values[0], LeafB1 = values[1],
                    StemWoodB0 = values[2], StemWoodB1 = values[3],
                    StemBarkB0 = values[4], StemBarkB1 = values[5]
                };
                GetNextLine();
            }
        }

        //---------------------------------------------------------------------

        private void ReadSnagSpecies(DeadBiomassParameters p)
        {
            ReadName("SnagSpeciesBiomass");

            InputVar<string> name = new InputVar<string>("SnagSpecies");
            InputVar<int> biomassClass = new InputVar<int>("BiomassClass");
            Dictionary<string, int> lineNumbers = new Dictionary<string, int>();

            while (!AtEndOfInput && CurrentName != LeafLongevityTable && CurrentName != FireReductionsTable)
            {
                StringReader line = new StringReader(CurrentLine);
                ReadValue(name, line);
                ISnagSpecies species = snagSpecies[name.Value.Actual];
                if (species == null)
                    throw new InputValueException(name.Value.String, "{0} is not a snag species name.", name.Value.String);
                int previous;
                if (lineNumbers.TryGetValue(species.Name, out previous))
                    throw new InputValueException(name.Value.String,
                                                  "The snag species {0} was previously used on line {1}", species.Name, previous);
                lineNumbers[species.Name] = LineNumber;

                ReadValue(biomassClass, line);
                int bc = biomassClass.Value.Actual;
                if (bc < 1 || bc > biomassClassCount)
                    throw new InputValueException(biomassClass.Value.String,
                                                  "BiomassClass {0} is not between 1 and {1}", bc, biomassClassCount);
                if (!p.ComponentRatios.ContainsKey(bc))
                    throw new InputValueException(biomassClass.Value.String,
                                                  "BiomassClass {0} has no ComponentRatios row, so its snags would have no wood", bc);
                CheckNoDataAfter("the BiomassClass column", line);

                p.SnagSpecies[species.Index] = new SnagSpeciesBiomass { BiomassClass = bc };
                GetNextLine();
            }

            foreach (ISnagSpecies species in snagSpecies)
                if (!p.SnagSpecies.ContainsKey(species.Index))
                    throw NewParseException("The snag species {0} has no SnagSpeciesBiomass row", species.Name);
        }

        //---------------------------------------------------------------------

        private void ReadLeafLongevity(DeadBiomassParameters p)
        {
            ReadName(LeafLongevityTable);

            InputVar<string> name = new InputVar<string>("Species");
            InputVar<double> years = new InputVar<double>("Leaf longevity");
            Dictionary<string, int> lineNumbers = new Dictionary<string, int>();
            Dictionary<int, double> longevity = new Dictionary<int, double>();

            while (!AtEndOfInput && CurrentName != FireReductionsTable)
            {
                StringReader line = new StringReader(CurrentLine);
                ReadValue(name, line);
                Landis.Core.ISpecies species = treeSpecies[name.Value.Actual];
                if (species == null)
                    throw new InputValueException(name.Value.String, "{0} is not a species name.", name.Value.String);
                int previous;
                if (lineNumbers.TryGetValue(species.Name, out previous))
                    throw new InputValueException(name.Value.String,
                                                  "The species {0} was previously used on line {1}", species.Name, previous);
                lineNumbers[species.Name] = LineNumber;

                ReadValue(years, line);
                if (years.Value.Actual < 1)
                    throw new InputValueException(years.Value.String,
                                                  "Leaf longevity {0} is less than 1 year", years.Value.String);
                CheckNoDataAfter("the leaf longevity", line);

                longevity[species.Index] = years.Value.Actual;
                GetNextLine();
            }

            foreach (Landis.Core.ISpecies species in treeSpecies)
                if (!longevity.ContainsKey(species.Index))
                    throw NewParseException("The species {0} has no LeafLongevity row", species.Name);
            p.LeafLongevity = longevity;
        }

        //---------------------------------------------------------------------

        private void ReadFireReductions(DeadBiomassParameters p)
        {
            ReadName(FireReductionsTable);

            InputVar<int> severity = new InputVar<int>("Severity");
            InputVar<double> fraction = new InputVar<double>("Fire reduction fraction");
            string[] columns = { "Litter", "FWD", "CWD", "Snag", "KilledFoliage" };
            Dictionary<int, int> lineNumbers = new Dictionary<int, int>();
            Dictionary<int, FireReduction> table = new Dictionary<int, FireReduction>();

            while (!AtEndOfInput)
            {
                StringReader line = new StringReader(CurrentLine);
                ReadValue(severity, line);
                int s = severity.Value.Actual;
                if (s < 1 || s > 255)
                    throw new InputValueException(severity.Value.String, "Severity {0} is not between 1 and 255", s);
                int previous;
                if (lineNumbers.TryGetValue(s, out previous))
                    throw new InputValueException(severity.Value.String,
                                                  "Severity {0} was previously used on line {1}", s, previous);
                lineNumbers[s] = LineNumber;

                double[] values = new double[columns.Length];
                for (int i = 0; i < columns.Length; i++)
                {
                    ReadValue(fraction, line);
                    double f = fraction.Value.Actual;
                    if (!(f >= 0 && f <= 1))
                        throw new InputValueException(fraction.Value.String,
                                                      "The {0} reduction {1} is not between 0 and 1", columns[i], fraction.Value.String);
                    values[i] = f;
                }
                CheckNoDataAfter("the KilledFoliage column", line);

                table[s] = new FireReduction
                {
                    Litter = values[0], FWD = values[1], CWD = values[2], Snag = values[3], KilledFoliage = values[4]
                };
                GetNextLine();
            }
            p.FireReductions = table;
        }

        //---------------------------------------------------------------------

        private static double CheckAtLeast(InputValue<double> value, double minimum)
        {
            if (value.Actual < minimum)
                throw new InputValueException(value.String, "{0} is less than {1}", value.String, minimum);
            return value.Actual;
        }
    }
}
