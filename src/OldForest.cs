//  Old forest class and score of a stand, from its current cohorts, snags and down wood. Density
//  Harvest ranks stands with it and Density Output maps it, so both use the same numbers.
//  Nothing in the succession itself uses it.

using Landis.Core;
using Landis.Library.SnagCohorts;
using Landis.SpatialModeling;
using System;
using System.Collections.Generic;

namespace Landis.Library.DensityCohorts
{
    /// <summary>Does a stand reach the old forest minimums of its forest type?</summary>
    public enum OldForestClass
    {
        None = 0,    // no trees, or no old forest type fits
        Below = 1,   // below the large tree minimum, the age minimum or both
        Meets = 2
    }

    /// <summary>Which age the age minimum is compared with.</summary>
    public enum OldForestAge { Oldest, Mean, None }

    /// <summary>The parts of the old forest score.</summary>
    public enum OldForestPart { LargeTrees, DiameterDiversity, LargeSnags, LargeDownWood, CanopyLayers }

    //-------------------------------------------------------------------------

    /// <summary>The minimums of one forest type on one kind of site.</summary>
    public struct OldForestMinimum
    {
        public double TreesPerHectare;
        public double Diameter;   // cm
        public double Age;        // years
    }

    /// <summary>One line of the OldForestTypes table.</summary>
    public class OldForestType
    {
        public string Name;
        /// <summary>The species must hold more than this share (0-1) of the basal area.</summary>
        public double MinimumShare;
        public OldForestMinimum Productive;
        public OldForestMinimum Low;
        /// <summary>By species index: does the species count toward the type?</summary>
        public bool[] Species;
    }

    /// <summary>
    /// Height and crown width of one species. Equations and units (inches, feet) are those of FVS:
    /// height = 4.5 + P2 exp(-P3 DBH^P4), a straight line below HeightSpline; crown width =
    /// B1 + B2 DBH or B1 DBH^B2, and D1 + D2 DBH below CrownSpline.
    /// </summary>
    public class OldForestCrown
    {
        public double P2, P3, P4, HeightSpline;
        public bool Power;
        public double B1, B2, CrownSpline, D1, D2;

        /// <summary>Height (m) of a tree with this DBH (cm).</summary>
        public double Height(double dbh)
        {
            double d = dbh / 2.54;
            double feet;
            if (d >= HeightSpline)
                feet = 4.5 + P2 * Math.Exp(-P3 * Math.Pow(d, P4));
            else
                feet = 4.51 + (4.5 + P2 * Math.Exp(-P3 * Math.Pow(HeightSpline, P4)) - 4.51)
                              * (Math.Max(d, 0.3) - 0.3) / (HeightSpline - 0.3);
            return feet * 0.3048;
        }

        /// <summary>Crown area (m2) of a tree with this DBH (cm).</summary>
        public double CrownArea(double dbh)
        {
            double d = dbh / 2.54;
            double feet = d < CrownSpline ? D1 + D2 * d
                        : Power ? B1 * Math.Pow(d, B2)
                        : B1 + B2 * d;
            double meters = Math.Max(feet, 0) * 0.3048;
            return Math.PI / 4 * meters * meters;
        }
    }

    //-------------------------------------------------------------------------

    /// <summary>The old forest metrics of one stand (or cell).</summary>
    public class OldForestStand
    {
        public OldForestClass Class;
        /// <summary>1-based line of the OldForestTypes table, 0 for no type.</summary>
        public int TypeNumber;
        public string TypeName = "";
        public bool LowSite;
        /// <summary>Years; the oldest cohort or the mean by basal area (StandAge).</summary>
        public double Age;
        /// <summary>Trees/ha at or above the type's minimum diameter.</summary>
        public double LargeTrees;
        /// <summary>Shannon index of basal area (or trees) over the diameter classes.</summary>
        public double DiameterDiversity;
        /// <summary>Snags over 60 cm, per hectare.</summary>
        public double LargeSnags;
        /// <summary>Down wood in the largest class (CWD3), Mg/ha.</summary>
        public double LargeDownWood;
        /// <summary>Height layers whose tree cover reaches MinimumLayerCover.</summary>
        public int CanopyLayers;
        /// <summary>Tree canopy cover with random overlap, percent.</summary>
        public double CanopyCover;
        /// <summary>The parts of the score, 0 to 1, in the order of OldForestPart.</summary>
        public double[] Parts = new double[OldForest.PartCount];
        /// <summary>Weighted mean of the parts, 0 to 1.</summary>
        public double Score;
    }

    //-------------------------------------------------------------------------

