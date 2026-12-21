//  Climate multiplier for dynamic diameter growth.
//
//  A relative multiplier on DDS, in the spirit of Climate-FVS: the ln(DDS) coefficients stay as fitted,
//  and growth is scaled by how the climate of a recent window of years differs from a reference period:
//
//      multiplier = exp( CMD * (CMD_w - CMD_ref) + LnPPT * ln(PPT_w / PPT_ref) + TAVE * (TAVE_w - TAVE_ref) )
//
//  clamped to [MinMultiplier, MaxMultiplier]. The annual variables are defined exactly as in the FIA fit
//  (fvs-diameter-growth/fia-fit/climate_vars.py), so fitted anomaly coefficients can be used directly.

using Landis.Core;
using System;
using System.Collections.Generic;

namespace Landis.Library.DensityCohorts
{
    /// <summary>
    /// One year's (or the mean of several years') climate summary.
    /// </summary>
    public struct AnnualClimateSummary
    {
        /// <summary>Mean of the 12 monthly (Tmax + Tmin) / 2, deg C.</summary>
        public double Tave;
        /// <summary>Total precipitation, mm.</summary>
        public double Ppt;
        /// <summary>Climatic moisture deficit, mm: sum over months of max(0, Hargreaves PET - precipitation).</summary>
        public double Cmd;
    }

    //-------------------------------------------------------------------------

    /// <summary>
    /// Climate coefficients for one species. Each multiplies an anomaly from the reference period.
    /// </summary>
    public class ClimateGrowthCoefficients
    {
        public double CMD;     // per mm of climatic moisture deficit above the reference
        public double LnPPT;   // per unit of ln(PPT / reference PPT)
        public double TAVE;    // per deg C above the reference mean temperature
    }

    //-------------------------------------------------------------------------

    /// <summary>
    /// Climate multiplier on DDS. The succession extension supplies each ecoregion's window and reference
    /// climate with SetClimate before growth; until then (and for species without coefficients) it is 1.
    /// </summary>
    public static class ClimateGrowth
    {
        private static readonly int[] DaysInMonth = { 31, 28, 31, 30, 31, 30, 31, 31, 30, 31, 30, 31 };
        private static readonly int[] MiddleDay = { 15, 46, 74, 105, 135, 166, 196, 227, 258, 288, 319, 349 };

        private static ClimateGrowthCoefficients[] coefficients;   // by species index; null = no climate effect
        private static Dictionary<int, double[]> multipliers = new Dictionary<int, double[]>();   // ecoregion index -> by species

        /// <summary>True when the diameter growth input file has a ClimateCoefficients table.</summary>
        public static bool Enabled { get; private set; }

        /// <summary>First and last calendar years of the reference period.</summary>
        public static int ReferenceFirstYear { get; private set; }
        public static int ReferenceLastYear { get; private set; }

        /// <summary>Years of climate averaged for each growth step, ending in the step's last year. 0 = the step's own years.</summary>
        public static int WindowYears { get; private set; }

        public static double MinMultiplier { get; private set; } = 0.2;
        public static double MaxMultiplier { get; private set; } = 3.0;

        //---------------------------------------------------------------------

        public static void Initialize(ClimateGrowthCoefficients[] speciesCoefficients, int referenceFirstYear,
                                      int referenceLastYear, int windowYears, double minMultiplier, double maxMultiplier)
        {
            if (referenceLastYear < referenceFirstYear)
                throw new ArgumentException("The climate reference period ends before it starts.");
            if (windowYears < 0)
                throw new ArgumentException("ClimateWindowYears must be >= 0.");
            if (minMultiplier < 0 || maxMultiplier < minMultiplier)
                throw new ArgumentException("Need 0 <= ClimateMultiplierMin <= ClimateMultiplierMax.");
            coefficients = speciesCoefficients;
            ReferenceFirstYear = referenceFirstYear;
            ReferenceLastYear = referenceLastYear;
            WindowYears = windowYears;
            MinMultiplier = minMultiplier;
            MaxMultiplier = maxMultiplier;
            multipliers.Clear();
            Enabled = true;
        }

        //---------------------------------------------------------------------

        public static bool HasCoefficients(ISpecies species)
        {
            return coefficients != null && coefficients[species.Index] != null;
        }

        //---------------------------------------------------------------------

