using System;
using System.Collections.Generic;
using System.Text;
using System.Diagnostics;
using Landis.Core;
using Landis.Utilities;
using Landis.Library.DensityCohorts;
using Landis.Library.AgeOnlyCohorts;
using Landis.SpatialModeling;
using System.Linq;
using Landis.Library.BiomassCohorts;
using Landis.Library.SnagCohorts;


namespace Landis.Library.DensityCohorts
{
    public class SiteDynamics
    {
        private static uint UINT_MAX = uint.MaxValue;
        private List<float> AreaList = new List<float>();
        private List<int> SpecIndexArray = new List<int>();
        private List<int> AgeIndexArray = new List<int>();

        private static Library.SnagCohorts.Dataset snagSpeciesDataset;
        public static void siteSuccession(Landis.Library.DensityCohorts.SiteCohorts siteCohorts)
        {
            //List<ISpeciesDensity> speciesDensity = SpeciesParameters.SpeciesDensity.AllSpecies;
            //ISnagSpecies snag_species = snagSpeciesDataset[1];

            int RDflag;

            float siteRD = SiteVars.SiteRD[siteCohorts.Site];
            double GSO1 = EcoregionData.GSO1[siteCohorts.Ecoregion];
            double GSO2 = EcoregionData.GSO2[siteCohorts.Ecoregion];
            double GSO3 = EcoregionData.GSO3[siteCohorts.Ecoregion];
            double GSO4 = EcoregionData.GSO4[siteCohorts.Ecoregion];
            SiteVars.TotalSiteFineFuels(siteCohorts);
            if (siteRD < GSO1)
            {
                RDflag = 0;
            }
            else if (siteRD >= GSO1 && siteRD < GSO2)
            {
                RDflag = 1;
            }
            else if (siteRD >= GSO2 && siteRD <= GSO3)
            {
                RDflag = 2;
            }
            else if (siteRD > GSO3 && siteRD <= GSO4)
            {
                RDflag = 3;
            }
            else
            {
                Debug.Assert(siteRD > GSO4);
                RDflag = 4;
            }

            //  Deaths this site step, written to Density_Mortality_Log.csv in one batch below
            List<SummaryLogMortality> mortalityRows = SiteVars.summaryLogMortality != null ? new List<SummaryLogMortality>() : null;

            if (0 == RDflag || 1 == RDflag || 2 == RDflag)
            {
                NaturalMortality(siteCohorts, 1, mortalityRows);//kill the youngest of trees
            }
            else if (3 == RDflag)
            {
                NaturalMortality(siteCohorts, 0, mortalityRows);//kill all ages of trees
            }
            else
            {
                NaturalMortality(siteCohorts, 0, mortalityRows);//kill all ages of trees

                //  Recompute RD so self-thinning only removes the excess left after NaturalMortality
                SiteVars.TotalSiteRD(siteCohorts);
                if (SiteVars.SiteRD[siteCohorts.Site] > GSO4)
                {
                    SelfthinningTest(siteCohorts, mortalityRows);
                    SiteVars.TotalSiteRD(siteCohorts);
                }
            }

            WriteMortalityRows(mortalityRows);
        }

        //  Sites grow in parallel, so the shared log table is written under a lock, once per site step.
        private static readonly object mortalityLogLock = new object();

        private static void AddMortalityRow(List<SummaryLogMortality> rows, SiteCohorts siteCohorts, Landis.Library.DensityCohorts.ICohort cohort, int deadTrees, string cause)
        {
            if (rows == null || deadTrees <= 0)
                return;
            rows.Add(new SummaryLogMortality
            {
                Time = EcoregionData.ModelCore.CurrentTime,
                SiteIndex = siteCohorts.Site.DataIndex,
                EcoName = siteCohorts.Ecoregion.Name,
                Species = cohort.Species.Name,
                Age = cohort.Age,
                TreeNumber = deadTrees,
                Diameter = Math.Round(cohort.Diameter, 1),
                MortalityCause = cause
            });
        }

        private static void WriteMortalityRows(List<SummaryLogMortality> rows)
        {
            if (rows == null || rows.Count == 0)
                return;
            lock (mortalityLogLock)
            {
                SiteVars.summaryLogMortality.Clear();
                foreach (SummaryLogMortality row in rows)
                    SiteVars.summaryLogMortality.AddObject(row);
                SiteVars.summaryLogMortality.WriteToFile();
            }
        }

