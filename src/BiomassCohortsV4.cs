extern alias BCv4;

using System;
using System.Collections;
using System.Collections.Generic;
using Landis.Core;
using Landis.SpatialModeling;
using V4 = BCv4::Landis.Library.BiomassCohorts;

namespace Landis.Library.DensityCohorts
{
    //  Lets extensions built against either Biomass Cohort library read and disturb density
    //  cohorts. Density cohorts implement BiomassCohorts-v3 directly; extensions built against
    //  BiomassCohorts-v4 (Output Biomass v3, newer Biomass Harvest builds, ...) get the
    //  adapters below. Both are served by one site variable, "Succession.BiomassCohorts"
    //  (BiomassCohortsSiteVar), because the core casts a registered site variable to the
    //  ISiteVar<T> the caller asks for.
    //
    //  Biomass here is the density cohort's allometric biomass (g/m2). A biomass reduction
    //  becomes a proportional reduction in the cohort's number of trees.

    /// <summary>A density cohort seen as a BiomassCohorts-v4 cohort.</summary>
    public class BiomassCohortV4 : V4.ICohort
    {
        private readonly Cohort cohort;

        public BiomassCohortV4(Cohort cohort)
        {
            this.cohort = cohort;
        }

        /// <summary>The density cohort behind this view.</summary>
        public Cohort DensityCohort { get { return cohort; } }

        public ISpecies Species { get { return cohort.Species; } }
        public ushort Age { get { return cohort.Age; } }
        public int Biomass { get { return cohort.Biomass; } }

        /// <summary>Density cohorts do not track ANPP; always 0.</summary>
        public int ANPP { get { return 0; } }

        public int ComputeNonWoodyBiomass(ActiveSite site)
        {
            return cohort.ComputeNonWoodyBiomass(site);
        }

        public void ChangeANPP(int anpp) { }

        /// <summary>
        /// Changes biomass by changing the number of trees in proportion (a cohort's biomass
        /// is its trees times the biomass of one tree of its diameter). Diameter is unchanged.
        /// </summary>
        public void ChangeBiomass(int delta)
        {
            int biomass = cohort.Biomass;
            if (delta == 0 || biomass <= 0 || cohort.Treenumber <= 0)
                return;
            int trees = (int)Math.Round(cohort.Treenumber * (double)delta / biomass);
            if (trees != 0)
                cohort.ChangeTreenumber(trees);
        }
    }

    //-------------------------------------------------------------------------

    /// <summary>A species' density cohorts at a site seen as BiomassCohorts-v4 cohorts.</summary>
    public class BiomassSpeciesCohortsV4 : V4.ISpeciesCohorts
    {
        private readonly ISpecies species;
        private readonly List<Cohort> cohorts;

        internal BiomassSpeciesCohortsV4(ISpecies species, List<Cohort> cohorts)
        {
            this.species = species;
            this.cohorts = cohorts;
        }

        public int Count { get { return cohorts.Count; } }
        public ISpecies Species { get { return species; } }

        public bool IsMaturePresent
        {
            get
            {
                foreach (Cohort c in cohorts)
                    if (c.Age >= species.Maturity)
                        return true;
                return false;
            }
        }

        public IEnumerator<V4.ICohort> GetEnumerator()
        {
            for (int i = 0; i < cohorts.Count; i++)  // by index: a removal while enumerating does not throw
                yield return new BiomassCohortV4(cohorts[i]);
        }

        IEnumerator IEnumerable.GetEnumerator()
        {
            return GetEnumerator();
        }
    }

    //-------------------------------------------------------------------------

    /// <summary>A site's density cohorts seen as BiomassCohorts-v4 site cohorts.</summary>
    public class BiomassSiteCohortsV4 : V4.ISiteCohorts
    {
        private readonly SiteCohorts siteCohorts;

        public BiomassSiteCohortsV4(SiteCohorts siteCohorts)
        {
            this.siteCohorts = siteCohorts;
        }

        /// <summary>The density site cohorts behind this view.</summary>
        public SiteCohorts DensitySiteCohorts { get { return siteCohorts; } }

        public V4.ISpeciesCohorts this[ISpecies species]
        {
            get
            {
                List<Cohort> list = siteCohorts.CohortList(species);
                return list == null ? null : new BiomassSpeciesCohortsV4(species, list);
            }
        }

        public bool IsMaturePresent(ISpecies species)
        {
            return siteCohorts.IsMaturePresent(species);
        }

        public int ReduceOrKillBiomassCohorts(V4.IDisturbance disturbance)
        {
            return siteCohorts.ReduceOrKillBiomassCohorts(new V4DisturbanceAsV3(disturbance));
        }

        public IEnumerator<V4.ISpeciesCohorts> GetEnumerator()
        {
            foreach (ISpecies species in new List<ISpecies>(siteCohorts.SpeciesWithCohorts))
            {
                List<Cohort> list = siteCohorts.CohortList(species);
                if (list != null)
                    yield return new BiomassSpeciesCohortsV4(species, list);
            }
        }

