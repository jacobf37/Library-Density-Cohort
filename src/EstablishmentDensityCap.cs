//  Density cap on establishment: seedling establishment probability is scaled down as the
//  site's relative density rises from its ecoregion's GSO3 to GSO4, as FVS limits
//  regeneration near the upper density line, so new seedlings don't push RD past the
//  self-thinning threshold every step.

using System;

namespace Landis.Library.DensityCohorts
{
    public enum EstablishmentDensityCapMode { Off, GSO3toGSO4 }

    public static class EstablishmentDensityCap
    {
        public static EstablishmentDensityCapMode Mode = EstablishmentDensityCapMode.Off;

        public static bool Enabled { get { return Mode != EstablishmentDensityCapMode.Off; } }

        public static EstablishmentDensityCapMode Parse(string value)
        {
            EstablishmentDensityCapMode mode;
            if (value != null && Enum.TryParse(value.Trim(), true, out mode) && Enum.IsDefined(typeof(EstablishmentDensityCapMode), mode))
                return mode;
            throw new ArgumentException(string.Format("EstablishmentDensityCap must be Off or GSO3toGSO4, not \"{0}\"", value));
        }

        /// <summary>
        /// Multiplier for establishment probability: 1 at or below GSO3, falling linearly to 0
        /// at GSO4, 0 above. Uses the site RD left by the last growth step (recomputed after
        /// mortality and self-thinning when the cap is on). Always 1 when the cap is off.
        /// </summary>
        public static double Factor(SiteCohorts siteCohorts)
        {
            if (!Enabled || siteCohorts == null)
                return 1.0;
            double rd = SiteVars.SiteRD[siteCohorts.Site];
            double gso3 = EcoregionData.GSO3[siteCohorts.Ecoregion];
            double gso4 = EcoregionData.GSO4[siteCohorts.Ecoregion];
            if (rd <= gso3)
                return 1.0;
            if (rd >= gso4)
                return 0.0;
            return (gso4 - rd) / (gso4 - gso3);
        }
    }
}
