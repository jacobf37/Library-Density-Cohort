using Landis.Library.SnagCohorts;
using Landis.SpatialModeling;
using System;
using System.Collections.Generic;

namespace Landis.Library.DensityCohorts
{
    /// <summary>
    /// Jenkins et al. (2003) component ratio coefficients for one biomass
    /// class: ratio = exp(B0 + B1 / dbh), dbh in cm.
    /// </summary>
    public struct ComponentRatioCoefficients
    {
        public double LeafB0, LeafB1;
        public double StemWoodB0, StemWoodB1;
        public double StemBarkB0, StemBarkB1;
    }

    /// <summary>
    /// The biomass equation used for the snags of one
    /// snag species in initial snag communities.
    /// </summary>
    public struct SnagSpeciesBiomass
    {
        public int BiomassClass;
    }

    /// <summary>
    /// Parameters of the dead biomass sub-model.
    /// </summary>
    public class DeadBiomassParameters
    {
        /// <summary>Dying trees with a smaller DBH (cm) go straight to the dead pools instead of becoming snags.</summary>
        public double MinimumSnagDBH;

        /// <summary>Lower DBH limits (cm) of CWD1, CWD2 and CWD3; smaller stems go to FWD.</summary>
        public double[] CWDMinimumDiameters = new double[3];

        /// <summary>First-order decay rates (per year).</summary>
        public double LitterDecayRate, FWDDecayRate, CWDDecayRate;

        /// <summary>By biomass class.  A class with no entry is non-woody: all its dead biomass is litter.</summary>
        public Dictionary<int, ComponentRatioCoefficients> ComponentRatios = new Dictionary<int, ComponentRatioCoefficients>();

        /// <summary>By snag species index.</summary>
        public Dictionary<int, SnagSpeciesBiomass> SnagSpecies = new Dictionary<int, SnagSpeciesBiomass>();

        /// <summary>
        /// Leaf longevity (years) by tree species index.  Null when not
        /// given: live trees then drop no litter.
        /// </summary>
        public Dictionary<int, double> LeafLongevity;

        /// <summary>
        /// Fractions of the dead biomass that fire consumes, by fire
        /// severity (the "Fire.Severity" site variable, 1 and up).  Null when
        /// not given: fire consumes nothing.
        /// </summary>
        public Dictionary<int, FireReduction> FireReductions;
    }

    /// <summary>
    /// The fractions (0 to 1) of each dead biomass pool that a fire of one
    /// severity consumes, as in NECN's fire reduction parameters.
    /// </summary>
    public struct FireReduction
    {
        public double Litter;
        public double FWD;
        public double CWD;
        /// <summary>Of the woody biomass of the snags standing when the fire arrives.</summary>
        public double Snag;
        /// <summary>Of the foliage of the trees the fire kills, before the rest goes to litter.</summary>
        public double KilledFoliage;
    }

    /// <summary>
    /// The dead biomass sub-model: puts the biomass of dying trees into snags
    /// and the litter, FWD and CWD pools, moves fallen snag biomass into the
    /// pools, and decays the pools.  All biomass is g m-2.
    /// </summary>
    public static class DeadBiomass
    {
        /// <summary>Jenkins component ratios are only fitted for DBH of 2.5 cm and more.</summary>
        public const double MinimumRatioDBH = 2.5;

        private static DeadBiomassParameters parameters;

        public static bool Enabled
        {
            get { return parameters != null; }
        }

        public static DeadBiomassParameters Parameters
        {
            get { return parameters; }
        }

        //---------------------------------------------------------------------

        public static void Initialize(DeadBiomassParameters deadBiomassParameters)
        {
            parameters = deadBiomassParameters;
            annualLitterfall = null;
            fireYear = null;
            fireFoliageReduction = null;
            fireSeverity = null;
            fireSeverityLooked = false;
        }

        //---------------------------------------------------------------------
        //  Annual dead pool dynamics

