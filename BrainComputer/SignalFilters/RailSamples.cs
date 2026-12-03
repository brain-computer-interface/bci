namespace SignalFilters
{
    /// <summary>
    /// Samples at an ADC rail (dropouts or clipping): a filter would ring on the step they make.
    /// </summary>
    public static class RailSamples
    {
        /// <summary>
        /// Replace samples at an ADC rail with the last valid sample before them (the first
        /// valid one after them at the start), so the filter sees no step, and mark them.
        /// </summary>
        /// <param name="x">samples, changed in place</param>
        /// <param name="low">value of the lowest raw sample</param>
        /// <param name="high">value of the highest raw sample</param>
        /// <param name="invalid">set where a sample was replaced</param>
        /// <returns>whether any sample was replaced</returns>
        public static bool Replace(Span<double> x, double low, double high, Span<bool> invalid)
        {
            bool any = false;
            int firstValid = -1;
            double last = 0;
            for (int i = 0; i < x.Length; ++i)
            {
                bool bad = x[i] == low || x[i] == high;
                invalid[i] = bad;
                if (bad)
                {
                    any = true;
                    if (firstValid >= 0) { x[i] = last; }
                }
                else
                {
                    if (firstValid < 0) { firstValid = i; }
                    last = x[i];
                }
            }
            // Leading invalid samples take the first valid value; all invalid: leave them.
            if (firstValid > 0) { x[..firstValid].Fill(x[firstValid]); }
            return any;
        }

        /// <summary><see cref="Replace(Span{double}, double, double, Span{bool})"/> without the marks.</summary>
        public static bool Replace(Span<double> x, double low, double high)
        {
            bool[] invalid = new bool[x.Length];
            return Replace(x, low, high, invalid);
        }
    }
}