        IEnumerator IEnumerable.GetEnumerator()
        {
            return GetEnumerator();
        }

        //  A v4 disturbance handed density cohorts through the v3 path, which turns biomass
        //  reductions into tree reductions and records the kills.
        private class V4DisturbanceAsV3 : Landis.Library.BiomassCohorts.IDisturbance
        {
            private readonly V4.IDisturbance disturbance;

            public V4DisturbanceAsV3(V4.IDisturbance disturbance)
            {
                this.disturbance = disturbance;
            }

            public ExtensionType Type { get { return disturbance.Type; } }
            public ActiveSite CurrentSite { get { return disturbance.CurrentSite; } }

            public int ReduceOrKillMarkedCohort(Landis.Library.BiomassCohorts.ICohort cohort)
            {
                return disturbance.ReduceOrKillMarkedCohort(new BiomassCohortV4((Cohort)cohort));
            }
        }
    }
    //-------------------------------------------------------------------------

    /// <summary>
    /// The BiomassCohorts-v4 half of the "Succession.BiomassCohorts" site variable. It is a
    /// separate base class because the two Biomass Cohort libraries use the same type names,
    /// and C# cannot hold explicit implementations of both in one class.
    /// </summary>
    public abstract class BiomassCohortsSiteVarV4
        : ISiteVar<V4.ISiteCohorts>
    {
        protected readonly ISiteVar<ISiteCohorts> densityCohorts;
        private readonly ISiteVar<V4.ISiteCohorts> v4Views;

        protected BiomassCohortsSiteVarV4(ISiteVar<ISiteCohorts> densityCohorts)
        {
            this.densityCohorts = densityCohorts;
            v4Views = densityCohorts.Landscape.NewSiteVar<V4.ISiteCohorts>();
        }

        private V4.ISiteCohorts V4View(Site site)
        {
            SiteCohorts current = densityCohorts[site] as SiteCohorts;
            if (current == null)
                return null;
            BiomassSiteCohortsV4 view = v4Views[site] as BiomassSiteCohortsV4;
            if (view == null || view.DensitySiteCohorts != current)
            {
                view = new BiomassSiteCohortsV4(current);
                v4Views[site] = view;
            }
            return view;
        }

        public Type DataType { get { return typeof(Landis.Library.BiomassCohorts.ISiteCohorts); } }
        public InactiveSiteMode Mode { get { return densityCohorts.Mode; } }
        public ILandscape Landscape { get { return densityCohorts.Landscape; } }

        V4.ISiteCohorts ISiteVar<V4.ISiteCohorts>.this[Site site]
        {
            get { return V4View(site); }
            set { throw ReadOnly(); }
        }
        V4.ISiteCohorts ISiteVar<V4.ISiteCohorts>.ActiveSiteValues { set { throw ReadOnly(); } }
        V4.ISiteCohorts ISiteVar<V4.ISiteCohorts>.InactiveSiteValues { set { throw ReadOnly(); } }
        V4.ISiteCohorts ISiteVar<V4.ISiteCohorts>.SiteValues { set { throw ReadOnly(); } }

        protected static InvalidOperationException ReadOnly()
        {
            return new InvalidOperationException("Succession.BiomassCohorts is read-only with Density Succession; change cohorts through disturbances.");
        }
    }

    //-------------------------------------------------------------------------

    /// <summary>
    /// The "Succession.BiomassCohorts" site variable: one object that answers as an
    /// ISiteVar of BiomassCohorts-v3 site cohorts (the density SiteCohorts themselves) and,
    /// through its base class, of BiomassCohorts-v4 site cohorts (BiomassSiteCohortsV4 views),
    /// backed by the density cohorts site variable. Read-only: extensions change cohorts
    /// through disturbances.
    /// </summary>
    public class BiomassCohortsSiteVar
        : BiomassCohortsSiteVarV4,
          ISiteVar<Landis.Library.BiomassCohorts.ISiteCohorts>
    {
        public BiomassCohortsSiteVar(ISiteVar<ISiteCohorts> densityCohorts)
            : base(densityCohorts)
        {
        }

        Landis.Library.BiomassCohorts.ISiteCohorts ISiteVar<Landis.Library.BiomassCohorts.ISiteCohorts>.this[Site site]
        {
            get { return densityCohorts[site] as Landis.Library.BiomassCohorts.ISiteCohorts; }
            set { throw ReadOnly(); }
        }
        Landis.Library.BiomassCohorts.ISiteCohorts ISiteVar<Landis.Library.BiomassCohorts.ISiteCohorts>.ActiveSiteValues { set { throw ReadOnly(); } }
        Landis.Library.BiomassCohorts.ISiteCohorts ISiteVar<Landis.Library.BiomassCohorts.ISiteCohorts>.InactiveSiteValues { set { throw ReadOnly(); } }
        Landis.Library.BiomassCohorts.ISiteCohorts ISiteVar<Landis.Library.BiomassCohorts.ISiteCohorts>.SiteValues { set { throw ReadOnly(); } }
    }
}
