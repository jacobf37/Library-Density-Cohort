//  FVS-style tree mortality for density cohorts.
//
//  A port of the Western Sierra (WS) variant's MORTS and VARMRT routines (Stage's
//  density-related mortality with Keyser's lower and upper SDI limits), using Density
//  Succession's own terms: the lower limit is the ecoregion's GSO3 and the upper limit its
//  GSO4, both as fractions of the site's maximum SDI, which comes from the species' MaxSDI
//  values the same way site RD does.
//
//  Each succession step, after diameter growth:
//   - Below the GSO3 line (at the end-of-step QMD), each cohort loses trees at its species'
//     background rate, 1 / (1 + exp(B0 + B1 * DBH_in)) per year.
//   - Above it, trees per acre move along a line in ln(TPA)-ln(QMD) from the GSO3 line
//     toward the GSO4 line (never above it), as FVS does. The trees to kill are spread over
//     cohorts by FVS's mortality efficiency: highest for trees low in the stand's basal area
//     distribution, times the species' VarAdj. Background mortality is not added on top.
//     With the optional BackgroundInDenseStands setting, each cohort instead loses the larger of
//     its density share and its background mortality.
//   - The optional drought setting (DroughtMortality) multiplies the background hazard each year.
//
//  The optional DensityMortalityUpperLimit setting moves the upper line to that multiple of GSO4 (1 = GSO4), for
//  mortality only. Every other use of GSO4 is unchanged.
//
//  Optional seedling mortality (a fifth column in the input file): trees below 1 inch DBH at the
//  start of the step die at their species' annual seedling rate for the years they stay below
//  1 inch, and trees still below 1 inch are left out of the stand's trees per acre and QMD, so
//  they neither cause nor share its density mortality. Without the column nothing changes.
//
//  Optional small-tree mortality (SmallTreeCoefficients in the input file): trees of 1 inch DBH and
//  larger get an extra annual hazard, Rate * RD^DensityExponent * exp(-(DBH_in - 1) / Scale), on top
//  of the background rate. RD and DBH are those at the start of the step, before growth. It is highest
//  at 1 inch in dense stands and fades with size, which the background equation cannot show.
//
//  FVS keeps the line's slope and intercept across cycles; here they are recomputed each
//  step from the site's current trees and QMD.

using Landis.Core;
using Landis.SpatialModeling;
using System;
using System.Collections.Generic;

namespace Landis.Library.DensityCohorts
{
    /// <summary>
    /// Mortality coefficients for one species (FVS units: DBH in inches).
    /// </summary>
    public class FvsMortalityCoefficients
    {
        public double B0;       // background annual rate = 1 / (1 + exp(B0 + B1 * DBH_in))
        public double B1;
        public double VarAdj;   // FVS VARADJ: weight in density-related mortality
        public double SeedlingRate = double.NaN;   // annual rate below 1 inch DBH; NaN = not given
        public double SmallTreeRate;               // annual hazard at 1 inch DBH and RD 1, on top of the background rate
    }

    //-------------------------------------------------------------------------

    public static class FvsMortality
    {
        private const double CmPerInch = 2.54;
        private const double SquareMetersPerAcre = 4046.8564224;
        private const double MinQmdInches = 0.3;     // as FVS
        private const double MaxTpa = 35000.0;       // as FVS

        private static FvsMortalityCoefficients[] coefficients;   // by species index
        private static Random random = new Random();

        /// <summary>True when the FVS-style mortality replaces Density Succession's own.</summary>
        public static bool Enabled { get; private set; }

        /// <summary>True when the input file gives seedling mortality rates.</summary>
        public static bool SeedlingMortality { get; private set; }

        /// <summary>
        /// True when cohorts above the GSO3 line lose at least their background mortality.
        /// </summary>
        public static bool BackgroundInDenseStands { get; set; }

        /// <summary>Upper line of density mortality as a multiple of the ecoregion's GSO4; 1 unless set.</summary>
        public static double DensityUpperLimit { get; set; } = 1.0;

        /// <summary>True when small trees have extra mortality (SmallTreeCoefficients).</summary>
        public static bool SmallTreeMortality { get; private set; }

