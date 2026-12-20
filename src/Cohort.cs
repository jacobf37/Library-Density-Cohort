//  Authors:  Robert M. Scheller, James B. Domingo

using Landis.Core;
using Landis.SpatialModeling;
using Landis.Utilities;
using System;
using System.Collections.Generic;


namespace Landis.Library.DensityCohorts
{
    /// <summary>
    /// A species cohort with density information.
    /// </summary>
    public class Cohort
        : Landis.Library.DensityCohorts.ICohort
        //Landis.Library.DensityCohorts.ICohort, Landis.Library.AgeOnlyCohorts.ICohort, Landis.Library.BiomassCohorts.ICohort
    {

        private ISpecies species;
        private ISpeciesDensity speciesDensity;
        private CohortData data;
        private ushort age;
        private int treenumber;
        private bool firstYear;
        private float diameter;
        public static IEcoregion ecoregion;
        public static ActiveSite site;
        //  The ecoregion of the site this cohort is on, set when it is added to a SiteCohorts.
        //  Used for table diameters, so they do not depend on the static current-site ecoregion.
        private IEcoregion siteEcoregion;

        public IEcoregion SiteEcoregion
        {
            get { return siteEcoregion; }
            internal set { siteEcoregion = value; }
        }
        
        //---------------------------------------------------------------------

        public ISpecies Species
        {
            get {
                return species;
            }
        }
        //---------------------------------------------------------------------

        public ISpeciesDensity DensitySpecies
        {
            get
            {
                return speciesDensity;
            }
        }
        //---------------------------------------------------------------------

        public ushort Age
        {
            get {
                return data.Age;
            }
        }

        //---------------------------------------------------------------------

        public int Biomass
        {
            get
            {
                //JSF - Output for Biomass in FIA units
                float bioCoef_1 = SpeciesParameters.biomass_util.GetBiomassData(this.speciesDensity.BiomassClass, 1);
                float bioCoef_2 = SpeciesParameters.biomass_util.GetBiomassData(this.speciesDensity.BiomassClass, 2);
                double biomass = Math.Exp(bioCoef_1 + (bioCoef_2 * Math.Log(Diameter))) * this.data.Treenumber; // Mg/cell
                double biomass_gm2 = biomass * 1000 / (EcoregionData.ModelCore.CellLength * EcoregionData.ModelCore.CellLength);
                int biomass_gm2_int = Math.Max(System.Convert.ToInt32(biomass_gm2), 1);
                this.data.Biomass = biomass_gm2_int;
                return biomass_gm2_int;

            }
        }

        //---------------------------------------------------------------------

        public float Diameter
        {
            get
            {
                //  The stored diameter is kept current in both modes: DiameterGrowth grows it,
                //  and in age-diameter table mode the constructors and IncrementAge set it from
                //  the cohort's own ecoregion. Only cohorts with none yet (new cohorts) fall back
                //  to the table, using the static current-site ecoregion.
                if (data.Diameter > 0)
                    return data.Diameter;
                return DiameterInputs.Lookup(siteEcoregion ?? ecoregion, species, Age);
            }
        }

        //---------------------------------------------------------------------

        //---------------------------------------------------------------------

        public float cohortDiameter(ActiveSite site)
        {
        
                //FIXME - this seems to be working
            float diameter = DiameterInputs.Lookup(siteEcoregion ?? ecoregion, species, Age);
            return diameter;
            
        }

        //---------------------------------------------------------------------

        /// <summary>
        /// Sets the cohort's diameter (cm) and recomputes its biomass. Used by DiameterGrowth.
        /// </summary>
        public void SetDiameter(float newDiameter)
        {
            data.Diameter = newDiameter;
            data.Biomass = this.Biomass;
        }

        //---------------------------------------------------------------------

        public void Accumulate(Cohort c)
        {
            int n1 = data.Treenumber, n2 = c.data.Treenumber;
            float d1 = data.Diameter, d2 = c.data.Diameter;
            data.Treenumber = n1 + n2;
            //  Keep the merged cohort's quadratic mean diameter when both have one
            if (d1 > 0 && d2 > 0 && n1 + n2 > 0)
                data.Diameter = (float)Math.Sqrt(((double)n1 * d1 * d1 + (double)n2 * d2 * d2) / (n1 + n2));
            else if (d1 <= 0 && d2 > 0)
                data.Diameter = d2;
            data.Biomass = this.Biomass;
        }

        //---------------------------------------------------------------------

        public int Treenumber
        {
            get
            {
                return data.Treenumber;
            }
        }

        //---------------------------------------------------------------------

        /// <summary>
        /// The cohort's age and density data.
        /// </summary>
        public CohortData Data
        {
            get {
                return data;
            }
        }


        //---------------------------------------------------------------------
        // Constructor
        public Cohort(ISpecies species, ushort year_of_birth, string SiteName, int treenumber)
        {
            this.species = species;
            this.speciesDensity = SpeciesParameters.SpeciesDensity.AllSpecies[species.Index];
            this.data.Age = 1;

            //FIXME JSF- initialize the number of trees in a new cohort
            this.data.Treenumber = treenumber;

            firstYear = true;
        }

        //---------------------------------------------------------------------

        public static void SetSiteAccessFunctions(SiteCohorts sitecohorts)
        {
            Cohort.ecoregion = sitecohorts.Ecoregion;
            Cohort.site = sitecohorts.Site;
        }

        //---------------------------------------------------------------------

        public static void RaiseDeathEvent(object sender,
                    Cohort cohort,
                    ActiveSite site,
                    ExtensionType disturbanceType)
        {
            if (DeathEvent != null)
            {
                DeathEvent(sender, new Landis.Library.DensityCohorts.DeathEventArgs(cohort, site, disturbanceType));
            }

        }

        //---------------------------------------------------------------------

        public Cohort(ISpecies species,
                      ushort   age,
                      int   treenumber,
                      IEcoregion ecoregion)
        {
            this.species = (ISpecies) species;
            this.speciesDensity = SpeciesParameters.SpeciesDensity.AllSpecies[species.Index];
            this.data.Age = age;
            this.data.Treenumber = treenumber;
            this.data.Diameter = 0;
            this.data.Biomass = 0;

            if (ecoregion.Active)
            {
                float diameter = DiameterInputs.Lookup(ecoregion, species, Age);
                this.data.Diameter = diameter;
                //FIXME ---- JSF
                //ISpeciesDensity speciesdensity = SpeciesParameters.SpeciesDensity.AllSpecies[species.Index];
                float bioCoef_1 = SpeciesParameters.biomass_util.GetBiomassData(this.speciesDensity.BiomassClass, 1);
                float bioCoef_2 = SpeciesParameters.biomass_util.GetBiomassData(this.speciesDensity.BiomassClass, 2);
                double biomass = Math.Exp(bioCoef_1 + (bioCoef_2 * Math.Log(diameter))) * this.data.Treenumber; // Mg/cell
                double biomass_gm2 = biomass * 1000 / (EcoregionData.ModelCore.CellLength * EcoregionData.ModelCore.CellLength);
                int biomass_gm2_int = Math.Max(System.Convert.ToInt32(biomass_gm2), 1);
                this.data.Biomass = biomass_gm2_int;
            }
        }

        //---------------------------------------------------------------------

        public Cohort(ISpecies   species,
                      CohortData cohortData)
        {
            this.species = (ISpecies) species;
            this.speciesDensity = SpeciesParameters.SpeciesDensity.AllSpecies[species.Index];
            this.data = cohortData;
        }

        //---------------------------------------------------------------------

        //---------------------------------------------------------------------

        public Cohort(ISpecies species,
                      ushort age,
                      int treenumber)
        {
            this.species = (ISpecies)species;
            this.speciesDensity = SpeciesParameters.SpeciesDensity.AllSpecies[species.Index];
            this.data.Age = age;
            this.data.Treenumber = treenumber;
            this.data.Diameter = 0;
            this.data.Biomass = 0;
        }

        //---------------------------------------------------------------------

        public Cohort(Cohort cohort) // : base(cohort.species, new Landis.Library.BiomassCohorts.CohortData(cohort.age, cohort.Biomass))
        {
            this.species = (ISpecies) cohort.Species;
            this.speciesDensity = SpeciesParameters.SpeciesDensity.AllSpecies[this.species.Index];
            this.data.Age = cohort.Age;
            this.data.Treenumber = cohort.Treenumber;
            this.diameter = cohort.Diameter;
            this.data.Diameter = cohort.Data.Diameter;
            this.data.Biomass = cohort.Biomass;
            this.siteEcoregion = cohort.siteEcoregion;
        }

        //---------------------------------------------------------------------

        public Cohort(ISpecies species, ushort age, int treenumber, string SiteName, ushort firstYear, IEcoregion siteEcoregion)
        {
            //InitializeSubLayers();
            this.species = (ISpecies) species;
            this.speciesDensity = SpeciesParameters.SpeciesDensity.AllSpecies[species.Index];
            this.siteEcoregion = siteEcoregion;
            IEcoregion ecoregion = siteEcoregion;   // was the static field, which changed the current-site ecoregion for every cohort
            this.data.Age = age;
            this.data.Treenumber = treenumber;
            if (ecoregion.Active)
            {
                float diameter = DiameterInputs.Lookup(ecoregion, species, Age);
                this.data.Diameter = diameter;
                //FIXME ---- JSF
                //ISpeciesDensity speciesdensity = SpeciesParameters.SpeciesDensity.AllSpecies[species.Index];
                float bioCoef_1 = SpeciesParameters.biomass_util.GetBiomassData(this.speciesDensity.BiomassClass, 1);
                float bioCoef_2 = SpeciesParameters.biomass_util.GetBiomassData(this.speciesDensity.BiomassClass, 2);
                double biomass = Math.Exp(bioCoef_1 + (bioCoef_2 * Math.Log(diameter))) * this.data.Treenumber; // Mg/cell
                double biomass_gm2 = biomass * 1000 / (EcoregionData.ModelCore.CellLength * EcoregionData.ModelCore.CellLength);
                int biomass_gm2_int = Math.Max(System.Convert.ToInt32(biomass_gm2), 1);
                this.data.Biomass = biomass_gm2_int;
            }

        }

        //---------------------------------------------------------------------

        /// <summary>
        /// Increments the cohort's age by one year.
        /// </summary>
        public void IncrementAge()
        {
            int successionTimestep = Landis.Library.DensityCohorts.Cohorts.SuccessionTimeStep;

            if (data.Age % successionTimestep == 0)
            {
                ushort newAge = (ushort)(data.Age + successionTimestep);
                data.Age = newAge;
            } 
            else
            {
                ushort newAge = (ushort)(((data.Age / successionTimestep) + 1) * successionTimestep);
                data.Age = newAge;
            }

            IEcoregion eco = siteEcoregion ?? ecoregion;
            if (eco.Active)
            {
                //  With dynamic diameter growth the diameter is state, grown by DiameterGrowth;
                //  only the age-diameter table mode resets it from the new age.
                float diameter = (DiameterGrowth.Enabled && data.Diameter > 0)
                    ? data.Diameter
                    : DiameterInputs.Lookup(eco, species, Age);
                this.data.Diameter = diameter;
                //FIXME ---- JSF
                //ISpeciesDensity speciesdensity = SpeciesParameters.SpeciesDensity.AllSpecies[species.Index];
                float bioCoef_1 = SpeciesParameters.biomass_util.GetBiomassData(this.speciesDensity.BiomassClass, 1);
                float bioCoef_2 = SpeciesParameters.biomass_util.GetBiomassData(this.speciesDensity.BiomassClass, 2);
                double biomass = Math.Exp(bioCoef_1 + (bioCoef_2 * Math.Log(diameter))) * this.data.Treenumber; // Mg/cell
                double biomass_gm2 = biomass * 1000 / (EcoregionData.ModelCore.CellLength * EcoregionData.ModelCore.CellLength);
                int biomass_gm2_int = Math.Max(System.Convert.ToInt32(biomass_gm2), 1);
                this.data.Biomass = biomass_gm2_int;
            }
        }

        //---------------------------------------------------------------------

        /// <summary>
        /// Changes the cohort's tree number.
        /// </summary>
        public void ChangeTreenumber(int delta)
        {
            int newTreenumber = data.Treenumber + delta;
            data.Treenumber = System.Math.Max(0, newTreenumber);
            //if (data.Treenumber == 0)
            //{
            //    RemoveCohort(cohort, null);
            //}
            data.Biomass = this.Biomass;
        }

        //---------------------------------------------------------------------

        public double ComputeCohortBasalArea(ICohort cohort)
        {
            double local_const = 3.1415926 / (4 * 10000.00);

            double cohortBA = Math.Pow(cohort.Diameter, 2) * local_const * cohort.Treenumber;

            return cohortBA;
        }

        //---------------------------------------------------------------------

        public int ComputeCohortBiomass(ICohort cohort)
        {
            float bioCoef_1 = SpeciesParameters.biomass_util.GetBiomassData(this.speciesDensity.BiomassClass, 1);
            float bioCoef_2 = SpeciesParameters.biomass_util.GetBiomassData(this.speciesDensity.BiomassClass, 2);
            double biomass = Math.Exp(bioCoef_1 + (bioCoef_2 * Math.Log(Diameter))) * this.data.Treenumber; // Mg/cell
            double biomass_gm2 = biomass * 1000 / (EcoregionData.ModelCore.CellLength * EcoregionData.ModelCore.CellLength);
            int biomass_gm2_int = Math.Max(System.Convert.ToInt32(biomass_gm2), 1);
            this.data.Biomass = biomass_gm2_int;

            return biomass_gm2_int;
        }

        //---------------------------------------------------------------------

        public int ComputeNonWoodyBiomass(ActiveSite site)
        {
            Percentage nonWoodyPercentage = Cohorts.BiomassCalculator.ComputeNonWoodyPercentage(this, site);
            return (int)(data.Biomass * nonWoodyPercentage);
        }

        //---------------------------------------------------------------------

        public float ComputeCohortRD(Cohort cohort)
        {
            return (float)SiteVars.CohortRD(cohort);
        }

        //---------------------------------------------------------------------

        /// <summary>
        /// Occurs when a cohort dies either due to senescence or biomass
        /// disturbances.
        /// </summary>
        public static event DeathEventHandler<DeathEventArgs> DeathEvent;
        //---------------------------------------------------------------------
        public static event PartialDeathEventHandler<PartialDeathEventArgs> PartialDeathEvent;

        /// <summary>
        /// Raises a Cohort.DeathEvent if partial mortality.
        /// </summary>
        public static void PartialMortality(object sender,
                                ICohort cohort,
                                ActiveSite site,
                                ExtensionType disturbanceType,
                                float reduction)
        {
            if (PartialDeathEvent != null)
                PartialDeathEvent(sender, new PartialDeathEventArgs(cohort, site, disturbanceType, reduction));
        }

        //---------------------------------------------------------------------

        /// <summary>
        /// Raises a Cohort.DeathEvent.
        /// </summary>
        public static void Died(object     sender,
                                ICohort    cohort,
                                ActiveSite site,
                                ExtensionType disturbanceType)
        {
            if (DeathEvent != null)
                DeathEvent(sender, new DeathEventArgs(cohort, site, disturbanceType));
        }

        //---------------------------------------------------------------------

        /// <summary>
        /// Occurs when a cohort is killed by an age-only disturbance.
        /// </summary>
        public static event DeathEventHandler<DeathEventArgs> AgeOnlyDeathEvent;

        //---------------------------------------------------------------------

        /// <summary>
        /// Raises a Cohort.AgeOnlyDeathEvent.
        /// </summary>
        public static void KilledByAgeOnlyDisturbance(object     sender,
                                                      ICohort    cohort,
                                                      ActiveSite site,
                                                      ExtensionType disturbanceType)
        {
            if (AgeOnlyDeathEvent != null)
                AgeOnlyDeathEvent(sender, new DeathEventArgs(cohort, site, disturbanceType));
        }
    }
}