        public static void NaturalMortality(Landis.Library.DensityCohorts.SiteCohorts siteCohorts, int StartAge,
                                            List<SummaryLogMortality> mortalityRows = null)
        {
            //  StartAge 0 kills trees in all cohorts; otherwise only cohorts no older than
            //  StartAge succession timesteps (the youngest trees).
            double DQ_const = 3.1415926 / (4 * 0.0002471 * Math.Pow(EcoregionData.ModelCore.CellLength, 2) * Math.Pow(30.48, 2));
            int timestep = Landis.Library.DensityCohorts.Cohorts.SuccessionTimeStep;
            List<Cohort> allCohorts = siteCohorts.AllCohorts;

            //  Site basal area (ft2/acre)
            double tmpDQ = 0;
            foreach (Cohort cohort in allCohorts)
            {
                if (SpeciesParameters.SpeciesDensity.AllSpecies[cohort.Species.Index].SpType >= 0)
                    tmpDQ += Math.Pow(cohort.Diameter, 2) * DQ_const * cohort.Treenumber;
            }

            foreach (Cohort cohort in allCohorts)
            {
                if (SpeciesParameters.SpeciesDensity.AllSpecies[cohort.Species.Index].SpType < 0)
                {
                    cohort.ChangeTreenumber((int)Math.Pow(EcoregionData.ModelCore.CellLength, 2));
                    continue;
                }
                if (StartAge != 0 && cohort.Age > timestep * StartAge)
                    continue;

                //  timestep / 10.0: the integer division timestep / 10 was 0 for timesteps under 10
                double TmpMortality = timestep / 10.0 / (1.0 + Math.Exp(3.25309 - 0.00072647 * tmpDQ + 0.01668809 * cohort.Diameter / 2.54));
                TmpMortality = Math.Min(1.0, TmpMortality);

                double DeadTree = cohort.Treenumber * TmpMortality;
                Debug.Assert(DeadTree <= UINT_MAX && DeadTree >= 0);

                //  Whole trees; the fraction dies with probability equal to the fraction
                //  (it used to be 0.1 whatever the fraction).
                int DeadTreeInt = (int)DeadTree;
                if (EcoregionData.ModelCore.GenerateUniform() < DeadTree - DeadTreeInt)
                    DeadTreeInt++;

                if (DeadTreeInt >= cohort.Treenumber)
                    DeadTreeInt = cohort.Treenumber;
                AddMortalityRow(mortalityRows, siteCohorts, cohort, DeadTreeInt, "Natural");

                if (DeadTreeInt >= cohort.Treenumber)
                {
                    DeadBiomass.TreesDied(siteCohorts.Site, cohort, DeadTreeInt);
                    siteCohorts.RemoveCohort(cohort, null);
                }
                else if (DeadTreeInt > 0)
                {
                    cohort.ChangeTreenumber(-DeadTreeInt);
                    DeadBiomass.TreesDied(siteCohorts.Site, cohort, DeadTreeInt);
                }

                tmpDQ -= Math.Pow(cohort.Diameter, 2) * DQ_const * DeadTreeInt;
            }
        }
        //====NaturalMortality()====================================================================================================