        /// <summary>
        /// One year of dead biomass dynamics at a site: the pools decay for a
        /// year, live trees drop a year of litter at the site's current
        /// litterfall rate, and snags age a year and fall.  Run every year,
        /// so fuels change smoothly between succession timesteps.
        /// </summary>
        public static void AnnualStep(ActiveSite site, SiteSnagCohorts snags, Func<double> uniform)
        {
            if (!Enabled)
                return;
            Decay(site, 1);
            if (LitterfallEnabled)
            {
                double rate = AnnualLitterfall(site);
                double k = parameters.LitterDecayRate;
                SiteVars.LitterFuels[site] += k > 0 ? rate * (1.0 - Math.Exp(-k)) / k : rate;
            }
            if (snags != null)
                AddToPools(site, snags.GrowOneYear(uniform));
        }

        /// <summary>
        /// Sets a site's litterfall rate from its live cohorts now (after
        /// growth, mortality or a disturbance); the annual step uses it until
        /// the next update.
        /// </summary>
        public static void UpdateLitterfallRate(ActiveSite site, SiteCohorts siteCohorts)
        {
            if (!LitterfallEnabled)
                return;
            if (annualLitterfall == null)
                annualLitterfall = EcoregionData.ModelCore.Landscape.NewSiteVar<double>();
            annualLitterfall[site] = LitterfallRate(siteCohorts);
        }

        //---------------------------------------------------------------------
        //  Fire effects

        private static ISiteVar<int> fireYear;
        private static ISiteVar<double> fireFoliageReduction;
        private static ISiteVar<byte> fireSeverity;
        private static bool fireSeverityLooked;

        /// <summary>True when the parameters have a FireReductions table.</summary>
        public static bool FireEffectsEnabled
        {
            get { return Enabled && parameters.FireReductions != null; }
        }

        private static byte FireSeverity(ActiveSite site)
        {
            if (!fireSeverityLooked || fireSeverity == null)
            {
                fireSeverityLooked = true;
                try { fireSeverity = EcoregionData.ModelCore.GetSiteVar<byte>("Fire.Severity"); }
                catch (Exception) { fireSeverity = null; }
            }
            return fireSeverity == null ? (byte)0 : fireSeverity[site];
        }

        /// <summary>
        /// Called when a fire disturbs a site, before it kills any trees.
        /// The first time in a year, reads the site's fire severity and
        /// consumes that severity's fractions of the litter, FWD and CWD
        /// pools and of the standing snags' wood, recording the consumed
        /// biomass in Succession.FlamingConsumption (litter, FWD, killed
        /// foliage) and Succession.SmolderConsumption (CWD, snags).  Later
        /// calls in the same year do nothing.
        /// </summary>
        public static void FireDisturbed(ActiveSite site)
        {
            if (!FireEffectsEnabled)
                return;
            if (fireYear == null)
            {
                fireYear = EcoregionData.ModelCore.Landscape.NewSiteVar<int>();
                fireYear.ActiveSiteValues = int.MinValue;
                fireFoliageReduction = EcoregionData.ModelCore.Landscape.NewSiteVar<double>();
            }
            int year = EcoregionData.ModelCore.CurrentTime;
            if (fireYear[site] == year)
                return;
            fireYear[site] = year;
            SiteVars.FlamingConsumption[site] = 0;
            SiteVars.SmolderConsumption[site] = 0;
            fireFoliageReduction[site] = 0;

            FireReduction r;
            if (!parameters.FireReductions.TryGetValue(FireSeverity(site), out r))
                return;
            fireFoliageReduction[site] = r.KilledFoliage;

            double litter = SiteVars.LitterFuels[site] * r.Litter;
            double fwd = SiteVars.FWDFuels[site] * r.FWD;
            double cwd1 = SiteVars.CWD1Fuels[site] * r.CWD;
            double cwd2 = SiteVars.CWD2Fuels[site] * r.CWD;
            double cwd3 = SiteVars.CWD3Fuels[site] * r.CWD;
            SiteVars.LitterFuels[site] -= litter;
            SiteVars.FWDFuels[site] -= fwd;
            SiteVars.CWD1Fuels[site] -= cwd1;
            SiteVars.CWD2Fuels[site] -= cwd2;
            SiteVars.CWD3Fuels[site] -= cwd3;

            double snag = 0;
            SiteSnagCohorts snags = SiteVars.SnagCohorts == null ? null : SiteVars.SnagCohorts[site] as SiteSnagCohorts;
            if (snags != null)
                snag = snags.ReduceBiomass(r.Snag).Total;

            SiteVars.FlamingConsumption[site] += litter + fwd;
            SiteVars.SmolderConsumption[site] += cwd1 + cwd2 + cwd3 + snag;
        }

