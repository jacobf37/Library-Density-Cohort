//  Dynamic diameter growth for density cohorts.
//
//  An FVS-style large-tree diameter increment model (ln of the change in squared
//  inside-bark diameter, "ln(DDS)") with the crown ratio terms dropped. See
//  DiameterGrowthInputFile for the input file and the meaning of each coefficient.

using Landis.Core;
using Landis.SpatialModeling;
using System;
using System.Collections.Generic;

namespace Landis.Library.DensityCohorts
{
    /// <summary>
    /// Site attributes used by the diameter growth model. Elevation is in meters, slope and
    /// aspect are in degrees (aspect clockwise from north), and site index is in the units its
    /// coefficients were fitted in (FVS uses feet).
    /// </summary>
    public struct DiameterGrowthSite
    {
        public double Elevation;
        public double SiteIndex;
        public double Slope;
        public double Aspect;
    }

    //-------------------------------------------------------------------------

    /// <summary>
    /// Coefficients of the diameter growth equation for one species. Units are FVS's:
    /// DBH in inches, basal area in ft2/acre, elevation in hundreds of feet, slope as a
    /// proportion (rise over run) and aspect in radians.
    /// </summary>
    public class DiameterGrowthCoefficients
    {
        public double Intercept;
        public double LnDbh;          // ln(D)
        public double DbhSquared;     // D^2
        public double BalOverLnDbh;   // BAL / ln(D + 1)
        public double Bal;            // BAL
        public double LnBA;           // ln(BA)
        public double BA;             // BA
        public double RD;             // site relative density (Density Succession's site RD / GSO)
        public double RelDbh;         // D / largest cohort D on the site
        public double LnSI;           // ln(site index)
        public double Elev;           // elevation (100s of ft)
        public double ElevSquared;    // elevation^2
        public double Slope;          // slope
        public double SlopeSquared;   // slope^2
        public double SlopeSinAsp;    // slope * sin(aspect)
        public double SlopeCosAsp;    // slope * cos(aspect)
        public double BarkB0;         // bark ratio = BarkB0 + BarkB1 / D
        public double BarkB1;
        public double MinDiameter;    // cm; smaller cohorts follow the age-diameter table
        public double Multiplier;     // multiplies DDS
    }

    //-------------------------------------------------------------------------

    /// <summary>
    /// Grows cohort diameters each succession timestep with the ln(DDS) equation.
    /// </summary>
    public static class DiameterGrowth
    {
        private const double CmPerInch = 2.54;
        private const double SquareMetersPerAcre = 4046.8564224;
        private const double FeetPerMeter = 3.280839895;
        private const double BasalAreaFactor = 0.005454154;  // ft2 per in2 of DBH^2
        private const double MinLnDDS = -9.21;               // same floor as FVS

        private static DiameterGrowthCoefficients[] coefficients;  // by species index; null = table only

        /// <summary>True once Initialize has been called. Cohort diameters are then state.</summary>
        public static bool Enabled { get; private set; }

        /// <summary>Length (years) of the growth period the coefficients were fitted for.</summary>
        public static double PeriodYears { get; private set; }

        /// <summary>Site attributes per site.</summary>
        public static ISiteVar<DiameterGrowthSite> Sites { get; private set; }

        /// <summary>
        /// Site RD at which the density taper starts (DDS multiplier 1 below it). Negative turns
        /// the taper off. Above it the multiplier falls linearly to DensityTaperMinimum at the
        /// ecoregion's GSO4 (the self-thinning threshold), and stays there above GSO4. It stands in
        /// for the crown-ratio slowdown that FVS's growth equations carry and these do not.
        /// </summary>
        public static double DensityTaperStartRD { get; private set; } = -1.0;

        /// <summary>DDS multiplier at and above GSO4 when the density taper is on.</summary>
        public static double DensityTaperMinimum { get; private set; } = 1.0;

        /// <summary>Sets the density taper (see DensityTaperStartRD). startRD &lt; 0 turns it off.</summary>
        public static void SetDensityTaper(double startRD, double minimum)
        {
            if (startRD >= 0 && (minimum < 0 || minimum > 1))
                throw new ArgumentException("DensityTaperMinimum must be between 0 and 1.");
            DensityTaperStartRD = startRD;
            DensityTaperMinimum = minimum;
        }

