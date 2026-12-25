using System;
using System.Collections;
using System.Collections.Generic;
using System.Dynamic;
using Landis.Core;
using Landis.SpatialModeling;
using UC = Landis.Library.UniversalCohorts;

namespace Landis.Library.DensityCohorts
{
    //  LANDIS-II v8: other extensions read and disturb cohorts through the Universal Cohort
    //  library (v2), from the "Succession.UniversalCohorts" site variable. Density cohorts are
    //  served to them through the views below, which read and change the site's own density
    //  cohorts (no copies).
    //
    //  A view cohort's Biomass is the density cohort's allometric biomass (g/m2). Its
    //  additional parameters are TreeNumber (trees per cell) and Diameter (cm), so extensions
    //  that know about density cohorts can read them. A disturbance's biomass reduction (a
    //  fraction, in v8) becomes the same fraction of the cohort's trees.

    /// <summary>A density cohort seen as a Universal cohort.</summary>
    public class UniversalCohortView : UC.ICohort
    {
        public const string TreeNumberParameter = "TreeNumber";
        public const string DiameterParameter = "Diameter";

        private readonly Cohort cohort;

        public UniversalCohortView(Cohort cohort)
        {
            this.cohort = cohort;
        }

        /// <summary>The density cohort behind this view.</summary>
        public Cohort DensityCohort { get { return cohort; } }

        public ISpecies Species { get { return cohort.Species; } }

        /// <summary>
        /// Age and biomass (g/m2) of the density cohort, ANPP 0 (density cohorts do not track
        /// it), and the additional parameters TreeNumber and Diameter (cm). Built on each call.
        /// </summary>
        public UC.CohortData Data
        {
            get
            {
                ExpandoObject parameters = new ExpandoObject();
                IDictionary<string, object> p = parameters;
                p[TreeNumberParameter] = cohort.Treenumber;
                p[DiameterParameter] = cohort.Diameter;
                return new UC.CohortData(cohort.Age, cohort.Biomass, 0.0, parameters);
            }
        }

        public int ComputeNonWoodyBiomass(ActiveSite site)
        {
            return cohort.ComputeNonWoodyBiomass(site);
        }

        /// <summary>Density Succession ages its cohorts; ignored here.</summary>
        public void IncrementAge() { }

        /// <summary>Density cohorts do not track ANPP; ignored.</summary>
        public void ChangeANPP(double anpp) { }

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

        /// <summary>Adds a TreeNumber change, if given; other parameters are ignored.</summary>
        public void ChangeParameters(ExpandoObject additionalParams)
        {
            if (additionalParams == null)
                return;
            IDictionary<string, object> p = additionalParams;
            object trees;
            if (p.TryGetValue(TreeNumberParameter, out trees) && trees != null)
            {
                int delta = (int)Math.Round(Convert.ToDouble(trees));
                if (delta != 0)
                    cohort.ChangeTreenumber(delta);
            }
        }
    }

    //-------------------------------------------------------------------------

    /// <summary>A species' density cohorts at a site seen as Universal cohorts.</summary>
    public class UniversalSpeciesCohortsView : UC.ISpeciesCohorts
    {
        private readonly ISpecies species;
        private readonly List<Cohort> cohorts;

        internal UniversalSpeciesCohortsView(ISpecies species, List<Cohort> cohorts)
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

        public IEnumerator<UC.ICohort> GetEnumerator()
        {
            for (int i = 0; i < cohorts.Count; i++)  // by index: a removal while enumerating does not throw
                yield return new UniversalCohortView(cohorts[i]);
        }

        IEnumerator IEnumerable.GetEnumerator()
        {
            return GetEnumerator();
        }
    }

    //-------------------------------------------------------------------------

    /// <summary>
    /// A site's density cohorts seen as Universal site cohorts. It derives from the Universal
    /// SiteCohorts class (v2 made its members virtual) because extensions such as the harvest
    /// libraries ask the core for ISiteVar&lt;SiteCohorts&gt;. Its own (base) cohort list stays
    /// empty; every member reads or changes the density cohorts.
    /// </summary>
    public class UniversalSiteCohortsView : UC.SiteCohorts
    {
        private readonly SiteCohorts siteCohorts;

        public UniversalSiteCohortsView(SiteCohorts siteCohorts)
        {
            this.siteCohorts = siteCohorts;
        }

        /// <summary>The density site cohorts behind this view.</summary>
        public SiteCohorts DensitySiteCohorts { get { return siteCohorts; } }

        public override UC.ISpeciesCohorts this[ISpecies species]
        {
            get
            {
                List<Cohort> list = siteCohorts.CohortList(species);
                return list == null ? null : new UniversalSpeciesCohortsView(species, list);
            }
        }

        public override bool IsMaturePresent(ISpecies species)
        {
            return siteCohorts.IsMaturePresent(species);
        }