    /// <summary>
    /// The old forest definition and score read from an "Old Forest" input file
    /// (see OldForestInputFile).
    /// </summary>
    public class OldForest
    {
        public static readonly int PartCount = Enum.GetValues(typeof(OldForestPart)).Length;

        public OldForestAge StandAge = OldForestAge.Oldest;
        /// <summary>Site index by cell, or null: every site is productive. 0 = unknown.</summary>
        public ISiteVar<float> SiteIndex;
        public double LowSiteBelow;
        public List<OldForestType> Types = new List<OldForestType>();
        public double[] Weights = new double[PartCount];
        public double[] References = new double[PartCount];
        /// <summary>Lower limits (cm) of the diameter classes; smaller trees are left out.</summary>
        public double[] DiameterClassLimits;
        /// <summary>Count trees instead of basal area in the diversity index.</summary>
        public bool DiversityOfTrees;
        /// <summary>Lower limits (m) of the height layers; shorter trees are left out.</summary>
        public double[] HeightLayers;
        public double MinimumLayerCover;   // percent
        /// <summary>By species index.</summary>
        public OldForestCrown[] Crowns;

        private readonly ICore core;
        private ISiteVar<ISiteCohorts> cohorts;

        public OldForest(ICore modelCore)
        {
            core = modelCore;
        }

        //---------------------------------------------------------------------

        /// <summary>The cohorts are there only once the succession has been initialized.</summary>
        private void CheckInputs()
        {
            if (cohorts != null)
                return;
            if (Weights[(int)OldForestPart.LargeSnags] > 0 && SiteVars.SnagCohorts == null)
                throw new ApplicationException("Old forest score: LargeSnags has a weight, but the scenario has no snags");
            if (Weights[(int)OldForestPart.LargeDownWood] > 0 && !DeadBiomass.Enabled)
                throw new ApplicationException("Old forest score: LargeDownWood has a weight, but Density Succession has no DeadBiomassParameters file");
            cohorts = core.GetSiteVar<ISiteCohorts>("Succession.DensityCohorts");
            if (cohorts == null)
                throw new ApplicationException("The old forest score needs Density Succession (site variable Succession.DensityCohorts)");
        }

        //---------------------------------------------------------------------

        public OldForestStand Evaluate(ActiveSite site)
        {
            return Evaluate(new ActiveSite[] { site });
        }

        /// <summary>The metrics of a stand's cells taken together.</summary>
        public OldForestStand Evaluate(IEnumerable<ActiveSite> sites)
        {
            CheckInputs();
            OldForestStand result = new OldForestStand();
            List<ICohort> trees = new List<ICohort>();
            double[] speciesBasalArea = new double[core.Species.Count];
            double basalArea = 0, ageSum = 0, oldest = 0, siteIndex = 0, snags = 0, downWood = 0;
            int cells = 0, indexCells = 0;

            foreach (ActiveSite site in sites)
            {
                cells++;
                if (SiteIndex != null && SiteIndex[site] > 0)
                {
                    siteIndex += SiteIndex[site];
                    indexCells++;
                }
                SiteSnagCohorts siteSnags = SiteVars.SnagCohorts != null ? SiteVars.SnagCohorts[site] as SiteSnagCohorts : null;
                if (siteSnags != null)
                    foreach (SnagCohort snag in siteSnags.AllCohorts)
                        if ((int)snag.Diameter == SnagCohort.DiameterClassCount - 1)   // Diameter holds the class, not cm
                            snags += snag.Density;
                if (DeadBiomass.Enabled)
                    downWood += DeadBiomass.GetPools(site).CWD3;

                ISiteCohorts siteCohorts = cohorts[site];
                if (siteCohorts == null)
                    continue;
                foreach (ISpeciesCohorts speciesCohorts in siteCohorts)
                    foreach (ICohort cohort in speciesCohorts)
                    {
                        if (cohort.Treenumber <= 0 || SpeciesParameters.SpeciesDensity.AllSpecies[cohort.Species.Index].SpType == 3)
                            continue;
                        trees.Add(cohort);
                        double ba = BasalArea(cohort);
                        speciesBasalArea[cohort.Species.Index] += ba;
                        basalArea += ba;
                        ageSum += ba * cohort.Age;
                        oldest = Math.Max(oldest, cohort.Age);
                    }
            }
            if (cells == 0)
                return result;

            double hectares = cells * core.CellArea;
            result.LargeSnags = snags / hectares;
            result.LargeDownWood = downWood / cells / 100;   // g/m2 to Mg/ha
            result.LowSite = indexCells > 0 && siteIndex / indexCells < LowSiteBelow;
            if (basalArea > 0)
            {
                result.Age = StandAge == OldForestAge.Mean ? ageSum / basalArea : oldest;
                result.DiameterDiversity = Diversity(trees);
                Canopy(trees, hectares, result);
                Classify(trees, speciesBasalArea, basalArea, hectares, result);
            }

            SetPart(result, OldForestPart.DiameterDiversity, result.DiameterDiversity);
            SetPart(result, OldForestPart.LargeSnags, result.LargeSnags);
            SetPart(result, OldForestPart.LargeDownWood, result.LargeDownWood);
            SetPart(result, OldForestPart.CanopyLayers, result.CanopyLayers);
            double sum = 0, weights = 0;
            for (int i = 0; i < PartCount; i++)
            {
                sum += Weights[i] * result.Parts[i];
                weights += Weights[i];
            }
            result.Score = sum / weights;
            return result;
        }