        /// <summary>DDS multiplier for a site's relative density, given its GSO4.</summary>
        public static double DensityTaper(double siteRD, double gso4)
        {
            if (DensityTaperStartRD < 0 || siteRD <= DensityTaperStartRD)
                return 1.0;
            if (siteRD >= gso4 || gso4 <= DensityTaperStartRD)
                return DensityTaperMinimum;
            double f = (siteRD - DensityTaperStartRD) / (gso4 - DensityTaperStartRD);
            return 1.0 - f * (1.0 - DensityTaperMinimum);
        }

        //---------------------------------------------------------------------

        /// <summary>
        /// Turns on dynamic diameter growth.
        /// </summary>
        /// <param name="periodYears">Growth period the coefficients predict (FVS: 10 in most variants).</param>
        /// <param name="speciesCoefficients">Coefficients by species index. A null entry keeps that
        /// species on the age-diameter table.</param>
        /// <param name="sites">Elevation, site index, slope and aspect per site.</param>
        public static void Initialize(double periodYears,
                                      DiameterGrowthCoefficients[] speciesCoefficients,
                                      ISiteVar<DiameterGrowthSite> sites)
        {
            if (periodYears <= 0)
                throw new ArgumentException("The diameter growth period must be > 0 years.");
            PeriodYears = periodYears;
            coefficients = speciesCoefficients;
            Sites = sites;
            Enabled = true;
        }

        //---------------------------------------------------------------------

        /// <summary>
        /// True when the species has growth coefficients.
        /// </summary>
        public static bool HasCoefficients(ISpecies species)
        {
            return coefficients != null && coefficients[species.Index] != null;
        }

        //---------------------------------------------------------------------