        /// <summary>
        /// The fraction of killed trees' foliage that this year's fire at a
        /// site consumes (0 when the site has not burned this year).
        /// </summary>
        public static double FireFoliageReduction(ActiveSite site)
        {
            if (fireYear == null || fireYear[site] != EcoregionData.ModelCore.CurrentTime)
                return 0;
            return fireFoliageReduction[site];
        }

        //---------------------------------------------------------------------

        private static ISiteVar<double> annualLitterfall;

        /// <summary>True when leaf longevities were given, so live trees drop litter.</summary>
        public static bool LitterfallEnabled
        {
            get { return Enabled && parameters.LeafLongevity != null; }
        }

        /// <summary>
        /// A site's foliage litterfall rate from live trees (g m-2 yr-1)
        /// in the last timestep: the mean of the rates before and after
        /// growth.
        /// </summary>
        public static double AnnualLitterfall(ActiveSite site)
        {
            return annualLitterfall == null ? 0 : annualLitterfall[site];
        }

        /// <summary>
        /// The foliage biomass of a site's live cohorts divided by each
        /// species' leaf longevity: the litterfall rate (g m-2 yr-1).
        /// Foliage is the Jenkins leaf ratio of each cohort's aboveground
        /// biomass; non-woody species are all foliage.
        /// </summary>
        public static double LitterfallRate(SiteCohorts siteCohorts)
        {
            if (!LitterfallEnabled || siteCohorts == null)
                return 0;

            double cellArea = Math.Pow(EcoregionData.ModelCore.CellLength, 2);
            double rate = 0;
            foreach (Cohort cohort in siteCohorts.AllCohorts)
            {
                if (cohort.Treenumber <= 0)
                    continue;
                ISpeciesDensity species = SpeciesParameters.SpeciesDensity.AllSpecies[cohort.Species.Index];
                double leafB, stemB, branchB;
                Partition(species.BiomassClass, cohort.Diameter, cohort.Treenumber, cellArea,
                          out leafB, out stemB, out branchB);
                rate += leafB / parameters.LeafLongevity[cohort.Species.Index];
            }
            return rate;
        }

        /// <summary>
        /// Adds a timestep's litterfall to the litter pool.  The rate goes
        /// at the mean of rateBefore and rateAfter, falling continuously
        /// through the timestep, and what falls decays at the litter decay
        /// rate until the end of the timestep (call after Decay).
        /// </summary>
        public static void AddLitterfall(ActiveSite site, double rateBefore, double rateAfter, int years)
        {
            if (!LitterfallEnabled || years <= 0)
                return;

            if (annualLitterfall == null)
                annualLitterfall = EcoregionData.ModelCore.Landscape.NewSiteVar<double>();
            double rate = (rateBefore + rateAfter) / 2.0;
            annualLitterfall[site] = rate;

            double k = parameters.LitterDecayRate;
            double remaining = k > 0 ? rate * (1.0 - Math.Exp(-k * years)) / k : rate * years;
            SiteVars.LitterFuels[site] += remaining;
        }

        //---------------------------------------------------------------------