        private const double MaxSmallTreeRD = 1.5;    // the hazard rises no further above this RD
        private static double smallTreeScale = 1.0;   // inches
        private static double smallTreeExponent;      // of site RD

        /// <summary>Turns on the extra hazard of small trees; call after Initialize.</summary>
        public static void SetSmallTreeMortality(double scaleInches, double densityExponent)
        {
            smallTreeScale = scaleInches;
            smallTreeExponent = densityExponent;
            SmallTreeMortality = true;
        }

        /// <summary>Extra annual hazard of a tree from its DBH (inches) and the site RD, both at the start of the step.</summary>
        private static double SmallTreeHazard(FvsMortalityCoefficients c, double dbhInches, double siteRD)
        {
            return c.SmallTreeRate * Math.Pow(Math.Min(siteRD, MaxSmallTreeRD), smallTreeExponent)
                 * Math.Exp(-(Math.Max(dbhInches, 1.0) - 1.0) / smallTreeScale);
        }

        /// <summary>Trees below this DBH (cm) are seedlings: 1 inch, as in FIA.</summary>
        public const double SeedlingMaxDbhCm = 2.54;

        public static void Initialize(FvsMortalityCoefficients[] speciesCoefficients, int seed)
        {
            coefficients = speciesCoefficients;
            random = new Random(seed);
            Enabled = true;
            SeedlingMortality = false;
            SmallTreeMortality = false;
            foreach (FvsMortalityCoefficients c in speciesCoefficients)
                if (c != null && !double.IsNaN(c.SeedlingRate))
                    SeedlingMortality = true;

            foreach (ISpecies species in EcoregionData.ModelCore.Species)
            {
                if (species.Index >= speciesCoefficients.Length || speciesCoefficients[species.Index] == null)
                    EcoregionData.ModelCore.UI.WriteLine("   WARNING: FVS mortality: no coefficients for {0}; it gets no background mortality.", species.Name);
            }
        }

        //---------------------------------------------------------------------

        /// <summary>
        /// Quadratic mean diameter (cm) of the site's counted cohorts.
        /// </summary>
        public static double SiteQmdCm(SiteCohorts siteCohorts)
        {
            double n = 0, sd2 = 0;
            foreach (Cohort cohort in siteCohorts.AllCohorts)
            {
                if (!Counts(cohort) || (SeedlingMortality && cohort.Diameter < SeedlingMaxDbhCm))
                    continue;
                n += cohort.Treenumber;
                sd2 += cohort.Treenumber * (double)cohort.Diameter * cohort.Diameter;
            }
            return n > 0 ? Math.Sqrt(sd2 / n) : 0.0;
        }

        private static bool Counts(Cohort cohort)
        {
            return SpeciesParameters.SpeciesDensity.AllSpecies[cohort.Species.Index].SpType != 3
                && cohort.Treenumber > 0 && cohort.Diameter > 0;
        }

        //---------------------------------------------------------------------

        /// <summary>
        /// Diameters (cm) of the site's cohorts before the step's growth, for seedling and
        /// small-tree mortality. Null when both are off.
        /// </summary>
        public static Dictionary<Cohort, float> StartDiameters(SiteCohorts siteCohorts)
        {
            if (!Enabled || !(SeedlingMortality || SmallTreeMortality))
                return null;
            Dictionary<Cohort, float> start = new Dictionary<Cohort, float>();
            foreach (Cohort cohort in siteCohorts.AllCohorts)
                start[cohort] = cohort.Diameter;
            return start;
        }

        /// <summary>Site RD of trees of 1 inch DBH and larger, from their diameters at the start of the step.</summary>
        private static double StartRD(SiteCohorts siteCohorts, Dictionary<Cohort, float> startDiameters)
        {
            double hectares = EcoregionData.ModelCore.CellLength * EcoregionData.ModelCore.CellLength / 10000.0;
            double rd = 0;
            foreach (Cohort cohort in siteCohorts.AllCohorts)
            {
                float d0;
                if (!Counts(cohort) || !startDiameters.TryGetValue(cohort, out d0) || !DiameterClasses.AtLeast(d0, SeedlingMaxDbhCm))
                    continue;
                rd += cohort.Treenumber / hectares * Math.Pow(d0 / (10.0 * CmPerInch), 1.605)
                    / SpeciesParameters.SpeciesDensity.AllSpecies[cohort.Species.Index].MaxSDI;
            }
            return rd;
        }

