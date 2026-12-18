//  Authors:  Robert M. Scheller, James B. Domingo

using Landis.Core;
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
            Dictionary<int, double> diameters = allData[ecoregion.Name][species.Name].Diameters;
            double value;
            if (diameters.TryGetValue(age, out value))
                return (float)value;

            int nearestAge = -1;
            foreach (int tableAge in diameters.Keys)
            {
                if (tableAge <= age && tableAge > nearestAge)
                    nearestAge = tableAge;
            }
            return nearestAge < 0 ? 0f : (float)diameters[nearestAge];
        }
    }

}
