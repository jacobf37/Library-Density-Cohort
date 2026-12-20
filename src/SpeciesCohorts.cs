//  Authors:  Robert M. Scheller, James B. Domingo

using Landis.Core;
using Landis.Library.AgeOnlyCohorts;
using Landis.SpatialModeling;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using Landis.Library.BiomassCohorts;
using log4net;
//using Landis.Extension.Succession.BiomassPnET;
using System.Linq;

namespace Landis.Library.DensityCohorts
{
    /// <summary>
    /// The cohorts for a particular species at a site.
    /// </summary>
    public class SpeciesCohorts
        : DensityCohorts.ISpeciesCohorts,
          BiomassCohorts.ISpeciesCohorts,
          AgeOnlyCohorts.ISpeciesCohorts
    {
        private static readonly ILog log = LogManager.GetLogger(MethodBase.GetCurrentMethod().DeclaringType);
        private static readonly bool isDebugEnabled = log.IsDebugEnabled;
        //---------------------------------------------------------------------

        private ISpecies species;
        private bool isMaturePresent;

        //  Cohort data is in oldest to youngest order.
        private List<CohortData> cohortData;

        //  A view of a site's own cohort list (SiteCohorts.GetSpeciesCohort). Reading it makes
        //  no copies; the first change (AddNewCohort, MarkCohorts, ...) copies the cohorts into
        //  cohortData and works on that copy, as these objects always did.
        private List<Cohort> live;

        internal SpeciesCohorts(ISpecies species, List<Cohort> siteCohorts)
        {
            this.species = species;
            this.live = siteCohorts;
        }

        private void Materialize()
        {
            if (live == null)
                return;
            cohortData = new List<CohortData>(live.Count);
            isMaturePresent = false;
            foreach (Cohort cohort in live)
            {
                CohortData data = new CohortData(cohort.Age, cohort.Treenumber);
                data.Diameter = cohort.Diameter;
                data.Biomass = cohort.Biomass;
                cohortData.Add(data);
                if (cohort.Age >= species.Maturity)
                    isMaturePresent = true;
            }
            live = null;
        }
        //private List<Landis.Library.BiomassCohorts.CohortData> biocohortData;
        //---------------------------------------------------------------------

        public int Count
        {
            get {
                return live != null ? live.Count : cohortData.Count;
            }
        }

        //---------------------------------------------------------------------

        public int TotalBiomass
        {
            get
            {
                return live != null ? live.Sum(o => o.Biomass) : cohortData.Sum(o => o.Biomass);
            }
        }

        //---------------------------------------------------------------------

        public ISpecies Species
        {
            get {
                return species;
            }
        }

        //---------------------------------------------------------------------

        public bool IsMaturePresent
        {
            get {
                if (live != null)
                    return live.Any(o => o.Age >= species.Maturity);
                return isMaturePresent;
            }
        }

        //---------------------------------------------------------------------

        public ICohort this[int index]
        {
            get {
                if (live != null)
                    return live[index];
                return new Cohort(species, cohortData[index]);
            }
        }

        //---------------------------------------------------------------------

        /// <summary>
        /// An iterator from the oldest cohort to the youngest.
        /// </summary>
        public OldToYoungIterator OldToYoung
        {
            get {
                Materialize();
                return new OldToYoungIterator(this);
            }
        }

        //---------------------------------------------------------------------

        /// <summary>
        /// Initializes a new instance with one young cohort (age = 1).
        /// </summary>
        public SpeciesCohorts(ISpecies species,
                              ushort initialAge,
                              int   initialTrees,
                              IEcoregion ecoregion)
        {
            this.species = species;
            this.cohortData = new List<CohortData>();
            this.isMaturePresent = false;
            AddNewCohort(initialAge, initialTrees, ecoregion);
            
        }

        //---------------------------------------------------------------------
        /// <summary>
        /// Initializes a new instance with one young cohort (age = 1).
        /// </summary>
        public SpeciesCohorts(ISpecies species,
                              ushort initialAge,
                              int initialTrees)
        {
            this.species = species;
            this.cohortData = new List<CohortData>();
            this.isMaturePresent = false;
            //IEcoregion ecoregion = EcoregionData.ModelCore.Ecoregions.SkipWhile(Eco => !Eco.Active).First();
            AddNewCohort(initialAge, initialTrees);

        }
        //---------------------------------------------------------------------
        /// <summary>
        /// Initializes a new instance with one cohort of a given starting diameter (cm).
        /// Used for initial communities that supply measured DBH; a diameter &lt;= 0 means
        /// the age-diameter table is used instead.
        /// </summary>
        public SpeciesCohorts(ISpecies species,
                              ushort initialAge,
                              int initialTrees,
                              float initialDiameter)
        {
            this.species = species;
            this.cohortData = new List<CohortData>();
            this.isMaturePresent = false;
            CohortData data = new CohortData(initialAge, initialTrees);
            data.Diameter = Math.Max(initialDiameter, 0f);
            this.cohortData.Add(data);
        }

        //---------------------------------------------------------------------

        /// <summary>
        /// Creates a copy of a species' cohorts.
        /// </summary>
        public SpeciesCohorts Clone()
        {
            Materialize();
            SpeciesCohorts clone = new SpeciesCohorts(this.species);
            clone.cohortData = new List<CohortData>(this.cohortData);
            clone.isMaturePresent = this.isMaturePresent;
            return clone;
        }

        //---------------------------------------------------------------------

        /// <summary>
        /// Initializes a new instance with no cohorts.
        /// </summary>
        /// <remarks>
        /// Private constructor used by Clone method.
        /// </remarks>
        private SpeciesCohorts(ISpecies species)
        {
            this.species = species;
        }

        //---------------------------------------------------------------------

        /// <summary>
        /// Adds a new cohort.
        /// </summary>
        public void AddNewCohort(ushort age, int initialTrees, IEcoregion ecoregion)
        {
            //  Diameter and biomass are filled in by UpdateDiameterAndBiomass. (A full Cohort used
            //  to be built here, with a table lookup and biomass, and then thrown away.)
            Materialize();
            this.cohortData.Add(new CohortData(age, initialTrees));
        }

        //---------------------------------------------------------------------

        /// <summary>
        /// Adds a new cohort.
        /// </summary>
        public void AddNewCohort(ushort age, int initialTrees)
        {
            Materialize();
            this.cohortData.Add(new CohortData(age, initialTrees));
        }

        //---------------------------------------------------------------------
        /// <summary>
        /// Gets the age of a cohort at a specific index.
        /// </summary>
        /// <exception cref="System.IndexOutOfRangeException">
        /// </exception>
        /// <summary>
        /// Sets the stored diameter (cm) of the cohort at an index.
        /// </summary>
        public void SetDiameter(int index, float diameter)
        {
            Materialize();
            CohortData data = cohortData[index];
            data.Diameter = diameter;
            cohortData[index] = data;
        }

        //---------------------------------------------------------------------

        public int GetAge(int index)
        {
            if (live != null)
                return live[index].Age;
            return cohortData[index].Age;
        }

        //---------------------------------------------------------------------

        /// <summary>
        /// Combines all young cohorts into a single cohort whose age is the
        /// succession timestep - 1 and whose biomass is the sum of all the
        /// biomasses of the young cohorts.
        /// </summary>
        /// <remarks>
        /// The age of the combined cohort is set to the succession timestep -
        /// 1 so that when the combined cohort undergoes annual growth, its
        /// age will end up at the succession timestep.
        /// <p>
        /// For this method, young cohorts are those whose age is less than or
        /// equal to the succession timestep.  We include the cohort whose age
        /// is equal to the timestep because such a cohort is generated when
        /// reproduction occurs during a succession timestep.
        /// </remarks>
        public void CombineYoungCohorts()
        {
            //  Work from the end of cohort data since the array is in old-to-
            //  young order.
            Materialize();
            int youngCount = 0;
            int totalTrees = 0;
            for (int i = cohortData.Count - 1; i >= 0; i--) {
                CohortData data = cohortData[i];
                if (data.Age <= Cohorts.SuccessionTimeStep) {
                    youngCount++;
                    totalTrees += data.Treenumber;
                }
                else
                    break;
            }

            if (youngCount > 0) {
                cohortData.RemoveRange(cohortData.Count - youngCount, youngCount);
                cohortData.Add(new CohortData((ushort) (Cohorts.SuccessionTimeStep - 1),
                                              totalTrees));
            }
        }

        //---------------------------------------------------------------------

        /// <summary>
        /// Grows an individual cohort for a year, incrementing its age by 1
        /// and updating its biomass for annual growth and mortality.
        /// </summary>
        /// <param name="index">
        /// The index of the cohort to grow; it must be between 0 and Count - 1.
        /// </param>
        /// <param name="site">
        /// The site where the species' cohorts are located.
        /// </param>
        /// <param name="siteBiomass">
        /// The total biomass at the site.  This parameter is changed by the
        /// same amount as the current cohort's biomass.
        /// </param>
        /// <param name="prevYearSiteMortality">
        /// The total mortality at the site during the previous year.
        /// </param>
        /// <param name="cohortMortality">
        /// The total mortality (excluding annual leaf litter) for the current
        /// cohort.
        /// </param>
        /// <returns>
        /// The index of the next younger cohort.  Note this may be the same
        /// as the index passed in if that cohort dies due to senescence.
        /// </returns>
        public int GrowCohort(int        index,
                              ActiveSite site)
        {
            Materialize();
            Debug.Assert(0 <= index && index <= cohortData.Count);
            Debug.Assert(site != null);

            Cohort cohort = new Cohort(species, cohortData[index]);

            if (isDebugEnabled)
                log.DebugFormat("  grow cohort: {0}, {1} yrs, {2} Mg/ha",
                                cohort.Species.Name, cohort.Age, cohort.Treenumber);

            //  Check for senescence
            if (cohort.Age >= species.Longevity) {
                RemoveCohort(index, cohort, site, null);
                return index;
            }

            cohort.IncrementAge();

            //return index + 1;

            if (cohort.Treenumber > 0)
            {
                cohortData[index] = cohort.Data;
                return index + 1;
            }
            else
            {
                RemoveCohort(index, cohort, site, null);
                return index;
            }
        }

        //---------------------------------------------------------------------

        private void RemoveCohort(int        index,
                                  ICohort    cohort,
                                  ActiveSite site,
                                  ExtensionType disturbanceType)
        {
            if (isDebugEnabled)
                log.DebugFormat("  cohort removed: {0}, {1} yrs, {2} Mg/ha ({3})",
                                cohort.Species.Name, cohort.Age, cohort.Treenumber,
                                disturbanceType != null
                                    ? disturbanceType.Name
                                    : cohort.Age >= species.Longevity
                                        ? "senescence"
                                        : cohort.Treenumber == 0
                                            ? "attrition"
                                            : "UNKNOWN");

            cohortData.RemoveAt(index);
            Cohort.Died(this, cohort, site, disturbanceType);
        }

        private void ReduceCohort(//int index,
                                  ICohort cohort,
                                  ActiveSite site,
                                  ExtensionType disturbanceType, float reduction)
        {
            Cohort.PartialMortality(this, cohort, site, disturbanceType, reduction);
        }
        //---------------------------------------------------------------------

        /// <summary>
        /// Updates the IsMaturePresent property.
        /// </summary>
        /// <remarks>
        /// Should be called after all the species' cohorts have grown.
        /// </remarks>
        public void UpdateMaturePresent()
        {
            Materialize();
            isMaturePresent = false;
            for (int i = 0; i < cohortData.Count; i++) {
                if (cohortData[i].Age >= species.Maturity) {
                    isMaturePresent = true;
                    break;
                }
            }
        }
        /// <summary>
        /// Updates the Diameter and Biomass properties.
        /// </summary>
        /// <remarks>
        /// Should be called after all the species' cohorts have grown.
        /// </remarks>
        public void UpdateDiameterAndBiomass(IEcoregion ecoregion)
        {
            Materialize();
            for (int i = 0; i < cohortData.Count; i++)
            {
                //  A diameter already set by DiameterGrowth is kept; otherwise use the age-diameter table.
                float diameter = (DiameterGrowth.Enabled && cohortData[i].Diameter > 0)
                    ? cohortData[i].Diameter
                    : DiameterInputs.Lookup(ecoregion, species, cohortData[i].Age);

                ISpeciesDensity speciesdensity = SpeciesParameters.SpeciesDensity.AllSpecies[species.Index];
                float bioCoef_1 = SpeciesParameters.biomass_util.GetBiomassData(speciesdensity.BiomassClass, 1);
                float bioCoef_2 = SpeciesParameters.biomass_util.GetBiomassData(speciesdensity.BiomassClass, 2);
                double biomass = Math.Exp(bioCoef_1 + (bioCoef_2 * Math.Log(diameter))) * cohortData[i].Treenumber; // Mg/cell
                double biomass_gm2 = biomass * 1000 / (EcoregionData.ModelCore.CellLength * EcoregionData.ModelCore.CellLength);
                int biomass_gm2_int = Math.Max(System.Convert.ToInt32(biomass_gm2), 1);
                CohortData newCohortData = new CohortData(cohortData[i].Age, cohortData[i].Treenumber);
                newCohortData.Biomass = biomass_gm2_int;
                newCohortData.Diameter = diameter;
                cohortData[i] = newCohortData;

            }
        }
        //---------------------------------------------------------------------

        /// <summary>
        /// Computes how much a disturbance damages the cohorts by reducing
        /// their biomass.
        /// </summary>
        /// <returns>
        /// The total of all the cohorts' biomass reductions.
        /// </returns>
        public int MarkCohorts(IDisturbance disturbance)
        {
            Materialize();
            //  Go backwards through list of cohort data, so the removal of an
            //  item doesn't mess up the loop.
            isMaturePresent = false;
            int totalReduction = 0;
            for (int i = cohortData.Count - 1; i >= 0; i--) {
                Cohort cohort = new Cohort(species, cohortData[i]);
                int reduction = disturbance.ReduceOrKillMarkedCohort(cohort);
                //Console.WriteLine("  Reduction: {0}, {1} yrs, {2} Mg/ha, reduction={3}", cohort.Species.Name, cohort.Age, cohort.Biomass, reduction);
                if (reduction > 0) {
                    totalReduction += reduction;
                    if (reduction < cohort.Treenumber) {
                        
                        ReduceCohort(cohort, disturbance.CurrentSite, disturbance.Type, reduction);
                        cohort.ChangeTreenumber(-reduction);
                        cohortData[i] = cohort.Data;
                        //Console.WriteLine("  Partial Reduction: {0}, {1} yrs, {2} Mg/ha", cohort.Species.Name, cohort.Age, cohort.Biomass);
                        
                    }
                    else {
                        RemoveCohort(i, cohort, disturbance.CurrentSite, disturbance.Type);
                        cohort = null;
                    }
                }
                if (cohort != null && cohort.Age >= species.Maturity)
                    isMaturePresent = true;
            }
            return totalReduction;
        }

        //---------------------------------------------------------------------

        private static AgeOnlyCohorts.SpeciesCohortBoolArray isSpeciesCohortDamaged;

        //---------------------------------------------------------------------

        static SpeciesCohorts()
        {
            isSpeciesCohortDamaged = new AgeOnlyCohorts.SpeciesCohortBoolArray();
        }

        //---------------------------------------------------------------------

        /// <summary>
        /// Removes the cohorts that are completed removed by disturbance.
        /// </summary>
        /// <returns>
        /// The total biomass of all the cohorts damaged by the disturbance.
        /// </returns>
        public int MarkCohorts(AgeOnlyCohorts.ISpeciesCohortsDisturbance disturbance)
        {
            Materialize();
            isSpeciesCohortDamaged.SetAllFalse(Count);
            disturbance.MarkCohortsForDeath(this, isSpeciesCohortDamaged);

            //  Go backwards through list of cohort data, so the removal of an
            //  item doesn't mess up the loop.
            isMaturePresent = false;
            int totalReduction = 0;
            for (int i = cohortData.Count - 1; i >= 0; i--) {
                if (isSpeciesCohortDamaged[i]) {
                    Cohort cohort = new Cohort(species, cohortData[i]);
                    totalReduction += cohort.Treenumber;
                    RemoveCohort(i, cohort, disturbance.CurrentSite, disturbance.Type);
                    Cohort.KilledByAgeOnlyDisturbance(this, cohort, disturbance.CurrentSite, disturbance.Type);
                    
                    cohort = null;
                }
                else if (cohortData[i].Age >= species.Maturity)
                    isMaturePresent = true;
            }
            return totalReduction;
        }

        //---------------------------------------------------------------------

        IEnumerator<Landis.Library.DensityCohorts.ICohort> IEnumerable<Landis.Library.DensityCohorts.ICohort>.GetEnumerator()
        {
            //Console.Out.WriteLine("Itor 1");
            if (live != null)
            {
                for (int i = 0; i < live.Count; i++)  // by index: a removal while enumerating does not throw
                    yield return live[i];
                yield break;
            }
            foreach (CohortData data in cohortData)
                yield return new Cohort(species, data);
        }

        //---------------------------------------------------------------------

        IEnumerator IEnumerable.GetEnumerator()
        {
            //Console.Out.WriteLine("Itor 2");
            return ((IEnumerable<ICohort>)this).GetEnumerator();
        }

        //---------------------------------------------------------------------

        IEnumerator<Landis.Library.AgeOnlyCohorts.ICohort> IEnumerable<Landis.Library.AgeOnlyCohorts.ICohort>.GetEnumerator()
        {
            //Console.Out.WriteLine("Itor 3");
            if (live != null)
            {
                for (int i = 0; i < live.Count; i++)  // by index: a removal while enumerating does not throw
                    yield return new Landis.Library.AgeOnlyCohorts.Cohort(species, live[i].Age);
                yield break;
            }
            foreach (CohortData data in cohortData)
                yield return new Landis.Library.AgeOnlyCohorts.Cohort(species, data.Age);
        }

        //---------------------------------------------------------------------

        IEnumerator<Landis.Library.BiomassCohorts.ICohort> IEnumerable<Landis.Library.BiomassCohorts.ICohort>.GetEnumerator()
        {
            //Console.Out.WriteLine("Itor 4");
            if (live != null)
            {
                for (int i = 0; i < live.Count; i++)  // by index: a removal while enumerating does not throw
                    yield return new Landis.Library.BiomassCohorts.Cohort(species, live[i].Age, live[i].Biomass);
                yield break;
            }
            foreach (CohortData data in cohortData)
            {
               // FIXME this is using treenumber instead of biomass
                yield return new Landis.Library.BiomassCohorts.Cohort(species, data.Age, data.Biomass);
            }
        }
    }
}