        /// <summary>Kills seedlings for the years of the step they spent below 1 inch DBH.</summary>
        private static void ApplySeedlingMortality(SiteCohorts siteCohorts, Dictionary<Cohort, float> startDiameters, int years)
        {
            foreach (Cohort cohort in siteCohorts.AllCohorts)
            {
                float d0;
                if (!Counts(cohort) || !startDiameters.TryGetValue(cohort, out d0) || d0 >= SeedlingMaxDbhCm)
                    continue;
                FvsMortalityCoefficients c = coefficients[cohort.Species.Index];
                if (c == null || double.IsNaN(c.SeedlingRate))
                    continue;
                double below = years;
                if (cohort.Diameter >= SeedlingMaxDbhCm)
                    below = years * (SeedlingMaxDbhCm - d0) / (cohort.Diameter - d0);
                Kill(siteCohorts, cohort, cohort.Treenumber * (1.0 - Math.Pow(1.0 - c.SeedlingRate, below)), "SeedlingMortality");
            }
        }

        /// <summary>Kills whole trees; a fraction is killed with probability equal to the fraction.</summary>
        private static void Kill(SiteCohorts siteCohorts, Cohort cohort, double dead, string cause)
        {
            int deadInt = (int)Math.Floor(dead);
            if (random.NextDouble() < dead - deadInt)
                deadInt++;
            if (deadInt <= 0)
                return;
            if (deadInt >= cohort.Treenumber)
            {
                MortalityLog.Record(siteCohorts, cohort, cohort.Treenumber, cause);
                DeadBiomass.TreesDied(siteCohorts.Site, cohort, cohort.Treenumber);
                siteCohorts.RemoveCohort(cohort, null);
            }
            else
            {
                MortalityLog.Record(siteCohorts, cohort, deadInt, cause);
                DeadBiomass.TreesDied(siteCohorts.Site, cohort, deadInt);
                cohort.ChangeTreenumber(-deadInt);
            }
        }

        //---------------------------------------------------------------------

