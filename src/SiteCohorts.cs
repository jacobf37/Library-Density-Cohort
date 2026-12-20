//  Copyright ...
//  Authors:  Arjan de Bruijn

using Landis.Utilities;
using Landis.Core;
using Landis.SpatialModeling;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
//using Landis.Library.Climate;
using Landis.Library.Cohorts;
using AgeCohort = Landis.Library.AgeOnlyCohorts;
using Landis.Library.SnagCohorts;

namespace Landis.Library.DensityCohorts
{
    //public class SiteCohorts : ISiteCohorts, Landis.Library.DensityCohorts.ISiteCohorts, Landis.Library.BiomassCohorts.ISiteCohorts, Landis.Library.AgeOnlyCohorts.ISiteCohorts
    public class SiteCohorts 
        : ISiteCohorts, Landis.Library.BiomassCohorts.ISiteCohorts, Landis.Library.AgeOnlyCohorts.ISiteCohorts
    {
        public ActiveSite Site;
        private Dictionary<ISpecies, List<Cohort>> cohorts = null;
        //Landis.Extension.Succession.BiomassPnET.IEstablishmentProbability establishmentProbability = null;
        public List<ISpecies> SpeciesEstablishedByPlant = null;
        public List<ISpecies> SpeciesEstablishedBySerotiny = null;
        public List<ISpecies> SpeciesEstablishedByResprout = null;
        public List<ISpecies> SpeciesEstablishedBySeed = null;

        public List<int> CohortsKilledBySuccession = null;
        public List<int> CohortsKilledByHarvest = null;
        public List<int> CohortsKilledByFire = null;
        public List<int> CohortsKilledByWind = null;
        public List<int> CohortsKilledByOther = null;
        public IEcoregion Ecoregion;

        static float[] AET = new float[12]; // mm/mo
        private static IDictionary<ulong, SiteCohorts> initialSites;

        private static byte Timestep;
        //private static int CohortBinSize;

        //--------------------------Snags--------------------------
        //---------------------------------------------------------------------

        /// <summary>
        /// Occurs when a site is disturbed by an age-only disturbance.
        /// </summary>
        //public static event Landis.Library.BiomassCohorts.DisturbanceEventHandler AgeOnlyDisturbanceEvent;

        //---------------------------------------------------------------------
        public List<ISpecies> SpeciesByPlant
        {
            get
            {
                return SpeciesEstablishedByPlant;
            }
            set
            {
                SpeciesEstablishedByPlant = value;
            }
        }
        //---------------------------------------------------------------------
        public List<ISpecies> SpeciesBySerotiny
        {
            get
            {
                return SpeciesEstablishedBySerotiny;
            }
            set
            {
                SpeciesEstablishedBySerotiny = value;
            }
        }
        //---------------------------------------------------------------------
        public List<ISpecies> SpeciesByResprout
        {
            get
            {
                return SpeciesEstablishedByResprout;
            }
            set
            {
                SpeciesEstablishedByResprout = value;
            }
        }
        //---------------------------------------------------------------------
        public List<ISpecies> SpeciesBySeed
        {
            get
            {
                return SpeciesEstablishedBySeed;
            }
            set
            {
                SpeciesEstablishedBySeed = value;
            }
        }
        //---------------------------------------------------------------------
        public List<int> CohortsBySuccession
        {
            get
            {
                return CohortsKilledBySuccession;
            }
            set
            {
                CohortsKilledBySuccession = value;
            }
        }
        //---------------------------------------------------------------------
        public List<int> CohortsByHarvest
        {
            get
            {
                return CohortsKilledByHarvest;
            }
            set
            {
                CohortsKilledByHarvest = value;
            }
        }
        //---------------------------------------------------------------------
        public List<int> CohortsByFire
        {
            get
            {
                return CohortsKilledByFire;
            }
            set
            {
                CohortsKilledByFire = value;
            }
        }
        //---------------------------------------------------------------------
        public List<int> CohortsByWind
        {
            get
            {
                return CohortsKilledByWind;
            }
            set
            {
                CohortsKilledByWind = value;
            }
        }
        //---------------------------------------------------------------------
        public List<int> CohortsByOther
        {
            get
            {
                return CohortsKilledByOther;
            }
            set
            {
                CohortsKilledByOther = value;
            }
        }
        //---------------------------------------------------------------------
/*        public IEstablishmentProbability EstablishmentProbability 
        {
            get
            {
                return establishmentProbability;
            }
        }*/
        //---------------------------------------------------------------------

        public static void Initialize()
        {
            initialSites = new Dictionary<ulong, SiteCohorts>();
            Timestep = Convert.ToByte(Cohorts.SuccessionTimeStep);
            /*Parameter<string> CohortBinSizeParm = null;
            if (PlugIn.TryGetParameter(Names.CohortBinSize, out CohortBinSizeParm))
            {
                if (!Int32.TryParse(CohortBinSizeParm.Value, out CohortBinSize))
                {
                    throw new System.Exception("CohortBinSize is not an integer value.");
                }
            }
            else
                CohortBinSize = Timestep;*/
        }

        public SiteCohorts(DateTime StartDate, ActiveSite site, Landis.Library.DensityCohorts.InitialCommunities.ICommunity initialCommunity, bool usingClimateLibrary, string SiteOutputName = null)
        {
            //Cohort.SetSiteAccessFunctions(this);
            this.Ecoregion = EcoregionData.ModelCore.Ecoregion[site];
            this.Site = site;
            
            cohorts = new Dictionary<ISpecies, List<Cohort>>();
            SpeciesEstablishedByPlant = new List<ISpecies>();
            SpeciesEstablishedBySerotiny = new List<ISpecies>();
            SpeciesEstablishedByResprout = new List<ISpecies>();
            SpeciesEstablishedBySeed = new List<ISpecies>();
            CohortsKilledBySuccession = new List<int>(new int[EcoregionData.ModelCore.Species.Count()]);
            CohortsKilledByHarvest = new List<int>(new int[EcoregionData.ModelCore.Species.Count()]);
            CohortsKilledByFire = new List<int>(new int[EcoregionData.ModelCore.Species.Count()]);
            CohortsKilledByWind = new List<int>(new int[EcoregionData.ModelCore.Species.Count()]);
            CohortsKilledByOther = new List<int>(new int[EcoregionData.ModelCore.Species.Count()]);

            ulong key = ComputeKey(initialCommunity.MapCode, EcoregionData.ModelCore.Ecoregion[site].MapCode);

            if (initialSites.ContainsKey(key) && SiteOutputName == null)
            {
                foreach (ISpecies spc in initialSites[key].cohorts.Keys)
                {
                    foreach (Cohort cohort in initialSites[key].cohorts[spc])
                    {
                        AddNewCohort(new Cohort(cohort));
                    }
                }
            }
            else
            {
                if (initialSites.ContainsKey(key) == false)
                {
                    initialSites.Add(key, this);
                }


                bool densityProvided = false;
                foreach (Landis.Library.DensityCohorts.ISpeciesCohorts speciesCohorts in initialCommunity.Cohorts)
                {
                    foreach (Landis.Library.DensityCohorts.ICohort cohort in speciesCohorts)
                    {
                        //FIXME
                        if (cohort.Treenumber > 0)  // 0 Biomass indicates treenumber value was not read in
                        {
                            densityProvided = true;
                            break;
                        }
                    }
                }

                if (densityProvided)
                {
                    foreach (Landis.Library.DensityCohorts.ISpeciesCohorts speciesCohorts in initialCommunity.Cohorts)
                    {
                        //foreach (Landis.Library.DensityCohorts.ICohort cohort in speciesCohorts)
                        int cohortIndex = 0;
                        foreach (Landis.Library.DensityCohorts.ICohort cohort in speciesCohorts)
                        {
                            Cohort newCohort = new Cohort(cohort.Species, cohort.Age, cohort.Treenumber, SiteOutputName, (ushort)(StartDate.Year - cohort.Age), Ecoregion);
                            //  A starting DBH supplied by the initial community replaces the table diameter.
                            //  In age-diameter table mode the table sets every diameter, as before.
                            if (DiameterGrowth.Enabled && cohort.Data.Diameter > 0)
                                newCohort.SetDiameter(cohort.Data.Diameter);
                            AddNewCohort(newCohort);
                            //AddNewCohort(new Cohort(SpeciesParameters.SpeciesDensity[cohort.Species], cohort.Age, cohort.Treenumber, SiteOutputName, (ushort)(StartDate.Year - cohort.Age), Ecoregion));
                            //ISpeciesDensity speciespnet = PlugIn.SpeciesDensity[cohort.Species];

                            //SpeciesCohorts spCo = (SpeciesCohorts)speciesCohorts;
                            //CohortData coData = spCo.cohortData[0];

                            //coData.Biomass = cohort.Biomass;
                            cohortIndex++;
                        }
                        //  The initial community's cohorts are shared by every site that uses it, so
                        //  they are not updated here: writing this ecoregion's table diameters into
                        //  them leaked into sites in other ecoregions. The site's own cohorts already
                        //  have their diameter and biomass from the Cohort constructor.
                    }

                }
                else
                {
                    throw new System.Exception("Error in initial community data - cohort tree numbers must be provided");
                }
            }
        }


        class DescendingComparer<T> : IComparer<T> where T : IComparable<T>
        {
            public int Compare(T x, T y)
            {
                return y.CompareTo(x);
            }
        }


        public bool Shade(ActiveSite site, ISpecies species)
        {
            int maxShade = SiteDynamics.computeShade(this);
            if (species.ShadeTolerance >= maxShade) return true;
            else return false;

        }
        public bool Grow(ActiveSite site, bool isSuccessionTimestep)
        {

            SiteSnagCohorts sitesnagcohorts = (SiteSnagCohorts)SiteVars.SnagCohorts[site];
            SiteVars.TotalSiteRD(this);
            double qmd0 = FvsMortality.Enabled ? FvsMortality.SiteQmdCm(this) : 0.0;

            //  Dynamic diameter growth uses start-of-step size and competition, then
            //  site RD is recomputed so establishment and self-thinning see the new sizes.
            if (DiameterGrowth.Enabled)
            {
                DiameterGrowth.GrowSite(this, Cohorts.SuccessionTimeStep);
                SiteVars.TotalSiteRD(this);
            }

            if (FvsMortality.Enabled)
            {
                //  FVS-style background and density-related mortality replaces
                //  NaturalMortality and self-thinning.
                SiteVars.TotalSiteFineFuels(this);
                FvsMortality.Apply(this, qmd0, Cohorts.SuccessionTimeStep);
                SiteVars.TotalSiteRD(this);
            }
            else
                SiteDynamics.siteSuccession(this);
            
            //  Young cohorts are merged as they are added (AddNewCohort). CombineYoungCohorts used
            //  to be called here on the enumerator's copies, which changed nothing.


            foreach (Cohort cohort in this.AllCohorts)
            {
                cohort.IncrementAge();
                if (cohort.Age >= cohort.Species.Longevity || cohort.Treenumber == 0)
                {
                    RemoveCohort(cohort, null);
                }
            }


            //for (int i = 0; i < this.AllCohorts.Count; i++)
            //{
            //    this.AllCohorts[i].IncrementAge();
            //    if (this.AllCohorts[i].Age >= this.AllCohorts[i].Species.Longevity || this.AllCohorts[i].Treenumber == 0)
            //    {
            //        RemoveCohort(this.AllCohorts[i], null);

            //    }
            //}


            //  With the establishment density cap on, establishment (and the shade check) must see
            //  RD after this step's mortality, self-thinning and aging; siteSuccession only
            //  recomputes it when the site was above GSO4.
            if (EstablishmentDensityCap.Enabled)
                SiteVars.TotalSiteRD(this);
            bool success = true;

            return success;
        }

        //---------------------------------------------------------------------
        public Landis.Library.Parameters.Species.AuxParm<bool> SpeciesPresent
        {
            get
            {
                Landis.Library.Parameters.Species.AuxParm<bool> SpeciesPresent = new Library.Parameters.Species.AuxParm<bool>(EcoregionData.ModelCore.Species);

                foreach (ISpecies spc in cohorts.Keys)
                {
                    SpeciesPresent[spc] = true;
                }
                return SpeciesPresent;
            }
        }
        //---------------------------------------------------------------------

        public Landis.Library.Parameters.Species.AuxParm<int> CohortCountPerSpecies 
        { 
            get
            {
                Landis.Library.Parameters.Species.AuxParm<int> CohortCountPerSpecies = new Library.Parameters.Species.AuxParm<int>(EcoregionData.ModelCore.Species);

                foreach (ISpecies spc in cohorts.Keys)
                {
                    CohortCountPerSpecies[spc] = cohorts[spc].Count();
                }
                return CohortCountPerSpecies;
            }
        }
        //---------------------------------------------------------------------

        public Landis.Library.Parameters.Species.AuxParm<List<ushort>> CohortAges 
        { 
            get
            {
                Landis.Library.Parameters.Species.AuxParm<List<ushort>> CohortAges = new Library.Parameters.Species.AuxParm<List<ushort>>(EcoregionData.ModelCore.Species);

                foreach (ISpecies spc in cohorts.Keys)
                {
                    CohortAges[spc] = new List<ushort>(cohorts[spc].Select(o => o.Age));
                }
                return CohortAges;
            }
        }

        public int CohortCount
        {
            get
            {
                return cohorts.Values.Sum(o => o.Count());
            }
        }
        

        public int AverageAge 
        {
            get
            {
                if (cohorts.Count == 0)
                    return 0;
                return (int) cohorts.Values.Average(o => o.Average(x=>x.Age));
            }
        }

        public float AETSum
        {
            get
            {
                return AET.Sum();
            }
        }
        class SubCanopyComparer : IComparer<int[]>
        {
            // Compare second int (cumulative cohort biomass)
            public int Compare(int[] x, int[] y)
            {
                return (x[0] > y[0])? 1:-1;
            }
        }

        public double siteQMD
        {
            get
            {
                //  Quadratic mean diameter (cm): sqrt(sum(N * D^2) / sum(N)). The D^2 sum used to
                //  leave out the tree counts.
                double sumD2 = 0, trees = 0;
                foreach (List<Cohort> speciesCohorts in cohorts.Values)
                {
                    foreach (Cohort cohort in speciesCohorts)
                    {
                        double d = cohort.Diameter;
                        sumD2 += cohort.Treenumber * d * d;
                        trees += cohort.Treenumber;
                    }
                }
                return trees > 0 ? Math.Sqrt(sumD2 / trees) : 0.0;
            }
        }


        /// <summary>
        /// Cache key for an initial community in an ecoregion. The full 32-bit map code is kept:
        /// casting it to ushort made codes above 65535 collide with lower ones.
        /// </summary>
        public static ulong ComputeKey(uint mapCode, ushort ecoregionMapCode)
        {
            return ((ulong)mapCode << 16) | ecoregionMapCode;
        }

        public List<Cohort> AllCohorts
        {
            get
            {
                List<Cohort> all = new List<Cohort>();
                foreach (ISpecies spc in cohorts.Keys)
                {
                    all.AddRange(cohorts[spc]);
                }
                return all;
            }
        }

        public int ReduceOrKillDensityCohorts(IDisturbance disturbance)
        {
            List<int> reduction = new List<int>();

            List<Cohort> ToRemove = new List<Cohort>();

            foreach (List<Cohort> species_cohort in cohorts.Values)
            {
                //Landis.Library.DensityCohorts.SpeciesCohorts species_cohorts = GetSpeciesCohort(cohorts[species_cohort[0].Species]);
                foreach (ICohort cohort in (IEnumerable<ICohort>)species_cohort)
                //for (int c =0;c< species_cohort.Count(); c++)
                {
                    //FIXME - JSF
                    //Landis.Library.BiomassCohorts.ICohort biocohort = (Library.BiomassCohorts.ICohort) cohort;
                    //int _reduction = disturbance.ReduceOrKillMarkedCohort(biocohort);
                    // Disturbances return reduction in aboveground biomass
                    int _reduction = disturbance.ReduceOrKillMarkedCohort(cohort);
                    //double reductionProp = _reduction / cohort.Biomass;
                    // JSF - This works with removal from Landuse extension
                    int treeRemoval = _reduction;
                    //int treeRemoval = (int)Math.Round(cohort.Treenumber * reductionProp);
                    reduction.Add(_reduction);
                    if (reduction[reduction.Count() - 1] >= cohort.Treenumber)  //Compare to aboveground biomass
                    {

                        DisturbanceKilled(cohort, cohort.Treenumber, disturbance.Type);
                        ToRemove.Add((Cohort) cohort);
                        // Edited by BRM - 090115
                    }
                    else
                    {
                        //FIXME compute treenumber reduction from disturbance reduction
                        //Proportion of aboveground biomass
                        DisturbanceKilled(cohort, treeRemoval, disturbance.Type);
                        cohort.ChangeTreenumber(-treeRemoval);  // Reduction applies to all biomass
                    }
                    
                    //
                }
                
            }


            foreach (Cohort cohort in ToRemove)
            {
                RemoveCohort(cohort, disturbance.Type);
            }

            return reduction.Sum();
        }

        public int ReduceOrKillBiomassCohorts(IDisturbance disturbance)
        {
            List<int> reduction = new List<int>();

            List<Cohort> ToRemove = new List<Cohort>();

            foreach (List<Cohort> species_cohort in cohorts.Values)
            {
                //Landis.Library.DensityCohorts.SpeciesCohorts species_cohorts = GetSpeciesCohort(cohorts[species_cohort[0].Species]);
                foreach (Landis.Library.DensityCohorts.ICohort cohort in (IEnumerable<Landis.Library.DensityCohorts.ICohort>)species_cohort)
                //for (int c =0;c< species_cohort.Count(); c++)
                {
                    //FIXME - JSF
                    //Landis.Library.BiomassCohorts.ICohort biocohort = (Library.BiomassCohorts.ICohort) cohort;
                    //int _reduction = disturbance.ReduceOrKillMarkedCohort(biocohort);
                    // Disturbances return reduction in aboveground biomass
                    int _reduction = disturbance.ReduceOrKillMarkedCohort(cohort);

                    int cohortBiomass = cohort.Biomass;
                    double reductionProp = (double)_reduction / Math.Max((double)cohortBiomass, 1);
                    int treeRemoval = (int)Math.Round(cohort.Treenumber * reductionProp);
                    //  The Biomass Cohort interface returns biomass removed (g/m2), not trees
                    reduction.Add(Math.Min(Math.Max(_reduction, 0), cohortBiomass));
                    if (treeRemoval >= cohort.Treenumber)  //Compare to existing number of trees
                    {
                        DisturbanceKilled(cohort, cohort.Treenumber, disturbance.Type);
                        ToRemove.Add((Cohort)cohort);
                        // Edited by BRM - 090115
                    }
                    else
                    {
                        //FIXME compute treenumber reduction from disturbance reduction
                        //Proportion of aboveground biomass
                        DisturbanceKilled(cohort, treeRemoval, disturbance.Type);
                        cohort.ChangeTreenumber(-treeRemoval);  // Reduction applies to all biomass
                    }
                    //
                }

            }

            foreach (Cohort cohort in ToRemove)
            {
                RemoveCohort(cohort, disturbance.Type);
            }

            return reduction.Sum();
        }

        public int ReduceOrKillBiomassCohorts(Library.BiomassCohorts.IDisturbance disturbance)
        {
            List<int> reduction = new List<int>();

            List<Cohort> ToRemove = new List<Cohort>();

            foreach (List<Cohort> species_cohort in cohorts.Values)
            {
                //Landis.Library.DensityCohorts.SpeciesCohorts species_cohorts = GetSpeciesCohort(cohorts[species_cohort[0].Species]);
                foreach (Landis.Library.DensityCohorts.ICohort cohort in (IEnumerable<Landis.Library.DensityCohorts.ICohort>)species_cohort)
                //for (int c =0;c< species_cohort.Count(); c++)
                {
                    //FIXME - JSF
                    //Landis.Library.BiomassCohorts.ICohort biocohort = (Library.BiomassCohorts.ICohort) cohort;
                    //int _reduction = disturbance.ReduceOrKillMarkedCohort(biocohort);
                    // Disturbances return reduction in aboveground biomass
                    int _reduction = disturbance.ReduceOrKillMarkedCohort(cohort);
                    int cohortBiomass = cohort.Biomass;
                    double reductionProp = (double)_reduction / Math.Max((double)cohortBiomass, 1);
                    int treeRemoval = (int)Math.Round(cohort.Treenumber * reductionProp);
                    //  The Biomass Cohort interface returns biomass removed (g/m2), not trees
                    reduction.Add(Math.Min(Math.Max(_reduction, 0), cohortBiomass));
                    if (treeRemoval >= cohort.Treenumber)  //Compare to existing number of trees
                    {
                        DisturbanceKilled(cohort, cohort.Treenumber, disturbance.Type);
                        ToRemove.Add((Cohort)cohort);
                        // Edited by BRM - 090115
                    }
                    else
                    {
                        //FIXME compute treenumber reduction from disturbance reduction
                        //Proportion of aboveground biomass
                        DisturbanceKilled(cohort, treeRemoval, disturbance.Type);
                        cohort.ChangeTreenumber(-treeRemoval);  // Reduction applies to all biomass
                    }
                    //
                }

            }

            foreach (Cohort cohort in ToRemove)
            {
                RemoveCohort(cohort, disturbance.Type);
            }

            return reduction.Sum();
        }

        public int AgeMax 
        {
            get
            {
                
                return (cohorts.Values.Count() > 0) ? cohorts.Values.Max(o => o.Max(x => x.Age)) : -1;

            }
        }

        public int ShadeMax
        {
            get
            {
                int maxShade = 0;
                foreach (ISpecies spc in cohorts.Keys)
                {
                    if (spc.ShadeTolerance > maxShade) maxShade = spc.ShadeTolerance;
                }
                return maxShade;
            }
        }

        Landis.Library.AgeOnlyCohorts.ISpeciesCohorts Landis.Library.Cohorts.ISiteCohorts<Landis.Library.AgeOnlyCohorts.ISpeciesCohorts>.this[ISpecies species]
        {
            get
            {
                //  Cohorts are keyed by the core ISpecies. Looking up the SpeciesDensity wrapper
                //  (a different object) never matched, so this always returned null.
                if (cohorts.ContainsKey(species))
                {
                    return (Landis.Library.AgeOnlyCohorts.ISpeciesCohorts)GetSpeciesCohort(cohorts[species]);
                }
                return null;
            }
        }
        Landis.Library.BiomassCohorts.ISpeciesCohorts Landis.Library.Cohorts.ISiteCohorts<Landis.Library.BiomassCohorts.ISpeciesCohorts>.this[ISpecies species]
        {
            get
            {
                if (cohorts.ContainsKey(species))
                {
                    return (Landis.Library.BiomassCohorts.ISpeciesCohorts)GetSpeciesCohort(cohorts[species]);
                }
                return null;
            }
        }

        public Landis.Library.DensityCohorts.ISpeciesCohorts this[ISpecies species]
        {
            get
            {
                //ISpeciesDensity speciesdensity = SpeciesParameters.SpeciesDensity.AllSpecies[species.Index];
                if (cohorts.ContainsKey(species))
                {
                    
                    return GetSpeciesCohort(cohorts[species]);
                }
                return null;
                
            }
        }

        void ISiteCohorts.RemoveMarkedCohorts(ICohortDisturbance disturbance)
        {
            /*
            if (AgeOnlyDisturbanceEvent != null)
            {
                AgeOnlyDisturbanceEvent(this, new Landis.Library.BiomassCohorts.DisturbanceEventArgs(disturbance.CurrentSite, disturbance.Type));
            }
             */

            //FIXME - JSF
            //ReduceOrKillBiomassCohorts(new Landis.Library.BiomassCohorts.WrappedDisturbance(disturbance));
            ReduceOrKillDensityCohorts(disturbance);
        }

        void ISiteCohorts.RemoveMarkedCohorts(ISpeciesCohortsDisturbance disturbance)
        {
            /*
            if (AgeOnlyDisturbanceEvent != null)
            {
                AgeOnlyDisturbanceEvent(this, new Landis.Library.BiomassCohorts.DisturbanceEventArgs(disturbance.CurrentSite, disturbance.Type));
            }
            */

            // Does this only occur when a site is disturbed?
            //Allocation.ReduceDeadPools(this, disturbance.Type); 

            //  Go through list of species cohorts from back to front so that
            //  a removal does not mess up the loop.
            int totalReduction = 0;

            List<Cohort> ToRemove = new List<Cohort>();

            SpeciesCohortBoolArray isSpeciesCohortDamaged = new SpeciesCohortBoolArray();

            foreach (ISpecies spc in cohorts.Keys)
            {
                Landis.Library.DensityCohorts.SpeciesCohorts speciescohort = GetSpeciesCohort(cohorts[spc]);

                isSpeciesCohortDamaged.SetAllFalse(speciescohort.Count);

                disturbance.MarkCohortsForDeath(speciescohort, isSpeciesCohortDamaged);

                for (int c = 0; c < isSpeciesCohortDamaged.Count; c++)
                {
                    if (isSpeciesCohortDamaged[c])
                    {
                        totalReduction += speciescohort[c].Treenumber;

                        ToRemove.Add(cohorts[spc][c]);
//                        ToRemove.AddRange(cohorts[spc].Where(o => o.Age == speciescohort[c].Age));
                    }
                }

            }
            foreach (Cohort cohort in ToRemove)
            {
                DisturbanceKilled(cohort, cohort.Treenumber, disturbance.Type);
                Landis.Library.DensityCohorts.Cohort.KilledByAgeOnlyDisturbance(disturbance, cohort, disturbance.CurrentSite, disturbance.Type);
                RemoveCohort(cohort, disturbance.Type);
            }
        }

        //---------------------------------------------------------------------

        void AgeCohort.ISiteCohorts.RemoveMarkedCohorts(AgeCohort.ICohortDisturbance disturbance)
        {
            if (AgeOnlyDisturbanceEvent != null)
                AgeOnlyDisturbanceEvent(this, new DisturbanceEventArgs(disturbance.CurrentSite,
                                                                       disturbance.Type));
            ReduceOrKillDensityCohorts(new WrappedDisturbance(disturbance));
        }

        //---------------------------------------------------------------------

        void AgeCohort.ISiteCohorts.RemoveMarkedCohorts(AgeCohort.ISpeciesCohortsDisturbance disturbance)
        {
            if (AgeOnlyDisturbanceEvent != null)
                AgeOnlyDisturbanceEvent(this, new DisturbanceEventArgs(disturbance.CurrentSite,
                                                                       disturbance.Type));

            //  As the density version: the disturbance marks cohorts by index in each species'
            //  cohorts (a view of the site's own list, so indices match), then the marked
            //  cohorts die. This used to be empty, so age-only species disturbances removed nothing.
            List<Cohort> toRemove = new List<Cohort>();
            AgeCohort.SpeciesCohortBoolArray isDamaged = new AgeCohort.SpeciesCohortBoolArray();
            foreach (ISpecies spc in cohorts.Keys)
            {
                Landis.Library.DensityCohorts.SpeciesCohorts speciesCohorts = GetSpeciesCohort(cohorts[spc]);
                isDamaged.SetAllFalse(speciesCohorts.Count);
                disturbance.MarkCohortsForDeath(speciesCohorts, isDamaged);
                for (int c = 0; c < isDamaged.Count; c++)
                    if (isDamaged[c])
                        toRemove.Add(cohorts[spc][c]);
            }
            foreach (Cohort cohort in toRemove)
            {
                DisturbanceKilled(cohort, cohort.Treenumber, disturbance.Type);
                Landis.Library.DensityCohorts.Cohort.KilledByAgeOnlyDisturbance(disturbance, cohort, disturbance.CurrentSite, disturbance.Type);
                RemoveCohort(cohort, disturbance.Type);
            }
        }

        //---------------------------------------------------------------------

        /// <summary>
        /// Occurs when a site is disturbed by an age-only disturbance.
        /// </summary>
        public static event DisturbanceEventHandler AgeOnlyDisturbanceEvent;

        //---------------------------------------------------------------------

        //---------------------------------------------------------------------

        /// <summary>
        /// True when trees a disturbance kills become snags and dead biomass: every
        /// disturbance (fire, wind, insects, ...) except harvest and land-use removals,
        /// which take the trees off the site. A disturbance with no type makes none.
        /// </summary>
        public static bool DisturbanceMakesSnags(ExtensionType disturbanceType)
        {
            return disturbanceType != null
                && !disturbanceType.IsMemberOf("disturbance:harvest")
                && !disturbanceType.IsMemberOf("disturbance:land use");
        }

        /// <summary>
        /// Records trees of a cohort killed by a disturbance and, unless it is a harvest,
        /// sends them to the snag and dead pools. Call before the cohort is reduced or removed.
        /// </summary>
        //  Trees killed by disturbances since the last reproduction, per species: stems of
        //  sprout age (for resprouting) and mature stems (for serotiny). Null until a kill.
        private Dictionary<ISpecies, long> killedSproutStems;
        private Dictionary<ISpecies, long> killedMatureStems;

        private static void AddKilled(ref Dictionary<ISpecies, long> killed, ISpecies species, int trees)
        {
            if (killed == null)
                killed = new Dictionary<ISpecies, long>();
            long n;
            killed.TryGetValue(species, out n);
            killed[species] = n + trees;
        }

        private static int GetKilled(Dictionary<ISpecies, long> killed, ISpecies species)
        {
            long n;
            if (killed == null || !killed.TryGetValue(species, out n))
                return 0;
            return (int)Math.Min(n, int.MaxValue);
        }

        /// <summary>Trees of a species in sprout-age cohorts killed by disturbances since the last reproduction.</summary>
        public int KilledSproutStems(ISpecies species) { return GetKilled(killedSproutStems, species); }

        /// <summary>Mature trees of a species killed by fire since the last reproduction (part of the serotinous seed source).</summary>
        public int KilledMatureStems(ISpecies species) { return GetKilled(killedMatureStems, species); }

        /// <summary>Forgets the disturbance kills, after reproduction has used them.</summary>
        public void ClearDisturbanceKills()
        {
            killedSproutStems = null;
            killedMatureStems = null;
        }

        private void DisturbanceKilled(ICohort cohort, int deadTrees, ExtensionType disturbanceType)
        {
            deadTrees = Math.Min(deadTrees, cohort.Treenumber);
            if (deadTrees <= 0)
                return;
            MortalityLog.Record(this, cohort, deadTrees, MortalityLog.DisturbanceCause(disturbanceType));
            //  Stems available for post-disturbance regeneration (any typed disturbance, harvest
            //  included, as the death event sends all of them to Reproduction)
            if (disturbanceType != null)
            {
                ISpecies species = cohort.Species;
                if (species.MinSproutAge <= cohort.Age && cohort.Age <= species.MaxSproutAge)
                    AddKilled(ref killedSproutStems, species, deadTrees);
                if (cohort.Age >= species.Maturity && disturbanceType.IsMemberOf("disturbance:fire"))
                    AddKilled(ref killedMatureStems, species, deadTrees);
            }
            if (DisturbanceMakesSnags(disturbanceType))
                DeadBiomass.TreesDied(Site, cohort, deadTrees);
        }

        public void RemoveCohort(Cohort cohort, ExtensionType disturbanceType)
        {
            List<Cohort> speciesCohorts;
            if (!cohorts.TryGetValue(cohort.Species, out speciesCohorts) || !speciesCohorts.Remove(cohort))
                return;  // already removed

            if (speciesCohorts.Count == 0)
            {
                cohorts.Remove(cohort.Species);
            }
            Cohort.Died(this, cohort, Site, disturbanceType);

        }

        public bool IsMaturePresent(ISpecies species)
        {
            //ISpeciesDensity densitySpecies = SpeciesParameters.SpeciesDensity[species];

            bool speciesPresent = cohorts.ContainsKey(species);

            bool IsMaturePresent = (speciesPresent && (cohorts[species].Max(o => o.Age) >= species.Maturity)) ? true : false;

            return IsMaturePresent;
        }

        public Landis.Library.Parameters.Species.AuxParm<int> SpeciesSeed
        {
            get
            {
                Landis.Library.Parameters.Species.AuxParm<int> SpeciesSeed = new Library.Parameters.Species.AuxParm<int>(EcoregionData.ModelCore.Species);

                foreach (ISpecies spc in cohorts.Keys)
                {
                    SpeciesSeed[spc] = cohorts[spc].Sum(o => o.Treenumber);
                }
                return SpeciesSeed;
            }
        }

        public void AddNewCohort(Cohort newCohort)
        {
            newCohort.SiteEcoregion = this.Ecoregion;
            AddNewCohortToList(newCohort);
        }

        private void AddNewCohortToList(Cohort newCohort)
        {
            List<Cohort> speciesCohorts;
            if (cohorts.TryGetValue(newCohort.Species, out speciesCohorts))
            {
                //  Young cohorts (age below the succession timestep) are merged into one.
                //  When more than one exists, the extras are merged and removed; they used
                //  to be merged but left in the list, which counted their trees twice.
                Cohort young = null;
                for (int c = speciesCohorts.Count - 1; c >= 0; c--)
                {
                    if (speciesCohorts[c].Age >= Timestep)
                        continue;
                    if (young == null)
                        young = speciesCohorts[c];
                    else
                    {
                        speciesCohorts[c].Accumulate(young);
                        speciesCohorts.Remove(young);
                        young = speciesCohorts[c];
                    }
                }

                if (young != null)
                {
                    young.Accumulate(newCohort);
                    return;
                }

                speciesCohorts.Add(newCohort);
                return;
            }
            cohorts.Add(newCohort.Species, new List<Cohort>(new Cohort[] { newCohort }));
        }

        /// <summary>
        /// The site's own list of a species' cohorts (not a copy), or null if the species has
        /// none. Change cohorts through disturbances, not by editing the list.
        /// </summary>
        public List<Cohort> CohortList(ISpecies species)
        {
            List<Cohort> list;
            return cohorts.TryGetValue(species, out list) ? list : null;
        }

        /// <summary>The species that have cohorts at the site.</summary>
        public IEnumerable<ISpecies> SpeciesWithCohorts
        {
            get { return cohorts.Keys; }
        }

        Landis.Library.DensityCohorts.SpeciesCohorts GetSpeciesCohort(List<Cohort> cohorts)
        {
            //  A view of the site's own list: no copies, and diameters and biomass are the
            //  cohorts' own. It used to build a copy, with diameters and biomass recomputed,
            //  on every indexer call and enumeration.
            return new Library.DensityCohorts.SpeciesCohorts(cohorts[0].Species, cohorts);
        }
        
 
        public IEnumerator<Landis.Library.DensityCohorts.ISpeciesCohorts> GetEnumerator()
        {
            foreach (ISpecies species in cohorts.Keys)
            {
                Landis.Library.DensityCohorts.SpeciesCohorts speciescohort = GetSpeciesCohort(cohorts[species]);
                yield return (Library.DensityCohorts.ISpeciesCohorts) speciescohort;
            }
        }

        IEnumerator IEnumerable.GetEnumerator()
        {
            return GetEnumerator();
        }

        IEnumerator<Landis.Library.BiomassCohorts.ISpeciesCohorts> IEnumerable<Landis.Library.BiomassCohorts.ISpeciesCohorts>.GetEnumerator()
        {
            foreach (ISpecies species in cohorts.Keys)
            {
                Landis.Library.DensityCohorts.SpeciesCohorts speciescohort = GetSpeciesCohort(cohorts[species]);
                Landis.Library.BiomassCohorts.ISpeciesCohorts isp = (Landis.Library.BiomassCohorts.ISpeciesCohorts)speciescohort;
                yield return isp;
            }
             
        }

        IEnumerator<Landis.Library.AgeOnlyCohorts.ISpeciesCohorts> IEnumerable<Landis.Library.AgeOnlyCohorts.ISpeciesCohorts>.GetEnumerator()
        {
            foreach (ISpecies species in cohorts.Keys)
            {
                Landis.Library.DensityCohorts.SpeciesCohorts speciescohort = GetSpeciesCohort(cohorts[species]);
                Landis.Library.AgeOnlyCohorts.ISpeciesCohorts isp = (Landis.Library.AgeOnlyCohorts.ISpeciesCohorts)speciescohort;
                yield return isp;
            }

             
        }
       

    }


}

