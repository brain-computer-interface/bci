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

        /// <summary>
        /// Multiresolution Teager energy operator (Choi et al. 2006, as used by Franke et al.
        /// 2010): ψ_k[n] = x[n]² − x[n−k]·x[n+k] for k = 1, 3, 5 at 30 kHz (scaled to the
        /// sampling rate, <see cref="EmphasizerDetection.MteoK"/>), each smoothed with a Hamming
        /// window of 4k+1 samples and divided by its noise level; ψ[n] = max over k.
        /// </summary>
        MTEO,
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

        /// <summary>
        /// Median of |ψ| over the whole span read at a time (a block of 65 536 samples and the
        /// samples before it), as Franke et al. 2010 threshold the MTEO at 3.5 × the median
        /// of its output. The threshold window is not used.
        /// </summary>
        Block,
    }

    /// <summary>
    /// Emphasizer spike detection parameters, in samples.
    /// </summary>
    /// <param name="Operator">emphasizer</param>
    /// <param name="Method">threshold statistic</param>
    /// <param name="Multiplier">threshold multiplier p: Thr = p·statistic of |ψ|</param>
    /// <param name="ThresholdSamples">samples the statistic is taken over (a power of 5 for the median)</param>
    /// <param name="CutoffHz">high-pass cutoff, Hz; 0 for no filter (the mean of each span is removed instead)</param>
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

        /// <summary>Whether the signal is high-pass filtered.</summary>
        public bool HighPass => CutoffHz > 0;

        /// <summary>
        /// Settings from user units.
        /// </summary>
        /// <param name="op">emphasizer</param>
        /// <param name="method">threshold statistic</param>
        /// <param name="multiplier">threshold multiplier p</param>
        /// <param name="thresholdMs">span of the statistic, ms; for the median rounded to 5, 25, 125… samples</param>
        /// <param name="cutoffHz">high-pass cutoff, Hz; 0 for no filter</param>
        /// <param name="windowMs">spike window, ms</param>
        /// <param name="refractoryMs">refractory period after a peak, ms</param>
        /// <param name="prePostRatio">pre-peak / post-peak length ratio</param>
        /// <param name="samplingRate">sampling rate, Hz</param>
        public static EmphasizerSettings FromUserUnits(EmphasizerOperator op, ThresholdMethod method, double multiplier,
            double thresholdMs, double cutoffHz, double windowMs, double refractoryMs, double prePostRatio, double samplingRate)
        {
            if (!(samplingRate > 0)) { throw new ArgumentOutOfRangeException(nameof(samplingRate), "Sampling rate is unknown."); }
            if (!(multiplier > 0)) { throw new ArgumentOutOfRangeException(nameof(multiplier), "Threshold multiplier must be positive."); }
            if (!(cutoffHz >= 0) || cutoffHz >= samplingRate / 2)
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
            if (!(cutoffHz > 0)) { return 0; }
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
        /// <param name="x">filtered samples</param>
        /// <param name="op">emphasizer</param>
        /// <param name="psi">|ψ|, same length as <paramref name="x"/></param>
        /// <param name="samplingRate">sampling rate, Hz: sets the k of the MTEO (<see cref="MteoK"/>)</param>
        public static void Emphasize(ReadOnlySpan<double> x, EmphasizerOperator op, Span<double> psi, double samplingRate = MteoReferenceRate)
        {
            var buffers = new DetectionBuffers();
            if (op == EmphasizerOperator.MTEO) { buffers.Ensure(x.Length); }
            Emphasize(x, op, psi, samplingRate, buffers);
        }

        /// <summary>
        /// Sampling rate, Hz, the MTEO's k = 1, 3, 5 are meant for: Franke et al. recorded at
        /// 28–32 kHz, Wu et al. (TBCAS 2016) chose the same k at 40 kHz.
        /// </summary>
        public const double MteoReferenceRate = 30000;

        /// <summary>
        /// The k values of the <see cref="EmphasizerOperator.MTEO"/> in samples: 1, 3, 5 at
        /// <see cref="MteoReferenceRate"/>, scaled to the sampling rate so that they span the
        /// same time (at least 1, duplicates dropped): at 7.7 kHz only 1, at 24.5 kHz 1, 2, 4.
        /// </summary>
        /// <remarks>
        /// Unscaled, at 7.7 kHz the k = 5 window smooths over 2.7 ms and flattens spikes one or
        /// two samples wide below the threshold.
        /// </remarks>
        public static int[] MteoK(double samplingRate) =>
            new[] { 1, 3, 5 }.Select(k => Math.Max(1, (int)Math.Round(k * samplingRate / MteoReferenceRate))).Distinct().ToArray();

        /// <summary>
        /// Share of the largest |x| near a crossing that the spike's leading phase must reach
        /// (<see cref="LeadingPeak"/>). Not a half: at 7–8 kHz a spike is one or two samples
        /// wide, and a noise dip of half its height just before it was taken for its first phase.
        /// The high-pass rebound follows the main phase, so a higher share does not bring it back.
        /// </summary>
        public const double DetectionPhaseShare = 0.7;

        /// <summary>The noise level of the MTEO is the median of every this many samples.</summary>
        public const int MteoLevelStride = 8;

        /// <summary>
        /// Samples on either side of n that ψ[n] reads: 1, or 3·k for the MTEO (k for the
        /// operator, 2k for half its smoothing window).
        /// </summary>
        public static int Reach(EmphasizerOperator op, double samplingRate) =>
            op == EmphasizerOperator.MTEO ? 3 * MteoK(samplingRate).Max() : 1;

        private static void Emphasize(ReadOnlySpan<double> x, EmphasizerOperator op, Span<double> psi, double samplingRate, DetectionBuffers buffers)
        {
            int n = x.Length;
            if (n == 0) { return; }
            psi[0] = 0;
            // One loop per operator: no branch per sample.
            switch (op)
            {
                case EmphasizerOperator.MTEO:
                    Mteo(x, psi, MteoK(samplingRate), buffers);
                    break;
                case EmphasizerOperator.NEO:
                    for (int i = 1; i + 1 < n; ++i) { psi[i] = Math.Abs(x[i] * x[i] - x[i - 1] * x[i + 1]); }
                    if (n > 1) { psi[n - 1] = 0; }
                    break;
                case EmphasizerOperator.ASO:
                    for (int i = 1; i < n; ++i) { psi[i] = Math.Abs(x[i] * (x[i] - x[i - 1])); }
                    break;
                default:
                    for (int i = 1; i < n; ++i) { double d = x[i] - x[i - 1]; psi[i] = d * d; }
                    break;
            }
        }

        /// <summary>
        /// MTEO: for each k, ψ_k = x[n]² − x[n−k]·x[n+k] smoothed with a Hamming window of 4k+1
        /// samples, divided by the median of its |value| over the span (its noise level, so the
        /// k are comparable: a spike is a short excursion that barely moves the median); ψ is
        /// the largest of them, 0 if all are negative and within <see cref="Reach"/> of the span's ends.
        /// </summary>
        /// <remarks>
        /// Uses the median level buffers as scratch: the statistic is computed after this.
        /// </remarks>
        private static void Mteo(ReadOnlySpan<double> x, Span<double> psi, int[] ks, DetectionBuffers buffers)
        {
            int n = x.Length;
            int reach = 3 * ks.Max();
            psi[..n].Clear();
            if (n <= 2 * reach) { return; }
            Span<double> teo = buffers.LevelA.AsSpan(0, n);
            Span<double> smooth = buffers.LevelB.AsSpan(0, n);
            Span<double> scratch = buffers.Stat.AsSpan(0, n);

            foreach (int k in ks)
            {
                for (int i = k; i < n - k; ++i) { teo[i] = x[i] * x[i] - x[i - k] * x[i + k]; }

                int half = 2 * k;
                var w = new double[4 * k + 1];
                for (int j = 0; j < w.Length; ++j) { w[j] = 0.54 - 0.46 * Math.Cos(Math.PI * j / half); }

                // Smoothed ψ_k is complete for i in [3k, n − 3k).
                int from = 3 * k, to = n - 3 * k;
                for (int i = from; i < to; ++i)
                {
                    double s = 0;
                    int b = i - half;
                    for (int j = 0; j < w.Length; ++j) { s += w[j] * teo[b + j]; }
                    smooth[i] = s;
                }

                // The median over every MteoLevelStride-th sample: as good an estimate of the
                // noise level for a span of thousands of samples, and the selection is the slow part.
                int m = 0;
                for (int i = from; i < to; i += MteoLevelStride) { scratch[m++] = Math.Abs(smooth[i]); }
                double level = Select(scratch[..m], m / 2);
                if (!(level > 0)) { continue; }
                double inv = 1 / level;
                for (int i = reach; i < n - reach; ++i) { psi[i] = Math.Max(psi[i], smooth[i] * inv); }
            }
        }

        /// <summary>
        /// The k-th smallest value (0-based); reorders <paramref name="v"/>.
        /// </summary>
        public static double Select(Span<double> v, int k)
        {
            if ((uint)k >= (uint)v.Length) { throw new ArgumentOutOfRangeException(nameof(k)); }
            int lo = 0, hi = v.Length - 1;
            while (lo < hi)
            {
                double pivot = Median3(v[lo], v[lo + (hi - lo) / 2], v[hi]);
                int i = lo, j = hi;
                while (i <= j)
                {
                    while (v[i] < pivot) { ++i; }
                    while (v[j] > pivot) { --j; }
                    if (i <= j) { (v[i], v[j]) = (v[j], v[i]); ++i; --j; }
                }
                if (k <= j) { hi = j; }
                else if (k >= i) { lo = i; }
                else { return v[k]; }
            }
            return v[k];
        }

        private static double Median3(double a, double b, double c) => Math.Max(Math.Min(a, b), Math.Min(Math.Max(a, b), c));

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
            var buffers = new DetectionBuffers();
            buffers.Ensure(psi.Length);
            Statistic(psi, method, samples, stat, buffers);
        }

        private static void Statistic(ReadOnlySpan<double> psi, ThresholdMethod method, int samples, Span<double> stat, DetectionBuffers buffers)
        {
            int n = psi.Length;
            if (samples < 1) { throw new ArgumentOutOfRangeException(nameof(samples)); }
            if (method == ThresholdMethod.Block)
            {
                if (n == 0) { return; }
                Span<double> scratch = buffers.LevelA.AsSpan(0, n);
                psi.CopyTo(scratch);
                stat[..n].Fill(Select(scratch, n / 2));
                return;
            }
            stat[..Math.Min(samples, n)].Fill(double.NaN);
            if (n <= samples) { return; }

            if (method == ThresholdMethod.Mean)
            {
                double sum = 0;
                for (int i = 0; i < samples; ++i) { sum += psi[i]; }
                double inv = 1.0 / samples;
                for (int i = samples; i < n; ++i)
                {
                    stat[i] = sum * inv;
                    sum += psi[i] - psi[i - samples];
                }
                return;
            }

            // Median of medians: level k holds, for each start j, the estimate over the
            // 5^k samples from j. Level k+1 at j combines level k at j, j+5^k, …, j+4·5^k.
            int levels = 0;
            for (long p = 1; p < samples; p *= 5) { ++levels; }
            if (Pow5(levels) != samples) { throw new ArgumentException("The median spans a power of 5 samples.", nameof(samples)); }

            ReadOnlySpan<double> cur = psi;
            int len = n;
            int stride = 1;
            for (int k = 0; k < levels; ++k)
            {
                // Two buffers in turn: a level is read while the next is written.
                Span<double> next = k % 2 == 0 ? buffers.LevelA : buffers.LevelB;
                int nextLen = len - 4 * stride;
                for (int j = 0; j < nextLen; ++j)
                {
                    next[j] = Median5(cur[j], cur[j + stride], cur[j + 2 * stride], cur[j + 3 * stride], cur[j + 4 * stride]);
                }
                cur = next;
                len = nextLen;
                stride *= 5;
            }
            // cur[j] covers psi[j..j+N−1]: the statistic for n = j + N.
            cur[..(n - samples)].CopyTo(stat[samples..]);
        }

        /// <summary>
        /// Peak of the leading phase of a spike in x[from..to): the extremum of the first run of
        /// samples of one sign that reaches <paramref name="share"/> of the largest |x| of the range.
        /// </summary>
        /// <remarks>
        /// The high-pass makes a spike biphasic, its rebound almost as large as its main
        /// phase; the largest |x| alone would mark either, and the waveforms would split into
        /// two groups shifted against each other.
        /// </remarks>
        /// <param name="x">filtered samples</param>
        /// <param name="from">first sample of the range</param>
        /// <param name="to">sample after the range</param>
        /// <param name="share">share of the largest |x| the leading phase must reach</param>
        public static int LeadingPeak(ReadOnlySpan<double> x, int from, int to, double share = 0.5)
        {
            if (from >= to) { throw new ArgumentOutOfRangeException(nameof(to)); }
            double max = 0;
            for (int j = from; j < to; ++j) { max = Math.Max(max, Math.Abs(x[j])); }

            int start = from;
            while (start < to - 1 && Math.Abs(x[start]) < share * max) { ++start; }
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
        /// Prepare samples for detection: high-pass filter them, or with no filter
        /// (<paramref name="cutoffHz"/> 0) remove their mean, so that the peak search on |x|
        /// does not see the electrode's offset.
        /// </summary>
        public static void Prepare(Span<double> x, double cutoffHz, double samplingRate)
        {
            if (cutoffHz > 0)
            {
                new HighPassFilter(cutoffHz, samplingRate).Apply(x, x);
                return;
            }
            if (x.Length == 0) { return; }
            double sum = 0;
            foreach (double v in x) { sum += v; }
            double mean = sum / x.Length;
            for (int i = 0; i < x.Length; ++i) { x[i] -= mean; }
        }

        /// <summary>
        /// Replace samples at an ADC rail (dropouts or clipping) with the last valid sample
        /// before them (the first valid one after them at the start), so the filter sees no
        /// step, and mark them.
        /// </summary>
        /// <param name="x">samples, changed in place</param>
        /// <param name="low">value of the lowest raw sample</param>
        /// <param name="high">value of the highest raw sample</param>
        /// <param name="invalid">set where a sample was replaced</param>
        /// <returns>whether any sample was replaced</returns>
        public static bool ReplaceInvalid(Span<double> x, double low, double high, Span<bool> invalid)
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
            var buffers = new DetectionBuffers();
            buffers.Ensure(x.Length);
            Detect(x, default, spanStart, from, to, settings, ref nextAllowed, peaks, buffers);
        }

        /// <summary>
        /// Detect spike peaks in a span of a channel, with samples marked invalid.
        /// </summary>
        /// <param name="x">filtered samples; x[0] is at <paramref name="spanStart"/> in the recording</param>
        /// <param name="invalid">samples that were invalid (see <see cref="ReplaceInvalid"/>); empty for none.
        /// No spike starts where its emphasizer or threshold window would include one.</param>
        /// <param name="spanStart">position of x[0] in the recording</param>
        /// <param name="from">first position where a crossing is looked for</param>
        /// <param name="to">position after the last one where a crossing is looked for</param>
        /// <param name="settings">detection settings</param>
        /// <param name="nextAllowed">first position where a spike may start; updated</param>
        /// <param name="peaks">peak positions in the recording are added here</param>
        /// <param name="buffers">work buffers of at least x.Length samples; one set per thread</param>
        public static void Detect(ReadOnlySpan<double> x, ReadOnlySpan<bool> invalid, long spanStart, long from, long to,
            EmphasizerSettings settings, ref long nextAllowed, List<long> peaks, DetectionBuffers buffers)
        {
            int n = x.Length;
            Span<double> psi = buffers.Psi.AsSpan(0, n);
            Span<double> stat = buffers.Stat.AsSpan(0, n);
            Emphasize(x, settings.Operator, psi, settings.SamplingRate, buffers);
            Statistic(psi, settings.Method, settings.ThresholdSamples, stat, buffers);

            // A crossing at i uses ψ[i−N..i] (x[i−N−r..i+r], r = Reach): none within that reach
            // of an invalid sample. lastInvalid is the last one up to i + r.
            int ahead = Reach(settings.Operator, settings.SamplingRate);
            int reach = settings.ThresholdSamples + ahead;
            int lastInvalid = int.MinValue / 2;

            int post = Math.Max(1, settings.PostSamples);
            int i = (int)Math.Clamp(Math.Max(from, nextAllowed) - spanStart, 0, n);
            int end = (int)Math.Clamp(to - spanStart, 0, n);
            if (!invalid.IsEmpty)
            {
                for (int j = Math.Max(0, i - reach); j < Math.Min(n, i + ahead); ++j) { if (invalid[j]) { lastInvalid = j; } }
            }
            while (i < end)
            {
                if (!invalid.IsEmpty && i + ahead < n && invalid[i + ahead]) { lastInvalid = i + ahead; }
                double thr = settings.Multiplier * stat[i];
                if (!(thr > 0) || psi[i] <= thr || i - lastInvalid <= reach) { ++i; continue; }

                // The previous spike's dead time ends at nextAllowed: do not look back past it.
                int first = (int)Math.Max(Math.Max(0, i - settings.PreSamples), nextAllowed - spanStart);
                int peak = LeadingPeak(x, first, Math.Min(n, i + post), DetectionPhaseShare);

                long peakPos = spanStart + peak;
                peaks.Add(peakPos);
                // The peak may lie before the crossing; the next spike starts after both.
                nextAllowed = Math.Max(peakPos + Math.Max(1, settings.RefractorySamples), spanStart + i + 1);
                int next = (int)Math.Clamp(nextAllowed - spanStart, 0, n);
                // The spike lasts while |ψ| stays above the threshold: a large spike's filter tail
                // can outlast the refractory period, and a steady (block) threshold does not rise
                // to it as a moving one does.
                while (next < n && settings.Multiplier * stat[next] < psi[next]) { ++next; }
                nextAllowed = Math.Max(nextAllowed, spanStart + next);
                if (!invalid.IsEmpty)
                {
                    for (int j = i + ahead + 1; j < Math.Min(n, next + ahead); ++j) { if (invalid[j]) { lastInvalid = j; } }
                }
                i = next;
            }
        }
    }

    /// <summary>
    /// Work buffers of the detection, reused between spans; not thread-safe: one set per thread.
    /// </summary>
    public sealed class DetectionBuffers
    {
        /// <summary>Samples of the span, filtered in place.</summary>
        public double[] X { get; private set; } = Array.Empty<double>();

        /// <summary>Invalid samples of the span.</summary>
        public bool[] Invalid { get; private set; } = Array.Empty<bool>();

        /// <summary>|ψ|.</summary>
        public double[] Psi { get; private set; } = Array.Empty<double>();

        /// <summary>Threshold statistic.</summary>
        public double[] Stat { get; private set; } = Array.Empty<double>();

        /// <summary>Median levels, in turn.</summary>
        public double[] LevelA { get; private set; } = Array.Empty<double>();

        /// <summary>Median levels, in turn.</summary>
        public double[] LevelB { get; private set; } = Array.Empty<double>();

        /// <summary>Peaks found in the span.</summary>
        public List<long> Found { get; } = new();

        /// <summary>
        /// Make every buffer hold at least <paramref name="n"/> samples.
        /// </summary>
        public void Ensure(int n)
        {
            if (Psi.Length >= n) { return; }
            X = new double[n];
            Invalid = new bool[n];
            Psi = new double[n];
            Stat = new double[n];
            LevelA = new double[n];
            LevelB = new double[n];
        }
    }
}