        /// <summary>
        /// Kills trees on a site for one succession step.
        /// </summary>
        /// <param name="qmd0Cm">The site's QMD (cm) at the start of the step, before growth.</param>
        /// <param name="years">Length of the step.</param>
        /// <param name="startDiameters">From StartDiameters, before growth; null without seedling and small-tree mortality.</param>
        public static void Apply(SiteCohorts siteCohorts, double qmd0Cm, int years, Dictionary<Cohort, float> startDiameters = null)
        {
            if (!Enabled || years <= 0)
                return;
            Cohort.SetSiteAccessFunctions(siteCohorts);
            double startRD = SmallTreeMortality ? StartRD(siteCohorts, startDiameters) : 0.0;
            if (SeedlingMortality && startDiameters != null)
                ApplySeedlingMortality(siteCohorts, startDiameters, years);
            List<Cohort> cohorts = new List<Cohort>();
            foreach (Cohort cohort in siteCohorts.AllCohorts)
                if (Counts(cohort) && !(SeedlingMortality && cohort.Diameter < SeedlingMaxDbhCm))
                    cohorts.Add(cohort);
            if (cohorts.Count == 0)
                return;

            double cellAcres = EcoregionData.ModelCore.CellLength * EcoregionData.ModelCore.CellLength / SquareMetersPerAcre;
            int n = cohorts.Count;
            double[] tpa = new double[n];
            double[] dIn = new double[n];
            double t = 0, sd2 = 0, sdi = 0, rdSum = 0;
            for (int i = 0; i < n; i++)
            {
                tpa[i] = cohorts[i].Treenumber / cellAcres;
                dIn[i] = cohorts[i].Diameter / CmPerInch;
                t += tpa[i];
                sd2 += tpa[i] * dIn[i] * dIn[i];
                double sdiI = tpa[i] * Math.Pow(dIn[i] / 10.0, 1.605);
                sdi += sdiI;
                //  MaxSDI is per hectare at a 25.4 cm (10 in) reference diameter
                rdSum += sdiI * 2.471054 / SpeciesParameters.SpeciesDensity.AllSpecies[cohorts[i].Species.Index].MaxSDI;
            }
            if (t < 1.0 || rdSum <= 0)
                return;

            //  Site maximum SDI (trees/acre at 10 in), weighted by the species present as in site RD
            double sdiMax = sdi / rdSum;
            double constant = sdiMax / Math.Pow(10.0, -1.605);
            double lower = EcoregionData.GSO3[siteCohorts.Ecoregion];
            double upper = EcoregionData.GSO4[siteCohorts.Ecoregion] * DensityUpperLimit;

            double d10 = Math.Sqrt(sd2 / t);
            double d0 = qmd0Cm > 0 ? qmd0Cm / CmPerInch : d10;
            if (d0 > d10) d0 = d10;
            if (d0 < MinQmdInches)
            {
                d10 = MinQmdInches + d10 - d0;
                d0 = MinQmdInches;
            }
            if (t > MaxTpa) t = MaxTpa;

            double tmd0 = Math.Min(constant * Math.Pow(d0, -1.605), MaxTpa);
            double tmd10 = Math.Min(constant * Math.Pow(d10, -1.605), MaxTpa);
            double tUpper0 = tmd0 * upper, tLower0 = tmd0 * lower;
            double tUpper10 = tmd10 * upper, tLower10 = tmd10 * lower;

            double tn10;
            if (t > tUpper0)
                tn10 = tUpper10;
            else if (t > tLower0)
                tn10 = Math.Abs(tUpper0 - t) <= 5.0 ? tUpper10 : Math.Min(LineTarget(t, d0, d10, constant, lower, upper, true), tUpper10);
            else if (t <= tLower10)
                tn10 = t;
            else
                tn10 = Math.Min(LineTarget(t, d0, d10, constant, lower, upper, false), tUpper10);
            if (tn10 > t) tn10 = t;
            if (tn10 < 0.1) tn10 = 0;

            double[] deadTpa = new double[n];
            bool densityPath = t > tLower10 && tn10 < t;
            if (densityPath)
            {
                AllocateDensityMortality(cohorts, tpa, dIn, t - tn10, deadTpa);
            }
            if (!densityPath || BackgroundInDenseStands)
            {
                for (int i = 0; i < n; i++)
                {
                    FvsMortalityCoefficients c = coefficients[cohorts[i].Species.Index];
                    if (c == null)
                        continue;
                    double rate = 1.0 / (1.0 + Math.Exp(c.B0 + c.B1 * dIn[i]));
                    double survival = Math.Pow(1.0 - Math.Min(rate, 1.0),
                                               years * DroughtMortality.MeanMultiplier(cohorts[i].Species, siteCohorts.Ecoregion));
                    if (SmallTreeMortality)
                    {
                        float start;
                        double startIn = startDiameters.TryGetValue(cohorts[i], out start) ? start / CmPerInch : dIn[i];
                        survival *= Math.Exp(-years * SmallTreeHazard(c, startIn, startRD));
                    }
                    double background = tpa[i] * (1.0 - survival);
                    deadTpa[i] = Math.Max(deadTpa[i], background);
                }
            }

            for (int i = 0; i < n; i++)
                Kill(siteCohorts, cohorts[i], deadTpa[i] * cellAcres, "FvsMortality");
        }

        //---------------------------------------------------------------------

