//  Optional drought multiplier on background mortality.
//
//  Each year's background hazard is multiplied by
//
//      exp( Effect * (min(max(z, DroughtDeficitMin), DroughtDeficitMax) - Baseline) )
//
//  where z is the ecoregion's climatic moisture deficit (ClimateGrowth.Annual: Hargreaves PET minus
//  precipitation, summed over months), averaged over the DroughtLagYears calendar years before that
//  year, as standard deviations of annual deficit from its mean over DroughtReferenceYears. Effect
//  and Baseline are species values; the multiplier is 1 when z equals Baseline. The limits keep it
//  inside the range of deficits in the data it was fitted to.
//
//  The multiplier acts on the hazard, so a step's mortality is 1 - (1 - rate)^(sum of its years'
//  multipliers). Density mortality and seedling mortality are not changed.

using Landis.Core;
using System;
using System.Collections.Generic;

namespace Landis.Library.DensityCohorts
{
    /// <summary>
    /// Drought coefficients for one species.
    /// </summary>
    public class DroughtMortalityCoefficients
    {
        public double Effect;     // change in ln(hazard) per standard deviation of deficit
        public double Baseline;   // standardized deficit at which the multiplier is 1
    }

    //-------------------------------------------------------------------------

    /// <summary>
    /// The succession extension supplies each ecoregion's standardized deficits with SetClimate before
    /// mortality; until then the multiplier is 1.
    /// </summary>
    public static class DroughtMortality
    {
        private static DroughtMortalityCoefficients[] coefficients;   // by species index; null = no effect
        private static Dictionary<int, double[]> meanMultipliers = new Dictionary<int, double[]>();   // ecoregion index -> by species

        public static bool Enabled { get; private set; }
        public static int ReferenceFirstYear { get; private set; }
        public static int ReferenceLastYear { get; private set; }
        public static int LagYears { get; private set; }
        public static double DeficitMin { get; private set; }
        public static double DeficitMax { get; private set; }

        public static void Disable()
        {
            Enabled = false;
            meanMultipliers.Clear();
        }

        //---------------------------------------------------------------------

        public static void Initialize(DroughtMortalityCoefficients[] speciesCoefficients, int referenceFirstYear,
                                      int referenceLastYear, int lagYears, double deficitMin, double deficitMax)
        {
            if (referenceLastYear <= referenceFirstYear)
                throw new ArgumentException("DroughtReferenceYears needs at least two years, first year first.");
            if (lagYears < 1)
                throw new ArgumentException("DroughtLagYears must be >= 1.");
            if (deficitMax < deficitMin)
                throw new ArgumentException("DroughtDeficitMax must be >= DroughtDeficitMin.");
            coefficients = speciesCoefficients;
            ReferenceFirstYear = referenceFirstYear;
            ReferenceLastYear = referenceLastYear;
            LagYears = lagYears;
            DeficitMin = deficitMin;
            DeficitMax = deficitMax;
            meanMultipliers.Clear();
            Enabled = true;
        }

        //---------------------------------------------------------------------

        public static bool HasCoefficients(ISpecies species)
        {
            return coefficients != null && coefficients[species.Index] != null;
        }

        //---------------------------------------------------------------------

        /// <summary>
        /// Hazard multiplier of one year for one set of coefficients (1 when null).
        /// </summary>
        public static double Multiplier(DroughtMortalityCoefficients c, double standardizedDeficit)
        {
            if (c == null)
                return 1.0;
            double z = Math.Min(DeficitMax, Math.Max(DeficitMin, standardizedDeficit));
            return Math.Exp(c.Effect * (z - c.Baseline));
        }

        //---------------------------------------------------------------------

        /// <summary>
        /// Sets an ecoregion's multipliers for a step from the standardized deficit of each of its years.
        /// </summary>
        public static void SetClimate(IEcoregion ecoregion, IList<double> standardizedDeficits)
        {
            if (!Enabled)
                return;
            double[] bySpecies = new double[coefficients.Length];
            for (int i = 0; i < coefficients.Length; i++)
            {
                double sum = 0;
                foreach (double z in standardizedDeficits)
                    sum += Multiplier(coefficients[i], z);
                bySpecies[i] = sum / standardizedDeficits.Count;
            }
            meanMultipliers[ecoregion.Index] = bySpecies;
        }

        //---------------------------------------------------------------------

        /// <summary>
        /// Mean of the current step's yearly multipliers for a species in an ecoregion (1 when off or not set).
        /// </summary>
        public static double MeanMultiplier(ISpecies species, IEcoregion ecoregion)
        {
            double[] bySpecies;
            if (!Enabled || !meanMultipliers.TryGetValue(ecoregion.Index, out bySpecies))
                return 1.0;
            return bySpecies[species.Index];
        }
    }
}