        private void SetPart(OldForestStand stand, OldForestPart part, double value)
        {
            stand.Parts[(int)part] = Math.Min(1, value / References[(int)part]);
        }

        private static double BasalArea(ICohort cohort)
        {
            return Math.PI / 40000 * cohort.Diameter * cohort.Diameter * cohort.Treenumber;   // m2 per cell
        }

        //---------------------------------------------------------------------

        private void Classify(List<ICohort> trees, double[] speciesBasalArea, double basalArea, double hectares, OldForestStand result)
        {
            OldForestType type = null;
            for (int t = 0; t < Types.Count && type == null; t++)
            {
                double share = 0;
                for (int s = 0; s < speciesBasalArea.Length; s++)
                    if (Types[t].Species[s])
                        share += speciesBasalArea[s];
                if (share / basalArea > Types[t].MinimumShare)
                {
                    type = Types[t];
                    result.TypeNumber = t + 1;
                    result.TypeName = type.Name;
                }
            }
            if (type == null)
                return;

            OldForestMinimum minimum = result.LowSite ? type.Low : type.Productive;
            long large = 0;
            foreach (ICohort cohort in trees)
                if (DiameterClasses.AtLeast(cohort.Diameter, minimum.Diameter))
                    large += cohort.Treenumber;
            //  Cohorts hold whole trees per cell, so the minimum is rounded to whole trees too.
            //  Otherwise 6 trees per acre (48.04 per 3.24 ha cell) would need 49 trees.
            double needed = Math.Max(1, Math.Round(minimum.TreesPerHectare * hectares));
            result.LargeTrees = large / hectares;
            SetPart(result, OldForestPart.LargeTrees, large / needed);
            bool oldEnough = StandAge == OldForestAge.None || result.Age >= minimum.Age;
            result.Class = large >= needed && oldEnough ? OldForestClass.Meets : OldForestClass.Below;
        }

        //---------------------------------------------------------------------

        private double Diversity(List<ICohort> trees)
        {
            double[] amount = new double[DiameterClassLimits.Length];
            double total = 0;
            foreach (ICohort cohort in trees)
            {
                int k = DiameterClassLimits.Length - 1;
                while (k >= 0 && !DiameterClasses.AtLeast(cohort.Diameter, DiameterClassLimits[k]))
                    k--;
                if (k < 0)
                    continue;
                double a = DiversityOfTrees ? cohort.Treenumber : BasalArea(cohort);
                amount[k] += a;
                total += a;
            }
            double h = 0;
            foreach (double a in amount)
                if (a > 0)
                    h -= a / total * Math.Log(a / total);
            return h;
        }

        //---------------------------------------------------------------------

        /// <summary>
        /// Cover = 1 - exp(-crown area / ground area), as in FVS: crowns overlap at random. A tree
        /// belongs to the layer that holds its top.
        /// </summary>
        private void Canopy(List<ICohort> trees, double hectares, OldForestStand result)
        {
            double[] crowns = new double[HeightLayers.Length];
            double all = 0;
            foreach (ICohort cohort in trees)
            {
                OldForestCrown crown = Crowns[cohort.Species.Index];
                double height = crown.Height(cohort.Diameter);
                int k = HeightLayers.Length - 1;
                while (k >= 0 && height < HeightLayers[k])
                    k--;
                if (k < 0)
                    continue;
                double area = crown.CrownArea(cohort.Diameter) * cohort.Treenumber;
                crowns[k] += area;
                all += area;
            }
            double ground = hectares * 10000;
            foreach (double area in crowns)
                if (area > 0 && 100 * (1 - Math.Exp(-area / ground)) >= MinimumLayerCover)
                    result.CanopyLayers++;
            result.CanopyCover = 100 * (1 - Math.Exp(-all / ground));
        }
    }
}