        public override void ReduceOrKillCohorts(UC.IDisturbance disturbance)
        {
            siteCohorts.ReduceOrKillUniversal(disturbance);
        }

        //  The base raises SiteCohorts.DisturbanceEvent and then calls ReduceOrKillCohorts,
        //  which is overridden above.
        public override void RemoveMarkedCohorts(UC.ICohortDisturbance disturbance)
        {
            base.RemoveMarkedCohorts(disturbance);
        }

        //  The base raises SiteCohorts.DisturbanceEvent (its own cohort list is empty).
        public override void RemoveMarkedCohorts(UC.ISpeciesCohortsDisturbance disturbance)
        {
            base.RemoveMarkedCohorts(disturbance);
            siteCohorts.RemoveMarkedUniversal(disturbance);
        }

        public override void AddNewCohort(ISpecies species, ushort age, int initialBiomass, ExpandoObject additionalParameters)
        {
            siteCohorts.AddUniversalCohort(species, age, additionalParameters);
        }

        public override void AddNewCohort(ISpecies species, ushort age, int initialBiomass, double initialANPP, ExpandoObject additionalParameters)
        {
            siteCohorts.AddUniversalCohort(species, age, additionalParameters);
        }

        public override IEnumerator<UC.ISpeciesCohorts> GetEnumerator()
        {
            foreach (ISpecies species in new List<ISpecies>(siteCohorts.SpeciesWithCohorts))
            {
                List<Cohort> list = siteCohorts.CohortList(species);
                if (list != null)
                    yield return new UniversalSpeciesCohortsView(species, list);
            }
        }
    }

    //-------------------------------------------------------------------------

    /// <summary>
    /// The "Succession.UniversalCohorts" site variable: answers as an ISiteVar of Universal
    /// SiteCohorts and of ISiteCohorts (extensions ask for either), with views of the density
    /// cohorts site variable. Read-only: extensions change cohorts through disturbances.
    /// </summary>
    public class UniversalCohortsSiteVar
        : ISiteVar<UC.SiteCohorts>,
          ISiteVar<UC.ISiteCohorts>
    {
        private readonly ISiteVar<SiteCohorts> densityCohorts;
        private readonly ISiteVar<UniversalSiteCohortsView> views;

        public UniversalCohortsSiteVar(ISiteVar<SiteCohorts> densityCohorts)
        {
            this.densityCohorts = densityCohorts;
            views = densityCohorts.Landscape.NewSiteVar<UniversalSiteCohortsView>();
        }

        private UniversalSiteCohortsView View(Site site)
        {
            SiteCohorts current = densityCohorts[site];
            if (current == null)
                return null;
            UniversalSiteCohortsView view = views[site];
            if (view == null || view.DensitySiteCohorts != current)
            {
                view = new UniversalSiteCohortsView(current);
                views[site] = view;
            }
            return view;
        }

        public Type DataType { get { return typeof(UC.SiteCohorts); } }
        public InactiveSiteMode Mode { get { return densityCohorts.Mode; } }
        public ILandscape Landscape { get { return densityCohorts.Landscape; } }

        UC.SiteCohorts ISiteVar<UC.SiteCohorts>.this[Site site]
        {
            get { return View(site); }
            set { throw ReadOnly(); }
        }
        UC.SiteCohorts ISiteVar<UC.SiteCohorts>.ActiveSiteValues { set { throw ReadOnly(); } }
        UC.SiteCohorts ISiteVar<UC.SiteCohorts>.InactiveSiteValues { set { throw ReadOnly(); } }
        UC.SiteCohorts ISiteVar<UC.SiteCohorts>.SiteValues { set { throw ReadOnly(); } }

        UC.ISiteCohorts ISiteVar<UC.ISiteCohorts>.this[Site site]
        {
            get { return View(site); }
            set { throw ReadOnly(); }
        }
        UC.ISiteCohorts ISiteVar<UC.ISiteCohorts>.ActiveSiteValues { set { throw ReadOnly(); } }
        UC.ISiteCohorts ISiteVar<UC.ISiteCohorts>.InactiveSiteValues { set { throw ReadOnly(); } }
        UC.ISiteCohorts ISiteVar<UC.ISiteCohorts>.SiteValues { set { throw ReadOnly(); } }

        private static InvalidOperationException ReadOnly()
        {
            return new InvalidOperationException("Succession.UniversalCohorts is read-only with Density Succession; change cohorts through disturbances.");
        }
    }

    //-------------------------------------------------------------------------