        /// <summary>
        /// Grows the diameter of every cohort on a site over the given number of years. All
        /// predictors use the site's state at the start of the step, as FVS does. Ages are not
        /// changed here.
        /// </summary>
        public static void GrowSite(SiteCohorts siteCohorts, int years)
        {
            if (!Enabled || siteCohorts == null || years <= 0)
                return;

            Cohort.SetSiteAccessFunctions(siteCohorts);
            ActiveSite site = siteCohorts.Site;
            IEcoregion ecoregion = siteCohorts.Ecoregion;
            List<Cohort> cohorts = siteCohorts.AllCohorts;
            if (cohorts.Count == 0)
                return;

            //  Start-of-step diameters (cm). Cohorts with no stored diameter start from the table.
            int n = cohorts.Count;
            double[] dbhCm = new double[n];
            bool[] counts = new bool[n];
            double cellAcres = EcoregionData.ModelCore.CellLength * EcoregionData.ModelCore.CellLength / SquareMetersPerAcre;
            double totalBA = 0.0;
            double maxDbh = 0.0;
            for (int i = 0; i < n; i++)
            {
                Cohort cohort = cohorts[i];
                double d = cohort.Data.Diameter > 0 ? cohort.Data.Diameter : DiameterInputs.Lookup(ecoregion, cohort.Species, cohort.Age);
                dbhCm[i] = d;
                counts[i] = SpeciesParameters.SpeciesDensity.AllSpecies[cohort.Species.Index].SpType != 3 && cohort.Treenumber > 0 && d > 0;
                if (!counts[i])
                    continue;
                double dIn = d / CmPerInch;
                totalBA += BasalAreaFactor * dIn * dIn * cohort.Treenumber / cellAcres;
                maxDbh = Math.Max(maxDbh, d);
            }

            DiameterGrowthSite siteData = Sites[site];
            double siteRD = SiteVars.SiteRD[site];
            double elev = siteData.Elevation * FeetPerMeter / 100.0;
            double slope = Math.Tan(Math.Min(siteData.Slope, 89.0) * Math.PI / 180.0);
            double aspect = siteData.Aspect * Math.PI / 180.0;
            double scale = years / PeriodYears * DensityTaper(siteRD, EcoregionData.GSO4[ecoregion]);

            //  Basal area in larger cohorts (ft2/acre) for every cohort, from one sort by diameter
            //  (largest first) and a running sum, instead of a loop over all cohorts per cohort.
            double[] balByCohort = new double[n];
            int[] bySize = new int[n];
            for (int i = 0; i < n; i++) bySize[i] = i;
            Array.Sort(bySize, (x, y) => dbhCm[y].CompareTo(dbhCm[x]));
            double larger = 0.0;
            for (int k = 0; k < n; )
            {
                int end = k;
                double tie = 0.0;
                while (end < n && dbhCm[bySize[end]] == dbhCm[bySize[k]])
                {
                    int j = bySize[end++];
                    if (counts[j])
                    {
                        double dj = dbhCm[j] / CmPerInch;
                        tie += BasalAreaFactor * dj * dj * cohorts[j].Treenumber / cellAcres;
                    }
                }
                for (int t = k; t < end; t++)
                    balByCohort[bySize[t]] = larger;   // strictly larger cohorts only
                larger += tie;
                k = end;
            }

            for (int i = 0; i < n; i++)
            {
                Cohort cohort = cohorts[i];
                DiameterGrowthCoefficients c = coefficients[cohort.Species.Index];
                double d = dbhCm[i];
                float newDbh;

                //  Species without coefficients, and cohorts still below the species' minimum
                //  diameter, grow by the age-diameter table's increment over this step, added
                //  to their own diameter, so a cohort's DBH stays independent of its age.
                if (c == null || !counts[i] || d < c.MinDiameter)
                {
                    float tableIncrement = DiameterInputs.Lookup(ecoregion, cohort.Species, cohort.Age + years)
                                         - DiameterInputs.Lookup(ecoregion, cohort.Species, cohort.Age);
                    newDbh = (float)(d + Math.Max(0.0, tableIncrement));
                }
                else
                {
                    double dIn = Math.Max(d / CmPerInch, 0.1);

                    double bal = balByCohort[i];

                    double lnDDS = PredictLnDDS(c, dIn, bal, totalBA, siteRD, maxDbh > 0 ? d / maxDbh : 1.0,
                                                siteData.SiteIndex, elev, slope, aspect);
                    double dds = Math.Exp(lnDDS) * c.Multiplier * scale
                               * ClimateGrowth.Multiplier(cohort.Species, ecoregion);

                    //  Inside-bark growth, converted back to outside bark
                    double bark = Math.Min(1.0, Math.Max(0.5, c.BarkB0 + c.BarkB1 / dIn));
                    double dib = bark * dIn;
                    double newDIn = Math.Sqrt(dib * dib + dds) / bark;
                    newDbh = (float)(Math.Max(newDIn, dIn) * CmPerInch);
                }

                float maxDia = SpeciesParameters.SpeciesDensity.AllSpecies[cohort.Species.Index].MaxDia;
                if (maxDia > 0 && newDbh > maxDia)
                    newDbh = (float)Math.Max(maxDia, d);

                cohort.SetDiameter(newDbh);
            }
        }

        //---------------------------------------------------------------------

        /// <summary>
        /// ln(DDS) for one cohort, in FVS units (see DiameterGrowthCoefficients), floored at -9.21.
        /// </summary>
        public static double PredictLnDDS(DiameterGrowthCoefficients c, double dbhInches, double bal, double ba,
                                          double rd, double relDbh, double siteIndex, double elevHundredsFt,
                                          double slope, double aspectRadians)
        {
            double lnDDS = c.Intercept
                + c.LnDbh * Math.Log(dbhInches)
                + c.DbhSquared * dbhInches * dbhInches
                + c.BalOverLnDbh * bal / Math.Log(dbhInches + 1.0)
                + c.Bal * bal
                + c.LnBA * Math.Log(Math.Max(ba, 1.0))
                + c.BA * ba
                + c.RD * rd
                + c.RelDbh * relDbh
                + c.LnSI * Math.Log(Math.Max(siteIndex, 1.0))
                + c.Elev * elevHundredsFt
                + c.ElevSquared * elevHundredsFt * elevHundredsFt
                + c.Slope * slope
                + c.SlopeSquared * slope * slope
                + c.SlopeSinAsp * slope * Math.Sin(aspectRadians)
                + c.SlopeCosAsp * slope * Math.Cos(aspectRadians);
            return Math.Max(lnDDS, MinLnDDS);
        }
    }
}
