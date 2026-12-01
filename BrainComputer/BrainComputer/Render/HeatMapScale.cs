namespace BrainComputer.Render
{
    /// <summary>
    /// Color scale limits for electrode heat maps.
    /// </summary>
    internal static class HeatMapScale
    {
        /// <summary>
        /// Range between the given lower and upper percentiles of the finite values, so that a few
        /// dead or saturated electrodes (e.g. the system channel) do not wash out the activity.
        /// </summary>
        /// <param name="map">values; NaN and infinities are ignored</param>
        /// <param name="lowerPercentile">lower percentile, 0..100</param>
        /// <param name="upperPercentile">upper percentile, 0..100</param>
        /// <returns>(min, max) with min &lt; max, or null if there are no finite values</returns>
        public static (double Min, double Max)? Robust(double[,] map, double lowerPercentile = 1, double upperPercentile = 99)
        {
            double[] values = map.Cast<double>().Where(double.IsFinite).ToArray();
            if (values.Length == 0) { return null; }

            Array.Sort(values);
            double min = Percentile(values, lowerPercentile);
            double max = Percentile(values, upperPercentile);
            if (!(max > min))
            {
                // Flat map: keep a visible, non-empty range around the value.
                min -= 1;
                max += 1;
            }
            return (min, max);
        }

        private static double Percentile(double[] sorted, double percentile)
        {
            double rank = Math.Clamp(percentile, 0, 100) / 100 * (sorted.Length - 1);
            int lo = (int)Math.Floor(rank);
            int hi = (int)Math.Ceiling(rank);
            return sorted[lo] + (sorted[hi] - sorted[lo]) * (rank - lo);
        }
    }
}
