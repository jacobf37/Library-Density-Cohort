//  Authors:  Robert M. Scheller, James B. Domingo

using Landis.Core;
using System;
using System.Collections.Generic;
using System.IO;

namespace Landis.Library.DensityCohorts
{

    public class DiameterInputs
    {
        private static Dictionary<string,Dictionary<string, IDiameterInputRecord>> allData;
        private static IDiameterInputRecord timestepData;

        public DiameterInputs()
        {
        }

        public static Dictionary<string,Dictionary<string, IDiameterInputRecord>> AllData
        {
            get {
                return allData;
            }
        }
        //---------------------------------------------------------------------

        public static void Write()
        {
            foreach(ISpecies species in EcoregionData.ModelCore.Species)
            {
                foreach(IEcoregion ecoregion in EcoregionData.ModelCore.Ecoregions)
                {
                    if (!ecoregion.Active)
                        continue;

                    EcoregionData.ModelCore.UI.WriteLine("Spp={0}, Eco={1}, Diameters={2:0.0}.", species.Name, ecoregion.Name,
                        allData[ecoregion.Name][species.Name].Diameters);

                }
            }

        }
        //---------------------------------------------------------------------
        public static void Initialize(string filename, bool writeOutput)
        {
            EcoregionData.ModelCore.UI.WriteLine("   Loading diameter input data from file \"{0}\" ...", filename);
            DiameterInputsParser parser = new DiameterInputsParser();
            try
            {
                allData = Landis.Data.Load<Dictionary<string,Dictionary<string, IDiameterInputRecord>>>(filename, parser);
                //  Built here rather than on first use, so lookups never create it concurrently
                lookupCache = new float[EcoregionData.ModelCore.Ecoregions.Count][][];
            }
            catch (FileNotFoundException)
            {
                string mesg = string.Format("Error: The file {0} does not exist", filename);
                throw new System.ApplicationException(mesg);
            }

        }

        //---------------------------------------------------------------------
        /// <summary>
        /// Diameter (cm) from the age-diameter table for an ecoregion and species: the value at the
        /// cohort's age, or else at the nearest tabulated age below it. Returns 0 when the age is
        /// below every tabulated age.
        /// </summary>
        public static float Lookup(IEcoregion ecoregion, ISpecies species, int age)
        {
            //  Each ecoregion/species table is expanded once into an array by age (with the
            //  nearest-tabulated-age-below rule already applied), since this is called per
            //  cohort many times each step.
            if (lookupCache == null)
                lookupCache = new float[EcoregionData.ModelCore.Ecoregions.Count][][];
            float[][] byEcoregion = lookupCache[ecoregion.Index];
            if (byEcoregion == null)
                byEcoregion = lookupCache[ecoregion.Index] = new float[EcoregionData.ModelCore.Species.Count][];
            float[] byAge = byEcoregion[species.Index];
            if (byAge == null)
                byAge = byEcoregion[species.Index] = ExpandTable(allData[ecoregion.Name][species.Name].Diameters);

            if (age < 0 || byAge.Length == 0)
                return 0f;
            return age < byAge.Length ? byAge[age] : byAge[byAge.Length - 1];
        }

        private static float[][][] lookupCache;   // [ecoregion index][species index][age]

        private static float[] ExpandTable(Dictionary<int, double> diameters)
        {
            int maxAge = -1;
            foreach (int tableAge in diameters.Keys)
                maxAge = Math.Max(maxAge, tableAge);
            float[] byAge = new float[maxAge + 1];
            float current = 0f;
            for (int a = 0; a <= maxAge; a++)
            {
                double value;
                if (diameters.TryGetValue(a, out value))
                    current = (float)value;
                byAge[a] = current;
            }
            return byAge;
        }
    }

}
