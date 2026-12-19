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

            if (0 == RDflag || 1 == RDflag || 2 == RDflag)
            {
                //GetSeedNumberOnSite(Row, Col);

                //SeedGermination(siteptr, l, RDflag);

                NaturalMortality(siteCohorts, 1);//kill the youngest of trees


            }
            else if (3 == RDflag)
            {
                NaturalMortality(siteCohorts, 0);//kill all ages of trees
            }
            else
            {
                NaturalMortality(siteCohorts, 0);//kill all ages of trees

                //  Recompute RD so self-thinning only removes the excess left after NaturalMortality
                SiteVars.TotalSiteRD(siteCohorts);
                if (SiteVars.SiteRD[siteCohorts.Site] > GSO4)
                {
                    SelfthinningTest(siteCohorts);
                    SiteVars.TotalSiteRD(siteCohorts);
                }
            }
        }

        public static void NaturalMortality(Landis.Library.DensityCohorts.SiteCohorts siteCohorts, int StartAge)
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
                {
                    DeadTreeInt = cohort.Treenumber;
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

        public static void SelfthinningTest(Landis.Library.DensityCohorts.SiteCohorts siteCohorts)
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

            //  Cohort indices, highest mortality first
            List<int> order = new List<int>(n);
            double[] mort = new double[n];
            for (int i = 0; i < n; i++)
            {
                double pct = percentile[i];
                double m = (0.84525 - (0.01074 * pct) + (0.0000002 * Math.Pow(pct, 3))) * (1 - shadeArray[allCohorts[i].Species.ShadeTolerance]);
                mort[i] = m <= 0.0 ? 0.01 : m;
                order.Add(i);
            }
            order.Sort((x, y) => mort[y].CompareTo(mort[x]));

            //  Dead trees per cohort; they become snags and dead biomass once thinning is done.
            int[] deadTrees = new int[n];
            double countRD = targetRD;

            while (countRD > 0 && order.Count > 0)
            {
                //  Cohorts with no trees left drop out (removed from the list after the pass,
                //  not while looping over it).
                List<int> emptied = null;
                foreach (int i in order)
                {
                    Cohort cohort = allCohorts[i];
                    if (cohort.Treenumber <= 0)
                    {
                        (emptied ?? (emptied = new List<int>())).Add(i);
                        continue;
                    }

                    if (EcoregionData.ModelCore.GenerateUniform() < mort[i])
                    {
                        countRD -= computeMortalityRD(cohort, 1);
                        cohort.ChangeTreenumber(-1);
                        deadTrees[i]++;
                        if (countRD <= 0)
                            break;
                    }
                }
                if (emptied != null)
                    foreach (int i in emptied)
                        order.Remove(i);
            }

            for (int i = 0; i < n; i++)
            {
                if (deadTrees[i] > 0)
                    DeadBiomass.TreesDied(siteCohorts.Site, allCohorts[i], deadTrees[i]);
            }
            for (int i = 0; i < n; i++)
            {
                if (allCohorts[i].Treenumber <= 0)
                    siteCohorts.RemoveCohort(allCohorts[i], null);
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