        /// <summary>
        /// Sets an ecoregion's multipliers from its window and reference climate.
        /// </summary>
        public static void SetClimate(IEcoregion ecoregion, AnnualClimateSummary window, AnnualClimateSummary reference)
        {
            if (!Enabled)
                return;
            double[] bySpecies = new double[coefficients.Length];
            for (int i = 0; i < coefficients.Length; i++)
                bySpecies[i] = Multiplier(coefficients[i], window, reference);
            multipliers[ecoregion.Index] = bySpecies;
        }

        //---------------------------------------------------------------------

        /// <summary>
        /// DDS multiplier for a species in an ecoregion (1 when not set).
        /// </summary>
        public static double Multiplier(ISpecies species, IEcoregion ecoregion)
        {
            double[] bySpecies;
            if (!Enabled || !multipliers.TryGetValue(ecoregion.Index, out bySpecies))
                return 1.0;
            return bySpecies[species.Index];
        }

        //---------------------------------------------------------------------

        /// <summary>
        /// The multiplier for one set of coefficients (1 when null).
        /// </summary>
        public static double Multiplier(ClimateGrowthCoefficients c, AnnualClimateSummary window, AnnualClimateSummary reference)
        {
            if (c == null)
                return 1.0;
            double lnPptAnomaly = (window.Ppt > 0 && reference.Ppt > 0) ? Math.Log(window.Ppt / reference.Ppt) : 0.0;
            double ln = c.CMD * (window.Cmd - reference.Cmd)
                      + c.LnPPT * lnPptAnomaly
                      + c.TAVE * (window.Tave - reference.Tave);
            return Math.Min(MaxMultiplier, Math.Max(MinMultiplier, Math.Exp(ln)));
        }

        //---------------------------------------------------------------------

        /// <summary>
        /// Annual climate from 12 monthly values: maximum and minimum temperature (deg C) and precipitation (mm).
        /// </summary>
        public static AnnualClimateSummary Annual(double[] tmax, double[] tmin, double[] precipMm, double latitude)
        {
            var summary = new AnnualClimateSummary();
            for (int m = 0; m < 12; m++)
            {
                double pet = HargreavesPET(tmax[m], tmin[m], latitude, m);
                summary.Tave += (tmax[m] + tmin[m]) / 2.0 / 12.0;
                summary.Ppt += precipMm[m];
                summary.Cmd += Math.Max(0.0, pet - precipMm[m]);
            }
            return summary;
        }

        //---------------------------------------------------------------------

        /// <summary>
        /// Monthly Hargreaves potential evapotranspiration (mm) for month index 0-11.
        /// </summary>
        public static double HargreavesPET(double tmax, double tmin, double latitude, int month)
        {
            double tmean = (tmax + tmin) / 2.0;
            double pet = 0.0023 * 0.408 * ExtraterrestrialRadiation(latitude, month) * (tmean + 17.8)
                       * Math.Sqrt(Math.Max(tmax - tmin, 0.0)) * DaysInMonth[month];
            return Math.Max(pet, 0.0);
        }

        //---------------------------------------------------------------------

        /// <summary>
        /// Extraterrestrial radiation (MJ/m2/day) on the middle day of a month (FAO-56 equation 21).
        /// </summary>
        public static double ExtraterrestrialRadiation(double latitude, int month)
        {
            double phi = latitude * Math.PI / 180.0;
            double j = MiddleDay[month];
            double dr = 1.0 + 0.033 * Math.Cos(2.0 * Math.PI * j / 365.0);
            double declination = 0.409 * Math.Sin(2.0 * Math.PI * j / 365.0 - 1.39);
            double ws = Math.Acos(Math.Max(-1.0, Math.Min(1.0, -Math.Tan(phi) * Math.Tan(declination))));
            return 24.0 * 60.0 / Math.PI * 0.0820 * dr
                 * (ws * Math.Sin(phi) * Math.Sin(declination) + Math.Cos(phi) * Math.Cos(declination) * Math.Sin(ws));
        }

        //---------------------------------------------------------------------

        /// <summary>
        /// Mean of several years' summaries (temperature, precipitation and deficit each averaged).
        /// </summary>
        public static AnnualClimateSummary Mean(IList<AnnualClimateSummary> years)
        {
            var mean = new AnnualClimateSummary();
            if (years.Count == 0)
                return mean;
            foreach (AnnualClimateSummary y in years)
            {
                mean.Tave += y.Tave;
                mean.Ppt += y.Ppt;
                mean.Cmd += y.Cmd;
            }
            mean.Tave /= years.Count;
            mean.Ppt /= years.Count;
            mean.Cmd /= years.Count;
            return mean;
        }
    }
}
