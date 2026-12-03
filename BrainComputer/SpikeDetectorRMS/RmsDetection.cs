using SignalFilters;

namespace SpikeDetectorRMS
{
    /// <summary>
    /// RMS threshold spike detection parameters.
    /// </summary>
    /// <param name="Threshold">threshold as a multiple of the block RMS (k in |x − mean| &gt; k·RMS)</param>
    /// <param name="WindowSamples">spike window (cut-out length and dead time after a peak), samples</param>
    /// <param name="PreSamples">samples of the window before the peak</param>
    /// <param name="BlockWindows">RMS is estimated over blocks of this many windows</param>
    /// <param name="Filter">filter applied before detection; null for none</param>
    /// <param name="SamplingRate">sampling rate, Hz</param>
    public readonly record struct RmsSettings(double Threshold, int WindowSamples, int PreSamples, int BlockWindows,
        FilterSpec? Filter = null, double SamplingRate = 0)
    {
        /// <summary>Whether the signal is filtered before detection.</summary>
        public bool HasFilter => Filter != null;

        /// <summary>Samples of the window from the peak on (the peak included).</summary>
        public int PostSamples => WindowSamples - PreSamples;

        /// <summary>Block length, samples.</summary>
        public int BlockSamples => (int)Math.Min(int.MaxValue, (long)WindowSamples * BlockWindows);

        /// <summary>
        /// Settings from user units.
        /// </summary>
        /// <param name="threshold">threshold, multiples of RMS</param>
        /// <param name="windowMs">spike window, ms</param>
        /// <param name="blockWindows">block size, windows</param>
        /// <param name="prePostRatio">pre-peak / post-peak length ratio</param>
        /// <param name="samplingRate">sampling rate, Hz</param>
        /// <param name="cutoffHz">cutoff of the default high-pass (second-order causal Butterworth), Hz; 0 for none</param>
        /// <param name="filter">filter instead of that high-pass. An FIR one is made zero-phase, so that peaks are not delayed</param>
        public static RmsSettings FromUserUnits(double threshold, double windowMs, int blockWindows, double prePostRatio, double samplingRate,
            double cutoffHz = 0, FilterSpec? filter = null)
        {
            if (!(threshold > 0)) { throw new ArgumentOutOfRangeException(nameof(threshold), "Threshold must be positive."); }
            if (!(samplingRate > 0)) { throw new ArgumentOutOfRangeException(nameof(samplingRate), "Sampling rate is unknown."); }
            if (blockWindows < 1) { throw new ArgumentOutOfRangeException(nameof(blockWindows), "Block size must be at least one window."); }
            if (!(prePostRatio >= 0)) { throw new ArgumentOutOfRangeException(nameof(prePostRatio)); }
            filter = FilterSpec.ForDetection(cutoffHz, filter, samplingRate);

            int window = (int)Math.Round(windowMs * samplingRate / 1000.0);
            if (window < 2) { throw new ArgumentOutOfRangeException(nameof(windowMs), "Spike window is shorter than two samples."); }
            int pre = (int)Math.Round(window * prePostRatio / (1 + prePostRatio));
            pre = Math.Clamp(pre, 0, window - 1);
            return new RmsSettings(threshold, window, pre, blockWindows, filter, samplingRate);
        }
    }

    /// <summary>
    /// RMS threshold spike detection on one block of samples.
    /// </summary>
    /// <remarks>
    /// The block is optionally filtered (high-pass) first (by the caller), which removes slow
    /// LFP that would otherwise raise the RMS and shift the baseline.
    /// The block mean is removed (electrodes have a DC offset), RMS = sqrt(mean((x − mean)²)).
    /// A spike starts where |x − mean| exceeds k·RMS: both polarities are detected, so the
    /// result does not depend on the recording's signal inversion. The peak is the largest
    /// |x − mean| within the post-peak part of the window after the crossing; no new spike is
    /// accepted for one window after a peak.
    /// </remarks>
    public static class RmsDetection
    {
        /// <summary>
        /// RMS around the mean.
        /// </summary>
        /// <param name="x">samples</param>
        /// <param name="mean">mean of the samples</param>
        /// <returns>RMS, 0 for an empty span</returns>
        public static double Rms(ReadOnlySpan<double> x, out double mean)
        {
            mean = 0;
            if (x.Length == 0) { return 0; }
            double sum = 0;
            foreach (double v in x) { sum += v; }
            mean = sum / x.Length;
            double sq = 0;
            foreach (double v in x) { double d = v - mean; sq += d * d; }
            return Math.Sqrt(sq / x.Length);
        }

        /// <summary>
        /// Detect spike peaks in a block.
        /// </summary>
        /// <param name="block">samples of the block, optionally followed by look-ahead samples of the next block</param>
        /// <param name="length">samples of the block itself; the rest of <paramref name="block"/> is only searched for the peak of a spike that starts in the block</param>
        /// <param name="blockStart">position of the block's first sample in the recording</param>
        /// <param name="settings">detection settings</param>
        /// <param name="nextAllowed">first position where a spike may start; updated, pass it on to the next block</param>
        /// <param name="peaks">peak positions in the recording are added here</param>
        /// <param name="mean">block mean</param>
        /// <returns>block RMS</returns>
        public static double Detect(ReadOnlySpan<double> block, int length, long blockStart, RmsSettings settings, ref long nextAllowed, List<long> peaks, out double mean)
        {
            if (length < 0 || length > block.Length) { throw new ArgumentOutOfRangeException(nameof(length)); }
            double rms = Rms(block[..length], out mean);
            if (!(rms > 0)) { return rms; }

            double thr = settings.Threshold * rms;
            int post = Math.Max(1, settings.PostSamples);
            int i = (int)Math.Clamp(nextAllowed - blockStart, 0, length);
            while (i < length)
            {
                if (Math.Abs(block[i] - mean) <= thr) { ++i; continue; }

                int end = Math.Min(block.Length, i + post);
                int peak = i;
                double best = Math.Abs(block[i] - mean);
                for (int j = i + 1; j < end; ++j)
                {
                    double d = Math.Abs(block[j] - mean);
                    if (d > best) { best = d; peak = j; }
                }

                long peakPos = blockStart + peak;
                peaks.Add(peakPos);
                nextAllowed = peakPos + settings.WindowSamples;
                i = (int)Math.Min(length, nextAllowed - blockStart);
            }
            return rms;
        }
    }
}