        /// <summary>
        /// FVS MORTS: the end-of-step trees per acre on the line through the stand's current point
        /// (or, when the stand is still below the lower line at its start QMD, through the point
        /// where its trees per acre meet the lower line), toward the upper line.
        /// </summary>
        private static double LineTarget(double t, double d0, double d10, double constant,
                                         double lower, double upper, bool throughCurrentPoint)
        {
            double treeIt = t + 0.1 * t;
            double slope = -1.605, cept = Math.Log(t) + 1.605 * Math.Log(d0);
            for (int knt = 1; knt <= 100; knt++)
            {
                double tem = throughCurrentPoint ? treeIt : t;
                double d55m = (Math.Log(tem) - Math.Log(lower * constant)) / -1.605;
                double t55m = Math.Log(tem);
                double d85m = d55m * 1.25;
                while (true)
                {
                    if (d85m > 5.0) d85m = 5.0;
                    if (d85m < 0.125) d85m = 0.125;
                    double t85mTry = Math.Log(constant * Math.Pow(Math.Exp(d85m), -1.605) * upper);
                    slope = (t85mTry - t55m) / (d85m - d55m);
                    if (slope > -0.5 && d85m < 5.0)
                    {
                        d85m += 0.1;
                        continue;
                    }
                    break;
                }
                cept = t55m - slope * d55m;
                if (!throughCurrentPoint)
                    break;
                double diff = t - Math.Exp(cept + slope * Math.Log(d0));
                if (Math.Abs(diff) <= 5.0)
                    break;
                treeIt += 0.5 * diff;
                if (treeIt <= 0)
                    treeIt = 1.0;
            }
            return Math.Exp(cept + slope * Math.Log(d10));
        }

        //---------------------------------------------------------------------

        /// <summary>
        /// FVS VARMRT: spreads the trees to kill over cohorts. Each pass kills a share of each
        /// cohort equal to its efficiency, PEFF(BA percentile) * VarAdj * 0.1; the number of
        /// passes is solved so the total killed matches.
        /// </summary>
        private static void AllocateDensityMortality(List<Cohort> cohorts, double[] tpa, double[] dIn,
                                                     double toKill, double[] deadTpa)
        {
            int n = cohorts.Count;
            double[] ba = new double[n];
            double totalBa = 0;
            for (int i = 0; i < n; i++)
            {
                ba[i] = tpa[i] * dIn[i] * dIn[i];
                totalBa += ba[i];
            }
            //  Percentile in the basal area distribution: share of BA in trees no larger than each
            //  cohort, from one sort by diameter and a running sum.
            double[] belowByCohort = new double[n];
            int[] bySize = new int[n];
            for (int i = 0; i < n; i++) bySize[i] = i;
            Array.Sort(bySize, (x, y) => dIn[x].CompareTo(dIn[y]));
            double running = 0;
            for (int k = 0; k < n; )
            {
                int end = k;
                while (end < n && dIn[bySize[end]] == dIn[bySize[k]])
                    running += ba[bySize[end++]];
                for (int t = k; t < end; t++)
                    belowByCohort[bySize[t]] = running;
                k = end;
            }

            double[] eff = new double[n];
            double totalTpa = 0;
            for (int i = 0; i < n; i++)
            {
                double below = belowByCohort[i];
                double pct = totalBa > 0 ? 100.0 * below / totalBa : 50.0;
                double peff = 0.84525 - 0.01074 * pct + 0.0000002 * Math.Pow(pct, 3.0);
                peff = Math.Min(1.0, Math.Max(0.01, peff));
                FvsMortalityCoefficients c = coefficients[cohorts[i].Species.Index];
                double varAdj = c != null ? c.VarAdj : 1.0;
                eff[i] = Math.Min(1.0, peff * varAdj * 0.1);
                totalTpa += tpa[i];
            }
            if (toKill >= totalTpa)
            {
                for (int i = 0; i < n; i++)
                    deadTpa[i] = tpa[i];
                return;
            }

            Func<double, double> killed = passes =>
            {
                double sum = 0;
                for (int i = 0; i < n; i++)
                    sum += tpa[i] * (1.0 - Math.Pow(1.0 - eff[i], passes));
                return sum;
            };
            double lo = 0, hi = 1;
            while (killed(hi) < toKill && hi < 1e6)
                hi *= 2;
            for (int k = 0; k < 60; k++)
            {
                double mid = 0.5 * (lo + hi);
                if (killed(mid) < toKill) lo = mid; else hi = mid;
            }
            for (int i = 0; i < n; i++)
                deadTpa[i] = tpa[i] * (1.0 - Math.Pow(1.0 - eff[i], hi));
        }
    }
}
