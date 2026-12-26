namespace Landis.Library.DensityCohorts
{
    /// <summary>
    /// Diameter classes of the size class log and the mortality summary. The class limits are
    /// FIA's: 1, 2, 5, 12 and 20 inches.
    /// </summary>
    public static class DiameterClasses
    {
        /// <summary>
        /// Allowance (cm) when a diameter is compared with a limit: diameters are stored as
        /// floats, so a tree of 50.8 cm is held as 50.799999.
        /// </summary>
        public const double Tolerance = 0.001;

        private static readonly double[] lower = { 0, 2.54, 5.08, 12.7, 30.48, 50.8 };   // cm

        public static int Count { get { return lower.Length; } }

        /// <summary>The smallest diameter (cm) of a class.</summary>
        public static double Lower(int index) { return lower[index]; }

        /// <summary>The class of a diameter (cm).</summary>
        public static int IndexOf(double diameter)
        {
            int k = lower.Length - 1;
            while (k > 0 && !AtLeast(diameter, lower[k]))
                k--;
            return k;
        }

        /// <summary>Is the diameter (cm) at or above the minimum, within the tolerance?</summary>
        public static bool AtLeast(double diameter, double minimum)
        {
            return diameter >= minimum - Tolerance;
        }
    }
}