        public static void Selfthinning(Landis.Library.DensityCohorts.SiteCohorts siteCohorts)
        {
            double targetRD = SiteVars.SiteRD[siteCohorts.Site] - EcoregionData.GSO4[siteCohorts.Ecoregion];
            double qmd = siteCohorts.siteQMD;
            float[] shadeArray = new float[] { 0.0f, 0.1f, 0.3f, 0.5f, 0.7f, 0.9f }; 
            //SortedList<double, Landis.Library.DensityCohorts.ICohort> cohortMortality = new SortedList<double, Library.DensityCohorts.ICohort>();
            SortedDictionary<int, double> cohortMortality = new SortedDictionary<int, double>();

            for (int i = 0; i < siteCohorts.AllCohorts.Count; i++)
            {
                double reldia = siteCohorts.AllCohorts[i].Diameter / qmd;
                double mort = (0.84525 - (0.01074 * reldia) + (0.0000002 * Math.Pow(reldia, 3))) * (1 - shadeArray[siteCohorts.AllCohorts[i].Species.ShadeTolerance]);
                cohortMortality.Add(i, mort);
            }


            var sortedDict = from entry in cohortMortality orderby entry.Value descending select entry;
            var sortedMortality = sortedDict.ToDictionary(pair => pair.Key, pair => pair.Value);

            double countRD = targetRD;
            
            foreach (KeyValuePair<int, double> item in sortedMortality)
            {
                int deadTrees = (int)Math.Round(item.Value * siteCohorts.AllCohorts[item.Key].Treenumber);
                float deadRD = computeMortalityRD(siteCohorts.AllCohorts[item.Key], deadTrees);
                
                if (deadTrees > 0)
                {
                    SiteVars.summaryLogMortality.Clear();
                    SummaryLogMortality slm = new SummaryLogMortality();

                    slm.Time = EcoregionData.ModelCore.CurrentTime;
                    slm.SiteIndex = siteCohorts.Site.DataIndex;
                    slm.EcoName = siteCohorts.Ecoregion.Name;
                    slm.Species = siteCohorts.AllCohorts[item.Key].Species.Name;
                    slm.Age = siteCohorts.AllCohorts[item.Key].Age;
                    slm.TreeNumber = deadTrees;
                    slm.Diameter = Math.Round(siteCohorts.AllCohorts[item.Key].Diameter, 1);
                    slm.MortalityCause = "Competition";

                    SiteVars.summaryLogMortality.AddObject(slm);
                    SiteVars.summaryLogMortality.WriteToFile();
                }

                siteCohorts.AllCohorts[item.Key].ChangeTreenumber(-deadTrees);
                countRD -= deadRD;
                if (countRD < 0) break;
            }
            
        }

        // Self thinning test

