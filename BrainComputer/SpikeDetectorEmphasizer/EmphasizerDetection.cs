namespace SpikeDetectorEmphasizer
{
    /// <summary>
    /// Spike emphasizer: the operator that accentuates spikes before thresholding.
    /// </summary>
    public enum EmphasizerOperator
    {
        /// <summary>Nonlinear energy operator: ψ[n] = x[n]² − x[n−1]·x[n+1].</summary>
        NEO,

        /// <summary>Amplitude slope operator: ψ[n] = x[n]·(x[n] − x[n−1]).</summary>
        ASO,

        /// <summary>Energy of derivative: ψ[n] = (x[n] − x[n−1])².</summary>
        ED,
    }

    /// <summary>
    /// Statistic of the emphasized signal the threshold is a multiple of.
    /// </summary>
    public enum ThresholdMethod
    {
        /// <summary>Moving average of |ψ|.</summary>
        Mean,

        /// <summary>Median approximation of |ψ|: median of medians of groups of 5.</summary>
        Median,
    }

    /// <summary>
    /// Emphasizer spike detection parameters, in samples.
    /// </summary>
    /// <param name="Operator">emphasizer</param>
    /// <param name="Method">threshold statistic</param>
    /// <param name="Multiplier">threshold multiplier p: Thr = p·statistic of |ψ|</param>
    /// <param name="ThresholdSamples">samples the statistic is taken over (a power of 5 for the median)</param>
    /// <param name="CutoffHz">high-pass cutoff, Hz</param>
    /// <param name="SamplingRate">sampling rate, Hz</param>
    /// <param name="WindowSamples">spike window (cut-out length), samples</param>
    /// <param name="PreSamples">samples of the window before the peak</param>
    /// <param name="RefractorySamples">no new spike starts within this many samples after a peak</param>
    public readonly record struct EmphasizerSettings(
        EmphasizerOperator Operator,
        ThresholdMethod Method,
        double Multiplier,
        int ThresholdSamples,
        double CutoffHz,
        double SamplingRate,
        int WindowSamples,
        int PreSamples,
        int RefractorySamples)
    {
        /// <summary>Samples of the window from the peak on (the peak included).</summary>
        public int PostSamples => WindowSamples - PreSamples;

        /// <summary>
        /// Settings from user units.
        /// </summary>
        /// <param name="op">emphasizer</param>
        /// <param name="method">threshold statistic</param>
        /// <param name="multiplier">threshold multiplier p</param>
        /// <param name="thresholdMs">span of the statistic, ms; for the median rounded to 5, 25, 125… samples</param>
        /// <param name="cutoffHz">high-pass cutoff, Hz</param>
        /// <param name="windowMs">spike window, ms</param>
        /// <param name="refractoryMs">refractory period after a peak, ms</param>
        /// <param name="prePostRatio">pre-peak / post-peak length ratio</param>
        /// <param name="samplingRate">sampling rate, Hz</param>
        public static EmphasizerSettings FromUserUnits(EmphasizerOperator op, ThresholdMethod method, double multiplier,
            double thresholdMs, double cutoffHz, double windowMs, double refractoryMs, double prePostRatio, double samplingRate)
        {
            if (!(samplingRate > 0)) { throw new ArgumentOutOfRangeException(nameof(samplingRate), "Sampling rate is unknown."); }
            if (!(multiplier > 0)) { throw new ArgumentOutOfRangeException(nameof(multiplier), "Threshold multiplier must be positive."); }
            if (!(cutoffHz > 0) || cutoffHz >= samplingRate / 2)
            {
                throw new ArgumentOutOfRangeException(nameof(cutoffHz), $"High-pass cutoff must be between 0 and {samplingRate / 2:0} Hz (half the sampling rate).");
            }
            if (!(refractoryMs >= 0)) { throw new ArgumentOutOfRangeException(nameof(refractoryMs)); }
            if (!(prePostRatio >= 0)) { throw new ArgumentOutOfRangeException(nameof(prePostRatio)); }

            double thrSamples = thresholdMs * samplingRate / 1000.0;
            if (!(thrSamples >= 0.5)) { throw new ArgumentOutOfRangeException(nameof(thresholdMs), "Threshold window is shorter than one sample."); }
            int n = method == ThresholdMethod.Median ? NearestPowerOf5(thrSamples) : (int)Math.Round(thrSamples);

            int window = (int)Math.Round(windowMs * samplingRate / 1000.0);
            if (window < 2) { throw new ArgumentOutOfRangeException(nameof(windowMs), "Spike window is shorter than two samples."); }
            int pre = Math.Clamp((int)Math.Round(window * prePostRatio / (1 + prePostRatio)), 0, window - 1);
            int refractory = (int)Math.Round(refractoryMs * samplingRate / 1000.0);
            return new EmphasizerSettings(op, method, multiplier, n, cutoffHz, samplingRate, window, pre, refractory);
        }

        /// <summary>
        /// The power of 5 (5, 25, 125, …) nearest to a sample count on a log scale.
        /// </summary>
        public static int NearestPowerOf5(double samples)
        {
            int best = 5;
            for (long p = 25; p <= 5L * 5 * 5 * 5 * 5 * 5 * 5; p *= 5)
            {
                if (Math.Abs(Math.Log(p / samples)) < Math.Abs(Math.Log(best / samples))) { best = (int)p; }
            }
            return best;
        }
    }

    /// <summary>
    /// Second-order Butterworth high-pass filter (bilinear transform), direct form II transposed.
    /// </summary>
    public readonly struct HighPassFilter
    {
        private readonly double _b0, _b1, _b2, _a1, _a2;

        /// <summary>
        /// Constructor
        /// </summary>
        /// <param name="cutoffHz">cutoff (−3 dB), Hz</param>
        /// <param name="samplingRate">sampling rate, Hz</param>
        public HighPassFilter(double cutoffHz, double samplingRate)
        {
            double k = Math.Tan(Math.PI * cutoffHz / samplingRate);
            double norm = 1 / (1 + Math.Sqrt(2) * k + k * k);
            _b0 = norm;
            _b1 = -2 * norm;
            _b2 = norm;
            _a1 = 2 * (k * k - 1) * norm;
            _a2 = (1 - Math.Sqrt(2) * k + k * k) * norm;
        }

        /// <summary>
        /// Samples the filter needs to settle: its transient decays below 1e-6 within this time.
        /// </summary>
        public static int SettlingSamples(double cutoffHz, double samplingRate)
        {
            // The poles decay as exp(−2π·fc·t/√2); five cutoff periods give about exp(−22).
            return (int)Math.Ceiling(5 * samplingRate / cutoffHz);
        }

        /// <summary>
        /// Filter samples, starting as if the signal had been constant at x[0] before: a DC
        /// offset gives no transient.
        /// </summary>
        public void Apply(ReadOnlySpan<double> x, Span<double> y)
        {
            if (x.Length == 0) { return; }
            // Steady state for a constant input: the output is 0 because b0 + b1 + b2 = 0.
            double z1 = -_b0 * x[0];
            double z2 = _b2 * x[0];
            for (int i = 0; i < x.Length; ++i)
            {
                double v = x[i];
                double o = _b0 * v + z1;
                z1 = _b1 * v - _a1 * o + z2;
                z2 = _b2 * v - _a2 * o;
                y[i] = o;
            }
        }
    }

    /// <summary>
    /// Emphasizer spike detection (Oprea, Zhang, Constandinou 2022, doi 10.1101/2022.06.23.497414).
    /// </summary>
    /// <remarks>
    /// The signal is high-pass filtered; the emphasizer ψ is applied and its absolute value
    /// taken. A spike starts at n where |ψ[n]| &gt; p·S[n], S[n] being the mean or the median
    /// approximation of |ψ| over the N samples before n (n itself excluded: with it, p ≥ N
    /// could never be exceeded by the mean). The peak is that of the spike's leading phase
    /// (<see cref="LeadingPeak"/>) in the filtered signal, from the pre-peak part of the
    /// window before the crossing to the post-peak part after it; no spike starts within
    /// the refractory period after a peak.
    /// </remarks>
    public static class EmphasizerDetection
    {
        /// <summary>
        /// |ψ| of filtered samples; 0 where a neighbour the operator needs is missing.
        /// </summary>
        public static void Emphasize(ReadOnlySpan<double> x, EmphasizerOperator op, Span<double> psi)
        {
            int n = x.Length;
            for (int i = 0; i < n; ++i)
            {
                double v;
                switch (op)
                {
                    case EmphasizerOperator.NEO:
                        v = i > 0 && i + 1 < n ? x[i] * x[i] - x[i - 1] * x[i + 1] : 0;
                        break;
                    case EmphasizerOperator.ASO:
                        v = i > 0 ? x[i] * (x[i] - x[i - 1]) : 0;
                        break;
                    default:
                        double d = i > 0 ? x[i] - x[i - 1] : 0;
                        v = d * d;
                        break;
                }
                psi[i] = Math.Abs(v);
            }
        }

        /// <summary>
        /// Median of five values.
        /// </summary>
        public static double Median5(double a, double b, double c, double d, double e)
        {
            // Pairs a ≤ b, c ≤ d; the smaller pair minimum is below three values, so it is not
            // the median: drop it. The median of five is then the second smallest of the four left.
            if (a > b) { (a, b) = (b, a); }
            if (c > d) { (c, d) = (d, c); }
            if (a > c) { (a, c) = (c, a); (b, d) = (d, b); }
            // a dropped; pairs b ≤ e, c ≤ d of the four left.
            if (b > e) { (b, e) = (e, b); }
            if (b > c) { (b, c) = (c, b); (e, d) = (d, e); }
            // b is the smallest of the four; the next is the smaller of c and e (d ≥ c).
            return Math.Min(c, e);
        }

        /// <summary>
        /// Threshold statistic S[n] of |ψ| over ψ[n−N..n−1] for every n of the span; NaN where
        /// fewer than N samples precede n.
        /// </summary>
        /// <param name="psi">|ψ|</param>
        /// <param name="method">mean, or median approximation (N must be a power of 5)</param>
        /// <param name="samples">N</param>
        /// <param name="stat">S, same length as <paramref name="psi"/></param>
        public static void Statistic(ReadOnlySpan<double> psi, ThresholdMethod method, int samples, Span<double> stat)
        {
            int n = psi.Length;
            if (samples < 1) { throw new ArgumentOutOfRangeException(nameof(samples)); }
            for (int i = 0; i < Math.Min(samples, n); ++i) { stat[i] = double.NaN; }
            if (n <= samples) { return; }

            if (method == ThresholdMethod.Mean)
            {
                double sum = 0;
                for (int i = 0; i < samples; ++i) { sum += psi[i]; }
                for (int i = samples; i < n; ++i)
                {
                    stat[i] = sum / samples;
                    sum += psi[i] - psi[i - samples];
                }
                return;
            }

            // Median of medians: level k holds, for each start j, the estimate over the
            // 5^k samples from j. Level k+1 at j combines level k at j, j+5^k, …, j+4·5^k.
            int levels = 0;
            for (long p = 1; p < samples; p *= 5) { ++levels; }
            if (Pow5(levels) != samples) { throw new ArgumentException("The median spans a power of 5 samples.", nameof(samples)); }

            double[] cur = psi.ToArray();
            int stride = 1;
            for (int k = 0; k < levels; ++k)
            {
                int len = cur.Length - 4 * stride;
                var next = new double[Math.Max(0, len)];
                for (int j = 0; j < len; ++j)
                {
                    next[j] = Median5(cur[j], cur[j + stride], cur[j + 2 * stride], cur[j + 3 * stride], cur[j + 4 * stride]);
                }
                cur = next;
                stride *= 5;
            }
            // cur[j] covers psi[j..j+N−1]: the statistic for n = j + N.
            for (int i = samples; i < n; ++i) { stat[i] = cur[i - samples]; }
        }

        /// <summary>
        /// Peak of the leading phase of a spike in x[from..to): the extremum of the first run of
        /// samples of one sign that reaches half the largest |x| of the range.
        /// </summary>
        /// <remarks>
        /// The high-pass makes a spike biphasic, its rebound almost as large as its main
        /// phase; the largest |x| alone would mark either, and the waveforms would split into
        /// two groups shifted against each other.
        /// </remarks>
        public static int LeadingPeak(ReadOnlySpan<double> x, int from, int to)
        {
            if (from >= to) { throw new ArgumentOutOfRangeException(nameof(to)); }
            double max = 0;
            for (int j = from; j < to; ++j) { max = Math.Max(max, Math.Abs(x[j])); }

            int start = from;
            while (start < to - 1 && Math.Abs(x[start]) < 0.5 * max) { ++start; }
            double sign = x[start] >= 0 ? 1 : -1;
            int peak = start;
            for (int j = start + 1; j < to && x[j] * sign > 0; ++j)
            {
                if (x[j] * sign > x[peak] * sign) { peak = j; }
            }
            return peak;
        }

        private static int Pow5(int k)
        {
            int p = 1;
            for (int i = 0; i < k; ++i) { p *= 5; }
            return p;
        }

        /// <summary>
        /// Detect spike peaks in a span of a channel.
        /// </summary>
        /// <param name="x">filtered samples; x[0] is at <paramref name="spanStart"/> in the recording</param>
        /// <param name="spanStart">position of x[0] in the recording</param>
        /// <param name="from">first position where a crossing is looked for</param>
        /// <param name="to">position after the last one where a crossing is looked for; samples after it are only searched for the peak</param>
        /// <param name="settings">detection settings</param>
        /// <param name="nextAllowed">first position where a spike may start; updated, pass it on to the next span</param>
        /// <param name="peaks">peak positions in the recording are added here</param>
        public static void Detect(ReadOnlySpan<double> x, long spanStart, long from, long to, EmphasizerSettings settings, ref long nextAllowed, List<long> peaks)
        {
            int n = x.Length;
            var psi = new double[n];
            var stat = new double[n];
            Emphasize(x, settings.Operator, psi);
            Statistic(psi, settings.Method, settings.ThresholdSamples, stat);

            int post = Math.Max(1, settings.PostSamples);
            int i = (int)Math.Clamp(Math.Max(from, nextAllowed) - spanStart, 0, n);
            int end = (int)Math.Clamp(to - spanStart, 0, n);
            while (i < end)
            {
                double thr = settings.Multiplier * stat[i];
                if (!(thr > 0) || psi[i] <= thr) { ++i; continue; }

                // The previous spike's dead time ends at nextAllowed: do not look back past it.
                int first = (int)Math.Max(Math.Max(0, i - settings.PreSamples), nextAllowed - spanStart);
                int peak = LeadingPeak(x, first, Math.Min(n, i + post));

                long peakPos = spanStart + peak;
                peaks.Add(peakPos);
                // The peak may lie before the crossing; the next spike starts after both.
                nextAllowed = Math.Max(peakPos + Math.Max(1, settings.RefractorySamples), spanStart + i + 1);
                i = (int)Math.Clamp(nextAllowed - spanStart, 0, n);
            }
        }
    }
}
