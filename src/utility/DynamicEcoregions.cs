//  Authors:  Robert M. Scheller, James B. Domingo

using Landis.Core;
using System.Collections.Generic;
using System.IO;

namespace Landis.Library.DensityCohorts
{

    public class DynamicEcoregions
    {
        private static Dictionary<int, IDynamicEcoregionRecord[]> ecoRegData;
        private static IDynamicEcoregionRecord[] timestepData;
        public static ICore ModelCore;

        public static Landis.Library.Parameters.SpeciesEcoregionAuxParm<double> EstablishProbability;
        public DynamicEcoregions()
        {
        }

        public static Dictionary<int, IDynamicEcoregionRecord[]> EcoRegData
        {
            get {
                return ecoRegData;
            }
        }
        //---------------------------------------------------------------------
        public static IDynamicEcoregionRecord[] TimestepData
        {
            get {
                return timestepData;
            }
            set {
                timestepData = value;
            }
        }

        public static void Write()
        {

            foreach(IEcoregion ecoregion in EcoregionData.ModelCore.Ecoregions)
            {
                if (!ecoregion.Active)
                    continue;

                EcoregionData.ModelCore.UI.WriteLine("Eco={0}, GSO_1={1:0.0}, GSO_2={2:0.0}, GSO_3={3:0.0}, GSO_4={4:0.0}.", ecoregion.Name,
                    timestepData[ecoregion.Index].GSO1, timestepData[ecoregion.Index].GSO2, timestepData[ecoregion.Index].GSO3,
                    timestepData[ecoregion.Index].GSO4);

            }
            

        }
        //---------------------------------------------------------------------
        public static void Initialize(string filename, bool writeOutput)
        {
            EcoregionData.ModelCore.UI.WriteLine("   Loading dynamic input data from file \"{0}\" ...", filename);
            DynamicEcoregionParser parser = new DynamicEcoregionParser();
            try
            {
                ecoRegData = Landis.Data.Load<Dictionary<int, IDynamicEcoregionRecord[]>>(filename, parser);
            }
            catch (FileNotFoundException)
            {
                string mesg = string.Format("Error: The file {0} does not exist", filename);
                throw new System.ApplicationException(mesg);
            }

            if (!ecoRegData.ContainsKey(0))
                throw new System.ApplicationException(string.Format("The dynamic ecoregion file {0} has no year 0 rows.", filename));
            timestepData = ecoRegData[0];
            thresholdsAppliedThrough = int.MinValue;
            establishmentAppliedThrough = int.MinValue;
            EstablishProbability = null;
        }

        //  Years of the dynamic files applied so far (int.MinValue: none yet).
        private static int establishmentAppliedThrough = int.MinValue;
        private static int thresholdsAppliedThrough = int.MinValue;

        /// <summary>
        /// Brings the establishment probabilities up to date for a year: every year in the
        /// dynamic input file after the last one applied, up to and including this year, is
        /// applied in order. A species and ecoregion pair a year leaves out keeps its value
        /// from earlier years. A year that is not a succession timestep is applied at the
        /// next timestep after it. (This used to apply only a year that matched the current
        /// time exactly, and set the pairs it left out to 0.)
        /// </summary>
        public static void ChangeDynamicParameters(int year)
        {
            if (establishmentAppliedThrough >= year)
                return;

            if (EstablishProbability == null)
                EstablishProbability = new Landis.Library.Parameters.SpeciesEcoregionAuxParm<double>(EcoregionData.ModelCore.Species, EcoregionData.ModelCore.Ecoregions);

            foreach (int inputYear in YearsToApply(DynamicInputs.AllData.Keys, establishmentAppliedThrough, year))
            {
                int missingAtYear0 = 0;
                DynamicInputs.TimestepData = DynamicInputs.AllData[inputYear];
                LogLateYear("establishment probabilities", inputYear, year);

                foreach (ISpecies species in EcoregionData.ModelCore.Species)
                {
                    foreach (IEcoregion ecoregion in EcoregionData.ModelCore.Ecoregions)
                    {
                        if (!ecoregion.Active)
                            continue;

                        if (DynamicInputs.TimestepData[species.Index, ecoregion.Index] == null)
                        {
                            if (inputYear == 0)
                                missingAtYear0++;
                            continue;
                        }

                        EstablishProbability[species, ecoregion] = DynamicInputs.TimestepData[species.Index, ecoregion.Index].ProbEst;
                    }
                }
                if (missingAtYear0 > 0)
                    EcoregionData.ModelCore.UI.WriteLine("   WARNING: {0} species and active ecoregion pairs have no year 0 establishment probability; they are 0 until a later year sets them.", missingAtYear0);
            }
            establishmentAppliedThrough = year;
        }

        /// <summary>
        /// Brings the growing space thresholds (GSO1-GSO4) up to date for a year, the same way
        /// as ChangeDynamicParameters: years after the last one applied, up to and including
        /// this year, in order. An ecoregion a year leaves out keeps its thresholds.
        /// </summary>
        public static void ApplyThresholdsThrough(int year)
        {
            if (thresholdsAppliedThrough >= year)
                return;

            foreach (int inputYear in YearsToApply(ecoRegData.Keys, thresholdsAppliedThrough, year))
            {
                timestepData = ecoRegData[inputYear];
                LogLateYear("growing space thresholds", inputYear, year);
                if (inputYear == 0)
                {
                    foreach (IEcoregion ecoregion in EcoregionData.ModelCore.Ecoregions)
                        if (ecoregion.Active && timestepData[ecoregion.Index] == null)
                            throw new System.ApplicationException(string.Format(
                                "The dynamic ecoregion file has no year 0 growing space thresholds for active ecoregion {0}.", ecoregion.Name));
                }
                EcoregionData.EcoregionDynamicChange(timestepData);
            }
            thresholdsAppliedThrough = year;
        }

        private static List<int> YearsToApply(IEnumerable<int> years, int after, int through)
        {
            List<int> list = new List<int>();
            foreach (int y in years)
                if (y > after && y <= through)
                    list.Add(y);
            list.Sort();
            return list;
        }

        private static void LogLateYear(string what, int inputYear, int year)
        {
            if (inputYear != year)
                EcoregionData.ModelCore.UI.WriteLine("   Applying year {0} {1} at year {2} (the first succession timestep after it).", inputYear, what, year);
        }
    }

}