    public partial class SiteCohorts
    {
        /// <summary>
        /// A Universal (v8) disturbance: each cohort's biomass reduction is a fraction, applied
        /// to the cohort's trees. Kills are recorded as for density disturbances.
        /// </summary>
        internal void ReduceOrKillUniversal(UC.IDisturbance disturbance)
        {
            FireDisturbed(disturbance.Type);
            double basalAreaBefore = Seedlings == null ? 0 : BasalAreaPerHa();
            List<Cohort> toRemove = new List<Cohort>();
            foreach (ISpecies species in new List<ISpecies>(cohorts.Keys))
            {
                List<Cohort> list = cohorts[species];
                for (int c = 0; c < list.Count; c++)
                {
                    Cohort cohort = list[c];
                    UniversalCohortView view = new UniversalCohortView(cohort);
                    double fraction = disturbance.ReduceOrKillMarkedCohort(view);
                    if (!(fraction > 0.0))
                        continue;
                    fraction = Math.Min(fraction, 1.0);
                    int trees = (int)Math.Round(cohort.Treenumber * fraction);
                    if (fraction >= 1.0 || trees >= cohort.Treenumber)
                    {
                        DisturbanceKilled(cohort, cohort.Treenumber, disturbance.Type);
                        toRemove.Add(cohort);
                    }
                    else if (trees > 0)
                    {
                        DisturbanceKilled(cohort, trees, disturbance.Type);
                        UC.Cohort.CohortMortality(this, view, Site, disturbance.Type, (double)trees / cohort.Treenumber);
                        cohort.ChangeTreenumber(-trees);
                    }
                }
            }
            foreach (Cohort cohort in toRemove)
                RemoveCohort(cohort, disturbance.Type);
            DisturbSeedlings(disturbance.Type, basalAreaBefore,
                             probe => disturbance.ReduceOrKillMarkedCohort(new UniversalCohortView(probe)));
        }

        /// <summary>
        /// A Universal (v8) species-cohorts disturbance (for example a harvest's whole-cohort
        /// cutter): it marks cohorts by index in each species' view, then the marked cohorts die.
        /// </summary>
        internal void RemoveMarkedUniversal(UC.ISpeciesCohortsDisturbance disturbance)
        {
            FireDisturbed(disturbance.Type);
            double basalAreaBefore = Seedlings == null ? 0 : BasalAreaPerHa();
            List<Cohort> toRemove = new List<Cohort>();
            UC.SpeciesCohortBoolArray isDamaged = new UC.SpeciesCohortBoolArray();
            foreach (ISpecies species in new List<ISpecies>(cohorts.Keys))
            {
                List<Cohort> list = cohorts[species];
                isDamaged.SetAllFalse(list.Count);
                disturbance.MarkCohortsForDeath(new UniversalSpeciesCohortsView(species, list), isDamaged);
                for (int c = 0; c < isDamaged.Count && c < list.Count; c++)
                    if (isDamaged[c])
                        toRemove.Add(list[c]);
            }
            foreach (Cohort cohort in toRemove)
            {
                DisturbanceKilled(cohort, cohort.Treenumber, disturbance.Type);
                UC.Cohort.KilledByAgeOnlyDisturbance(disturbance, new UniversalCohortView(cohort), disturbance.CurrentSite, disturbance.Type);
                RemoveCohort(cohort, disturbance.Type);
            }
            DisturbSeedlings(disturbance.Type, basalAreaBefore, probe =>
            {
                UC.SpeciesCohortBoolArray killed = new UC.SpeciesCohortBoolArray();
                killed.SetAllFalse(1);
                disturbance.MarkCohortsForDeath(new UniversalSpeciesCohortsView(probe.Species, new List<Cohort> { probe }), killed);
                return killed[0] ? 1.0 : 0.0;
            });
        }

        /// <summary>
        /// A cohort added by another extension through the Universal interface. Density cohorts
        /// need a number of trees: the TreeNumber additional parameter. Without one, nothing is added.
        /// </summary>
        internal void AddUniversalCohort(ISpecies species, ushort age, ExpandoObject additionalParameters)
        {
            if (additionalParameters == null)
                return;
            IDictionary<string, object> p = additionalParameters;
            object treesValue;
            if (!p.TryGetValue(UniversalCohortView.TreeNumberParameter, out treesValue) || treesValue == null)
                return;
            int trees = (int)Math.Round(Convert.ToDouble(treesValue));
            if (trees <= 0)
                return;
            Cohort cohort = new Cohort(species, Math.Max(age, (ushort)1), trees, null, (ushort)0, Ecoregion);
            object diameterValue;
            if (DiameterGrowth.Enabled && p.TryGetValue(UniversalCohortView.DiameterParameter, out diameterValue) && diameterValue != null)
            {
                float diameter = (float)Convert.ToDouble(diameterValue);
                if (diameter > 0)
                    cohort.SetDiameter(diameter);
            }
            if (SeedlingCohorts.Enabled && cohort.Diameter < SeedlingCohorts.SaplingDbhCm)
                AddSeedlings(species, trees, SeedlingStage.Established);
            else
                AddNewCohort(cohort);
        }
    }
}