        /// <summary>
        /// Splits the aboveground biomass of some trees into foliage, stem
        /// (wood and bark) and branch/top biomass (g m-2 of the site).
        /// </summary>
        /// <returns>False if the biomass class is non-woody (all biomass is foliage).</returns>
        public static bool Partition(int biomassClass, double dbh, double trees,
                                     double cellArea,
                                     out double leafB, out double stemB, out double branchB)
        {
            leafB = stemB = branchB = 0;
            if (trees <= 0 || dbh <= 0)
                return true;

            //  Jenkins total aboveground biomass: kg per tree.
            double b0 = SpeciesParameters.biomass_util.GetBiomassData(biomassClass, 1);
            double b1 = SpeciesParameters.biomass_util.GetBiomassData(biomassClass, 2);
            double agbKg = Math.Exp(b0 + b1 * Math.Log(dbh));
            double agb = agbKg * 1000.0 * trees / cellArea;

            ComponentRatioCoefficients r;
            if (!parameters.ComponentRatios.TryGetValue(biomassClass, out r))
            {
                leafB = agb;
                return false;
            }

            double d = Math.Max(dbh, MinimumRatioDBH);
            double leaf = Math.Exp(r.LeafB0 + r.LeafB1 / d);
            double wood = Math.Exp(r.StemWoodB0 + r.StemWoodB1 / d);
            double bark = Math.Exp(r.StemBarkB0 + r.StemBarkB1 / d);
            double sum = leaf + wood + bark;
            if (sum > 1.0)
            {
                leaf /= sum;
                wood /= sum;
                bark /= sum;
                sum = 1.0;
            }

            leafB = agb * leaf;
            stemB = agb * (wood + bark);
            branchB = agb * (1.0 - sum);
            return true;
        }

        //---------------------------------------------------------------------

        /// <summary>
        /// Says which dead wood pools stem and branch biomass go to: branches
        /// to FWD, the whole stem to the pool for its DBH.
        /// </summary>
        public static SnagBiomass WoodyPools(double stemB, double branchB, double dbh)
        {
            double[] cwdMin = parameters.CWDMinimumDiameters;
            SnagBiomass pools = new SnagBiomass(branchB, 0, 0, 0);
            if (dbh < cwdMin[0])
                pools.FWD += stemB;
            else if (dbh < cwdMin[1])
                pools.CWD1 = stemB;
            else if (dbh < cwdMin[2])
                pools.CWD2 = stemB;
            else
                pools.CWD3 = stemB;
            return pools;
        }

        //---------------------------------------------------------------------

        /// <summary>
        /// Handles trees of a cohort that die of competition or old age.
        /// Their foliage biomass goes to litter.  Trees smaller than
        /// MinimumSnagDBH, and non-woody species, go straight to the pools;
        /// the rest become snags carrying their stem and branch biomass.
        /// Without dead biomass parameters, only snags are added, as before.
        /// foliageConsumed is the fraction of the foliage a fire burns (it does not reach litter).
        /// </summary>
        public static void TreesDied(ActiveSite site, ICohort cohort, int deadTrees, double foliageConsumed = 0)
        {
            if (deadTrees <= 0)
                return;

            ISpeciesDensity species = SpeciesParameters.SpeciesDensity.AllSpecies[cohort.Species.Index];
            int diameterClass = SiteDynamics.SnagDiameter(cohort.Diameter);

            if (!Enabled)
            {
                SiteVars.SnagCohorts[site].AddNewCohort(species.SnagType, 0, diameterClass, deadTrees);
                return;
            }

            double cellArea = Math.Pow(EcoregionData.ModelCore.CellLength, 2);
            double leafB, stemB, branchB;
            bool woody = Partition(species.BiomassClass, cohort.Diameter, deadTrees, cellArea,
                                   out leafB, out stemB, out branchB);

            if (foliageConsumed > 0)
            {
                double burned = leafB * Math.Min(foliageConsumed, 1.0);
                leafB -= burned;
                SiteVars.FlamingConsumption[site] += burned;
            }
            SiteVars.LitterFuels[site] += leafB;
            SnagBiomass woodyB = WoodyPools(stemB, branchB, cohort.Diameter);

            if (!woody || cohort.Diameter < parameters.MinimumSnagDBH || species.SnagType < 1)
                AddToPools(site, woodyB);
            else
                SiteVars.SnagCohorts[site].AddNewCohort(species.SnagType, 0, diameterClass, deadTrees, woodyB);
        }

        //---------------------------------------------------------------------