        public static void SelfthinningTest(Landis.Library.DensityCohorts.SiteCohorts siteCohorts,
                                            List<SummaryLogMortality> mortalityRows = null)
        {
            double targetRD = SiteVars.SiteRD[siteCohorts.Site] - EcoregionData.GSO4[siteCohorts.Ecoregion];
            float[] shadeArray = new float[] { 0.0f, 0.1f, 0.3f, 0.5f, 0.7f, 0.9f };

            //  The cohort list is taken once: AllCohorts builds a new list on every access.
            List<Cohort> allCohorts = siteCohorts.AllCohorts;
            int n = allCohorts.Count;
            if (n == 0 || targetRD <= 0)
                return;

            //  Mortality efficiency from FVS's PEFF curve, which takes the cohort's percentile
            //  (0-100) in the site's basal area distribution: the share of basal area in trees no
            //  larger than it. It used to be given D / QMD (about 0 to 3), which made it nearly
            //  constant, so only shade tolerance mattered.
            double[] ba = new double[n];
            double totalBA = 0;
            for (int i = 0; i < n; i++)
            {
                double d = allCohorts[i].Diameter;
                ba[i] = d * d * allCohorts[i].Treenumber;
                totalBA += ba[i];
            }
            int[] bySize = new int[n];
            for (int i = 0; i < n; i++) bySize[i] = i;
            Array.Sort(bySize, (x, y) => allCohorts[x].Diameter.CompareTo(allCohorts[y].Diameter));
            double[] percentile = new double[n];
            double running = 0;
            for (int k = 0; k < n; )
            {
                //  Cohorts with the same diameter share a percentile
                int end = k;
                double tie = 0;
                while (end < n && allCohorts[bySize[end]].Diameter == allCohorts[bySize[k]].Diameter)
                    tie += ba[bySize[end++]];
                running += tie;
                for (int j = k; j < end; j++)
                    percentile[bySize[j]] = totalBA > 0 ? 100.0 * running / totalBA : 50.0;
                k = end;
            }

            //  Mortality efficiency per cohort: PEFF of its BA percentile times the shade factor.
            double[] mort = new double[n];
            double[] rdPerTree = new double[n];
            double[] trees = new double[n];
            double totalRD = 0;
            for (int i = 0; i < n; i++)
            {
                double pct = percentile[i];
                double m = (0.84525 - (0.01074 * pct) + (0.0000002 * Math.Pow(pct, 3))) * (1 - shadeArray[allCohorts[i].Species.ShadeTolerance]);
                mort[i] = Math.Min(1.0, m <= 0.0 ? 0.01 : m);
                trees[i] = allCohorts[i].Treenumber;
                rdPerTree[i] = trees[i] > 0 ? SiteVars.CohortRD(allCohorts[i], 1) : 0.0;
                totalRD += trees[i] * rdPerTree[i];
            }

            //  One proportional pass (like FvsMortality.AllocateDensityMortality): each cohort
            //  loses the fraction f_i = 1 - (1 - mort_i)^p of its trees, with p found by bisection
            //  so the RD removed equals the excess over GSO4. It used to remove one tree per
            //  random draw, which took very long with many small trees.
            double[] fraction = new double[n];
            if (targetRD >= totalRD)
            {
                for (int i = 0; i < n; i++)
                    fraction[i] = 1.0;
            }
            else
            {
                Func<double, double> removedRD = p =>
                {
                    double sum = 0;
                    for (int i = 0; i < n; i++)
                        sum += (1.0 - Math.Pow(1.0 - mort[i], p)) * trees[i] * rdPerTree[i];
                    return sum;
                };
                double lo = 0, hi = 1;
                while (removedRD(hi) < targetRD && hi < 1e6)
                    hi *= 2;
                for (int k = 0; k < 60; k++)
                {
                    double mid = 0.5 * (lo + hi);
                    if (removedRD(mid) < targetRD) lo = mid; else hi = mid;
                }
                for (int i = 0; i < n; i++)
                    fraction[i] = 1.0 - Math.Pow(1.0 - mort[i], hi);
            }

            //  Whole trees: the fractional tree dies with probability equal to the fraction.
            //  Dead trees become snags and dead biomass; emptied cohorts are removed.
            for (int i = 0; i < n; i++)
            {
                Cohort cohort = allCohorts[i];
                if (cohort.Treenumber <= 0)
                    continue;
                double expected = fraction[i] * cohort.Treenumber;
                int dead = (int)Math.Floor(expected);
                if (EcoregionData.ModelCore.GenerateUniform() < expected - dead)
                    dead++;
                dead = Math.Min(dead, cohort.Treenumber);
                if (dead <= 0)
                    continue;

                AddMortalityRow(mortalityRows, siteCohorts, cohort, dead, "Competition");
                DeadBiomass.TreesDied(siteCohorts.Site, cohort, dead);
                if (dead >= cohort.Treenumber)
                    siteCohorts.RemoveCohort(cohort, null);
                else
                    cohort.ChangeTreenumber(-dead);
            }
        }

        //==========================================================================================================

        public static float computeMortalityRD(Landis.Library.DensityCohorts.ICohort cohort, int deadTrees)
        {
            return (float)SiteVars.CohortRD(cohort, deadTrees);
        }

        public static int computeShade(SiteCohorts siteCohorts)
        {
            int RDflag;

            float siteRD = SiteVars.SiteRD[siteCohorts.Site];
            double GSO1 = EcoregionData.GSO1[siteCohorts.Ecoregion];
            double GSO2 = EcoregionData.GSO2[siteCohorts.Ecoregion];
            double GSO3 = EcoregionData.GSO3[siteCohorts.Ecoregion];
            double GSO4 = EcoregionData.GSO4[siteCohorts.Ecoregion];
            //SiteVars.TotalSiteFineFuels(siteCohorts);
            if (siteRD < GSO1)
            {
                RDflag = 1;
            }
            else if (siteRD >= GSO1 && siteRD < GSO2)
            {
                RDflag = 2;
            }
            else if (siteRD >= GSO2 && siteRD <= GSO3)
            {
                RDflag = 3;
            }
            else if (siteRD > GSO3 && siteRD <= GSO4)
            {
                RDflag = 4;
            }
            else
            {
                Debug.Assert(siteRD > GSO4);
                RDflag = 5;
            }

            return RDflag;
        }

        public static int SnagDiameter(float diameter)
        {
            // Diameter classes are defined by the snag cohort library.
            return Landis.Library.SnagCohorts.SnagCohort.DiameterClass(diameter);
        }
    }
}
