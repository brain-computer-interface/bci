using NeuroInterfaces;

namespace SignalFilters
{
    /// <summary>Filtering samples of a recording.</summary>
    public static class RecordingFilter
    {
        /// <summary>
        /// Filtered samples of a channel, as a detector sees them: samples at an ADC rail are
        /// replaced first (<see cref="RailSamples"/>), and enough samples are read around the
        /// span for the filter to be exact there (up to the ends of the recording).
        /// </summary>
        /// <returns>null if the span is outside the recording or the channel was not recorded</returns>
        public static double[]? Filtered(IBrainRawData raw, int ch, long start, int count, SignalFilter filter)
        {
            long total = (long)raw.SamplesCnt;
            if (start < 0 || count <= 0 || start + count > total || raw.SamplingRate <= 0) { return null; }
            long from = Math.Max(0, start - filter.LeadSamples);
            long to = Math.Min(total, start + count + filter.TrailSamples);
            double[]? values = raw.GetValue(ch, (int)from, (int)(to - from));
            if (values == null) { return null; }
            RailSamples.Replace(values, raw.ToAnalog(raw.MinDigitValue), raw.ToAnalog(raw.MaxDigitValue));
            filter.Apply(values, values);
            return values.AsSpan((int)(start - from), count).ToArray();
        }
    }
}