        /// <summary>
        /// Leaves harvest slash on a site: a fraction of the foliage (to litter) and of the
        /// branch and top biomass (to FWD) of trees cut from a cohort. The stems leave the
        /// site. Does nothing without dead biomass parameters.
        /// </summary>
        /// <returns>The slash biomass added (g m-2).</returns>
        public static double AddHarvestSlash(ActiveSite site, ICohort cohort, int cutTrees, double fraction)
        {
            if (!Enabled || cutTrees <= 0 || fraction <= 0)
                return 0;
            fraction = Math.Min(fraction, 1.0);

            ISpeciesDensity species = SpeciesParameters.SpeciesDensity.AllSpecies[cohort.Species.Index];
            double cellArea = Math.Pow(EcoregionData.ModelCore.CellLength, 2);
            double leafB, stemB, branchB;
            Partition(species.BiomassClass, cohort.Diameter, cutTrees, cellArea,
                      out leafB, out stemB, out branchB);

            double leafSlash = leafB * fraction;
            double branchSlash = branchB * fraction;
            SiteVars.LitterFuels[site] += leafSlash;
            SiteVars.FWDFuels[site] += branchSlash;
            return leafSlash + branchSlash;
        }

        //---------------------------------------------------------------------

        /// <summary>
        /// The woody biomass (g m-2) of one initial snag of a snag species
        /// and diameter (cm).  Its foliage is taken to have fallen already.
        /// </summary>
        public static SnagBiomass InitialSnagBiomass(ISnagSpecies snagSpecies, double diameter)
        {
            if (!Enabled)
                return SnagBiomass.Zero;

            SnagSpeciesBiomass sb = parameters.SnagSpecies[snagSpecies.Index];
            double cellArea = Math.Pow(EcoregionData.ModelCore.CellLength, 2);
            double leafB, stemB, branchB;
            Partition(sb.BiomassClass, diameter, 1, cellArea, out leafB, out stemB, out branchB);
            return WoodyPools(stemB, branchB, diameter);
        }

        //---------------------------------------------------------------------

        /// <summary>
        /// Adds woody biomass (from fallen snags or small dead trees) to the
        /// FWD and CWD pools.
        /// </summary>
        public static void AddToPools(ActiveSite site, SnagBiomass biomass)
        {
            SiteVars.FWDFuels[site] += biomass.FWD;
            SiteVars.CWD1Fuels[site] += biomass.CWD1;
            SiteVars.CWD2Fuels[site] += biomass.CWD2;
            SiteVars.CWD3Fuels[site] += biomass.CWD3;
        }

        //---------------------------------------------------------------------

        /// <summary>Sets a site's pools (initial dead biomass).</summary>
        public static void SetPools(ActiveSite site, DeadBiomassPools pools)
        {
            SiteVars.LitterFuels[site] = pools.Litter;
            SiteVars.FWDFuels[site] = pools.FWD;
            SiteVars.CWD1Fuels[site] = pools.CWD1;
            SiteVars.CWD2Fuels[site] = pools.CWD2;
            SiteVars.CWD3Fuels[site] = pools.CWD3;
        }

        /// <summary>Gets a site's pools.</summary>
        public static DeadBiomassPools GetPools(ActiveSite site)
        {
            return new DeadBiomassPools
            {
                Litter = SiteVars.LitterFuels[site],
                FWD = SiteVars.FWDFuels[site],
                CWD1 = SiteVars.CWD1Fuels[site],
                CWD2 = SiteVars.CWD2Fuels[site],
                CWD3 = SiteVars.CWD3Fuels[site]
            };
        }

        //---------------------------------------------------------------------

        /// <summary>
        /// Decays the litter, FWD and CWD pools for a number of years with
        /// first-order decay.  Decayed biomass leaves the model.
        /// </summary>
        public static void Decay(ActiveSite site, int years)
        {
            if (!Enabled || years <= 0)
                return;

            SiteVars.LitterFuels[site] *= Math.Exp(-parameters.LitterDecayRate * years);
            SiteVars.FWDFuels[site] *= Math.Exp(-parameters.FWDDecayRate * years);
            double cwdFactor = Math.Exp(-parameters.CWDDecayRate * years);
            SiteVars.CWD1Fuels[site] *= cwdFactor;
            SiteVars.CWD2Fuels[site] *= cwdFactor;
            SiteVars.CWD3Fuels[site] *= cwdFactor;
        }
    }
}
