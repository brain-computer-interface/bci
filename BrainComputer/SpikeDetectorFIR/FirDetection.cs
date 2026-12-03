using System.Numerics;
using SignalFilters;

namespace SpikeDetectorFIR
{
    /// <summary>
    /// FIR spike detection parameters, in samples.
    /// </summary>
    /// <param name="TemplateSamples">template and filter length T_f</param>
    /// <param name="TrainingSamples">samples at the start of each channel the template and the filter are learned from</param>
    /// <param name="Refinements">times the template is re-estimated from the spikes the filter finds</param>
    /// <param name="MteoMultiplier">threshold of the MTEO that finds the training spikes, a multiple of its median</param>
    /// <param name="MinSnr">channels whose template has a lower SNR_m get no filter</param>
    /// <param name="FixedThreshold">threshold on the filter output (1 = the template's response); 0 for the optimal one of each channel</param>
    /// <param name="Filter">filter; null for none (the mean of each span is removed instead)</param>
    /// <param name="SamplingRate">sampling rate, Hz</param>
    /// <param name="WindowSamples">spike window (cut-out length), samples</param>
    /// <param name="PreSamples">samples of the window before the peak</param>
    /// <param name="RefractorySamples">no new spike within this many samples after a peak</param>
    public readonly record struct FirSettings(
        int TemplateSamples,
        int TrainingSamples,
        int Refinements,
        double MteoMultiplier,
        double MinSnr,
        double FixedThreshold,
        FilterSpec? Filter,
        double SamplingRate,
        int WindowSamples,
        int PreSamples,
        int RefractorySamples)
    {
        /// <summary>Length of a training spike period, ms: one training spike per period (Franke et al.).</summary>
        public const double SpikePeriodMs = 1.5;

        /// <summary>Fewest spikes a template is estimated from.</summary>
        public const int MinSpikes = 5;

        /// <summary>Samples of the window from the peak on (the peak included).</summary>
        public int PostSamples => WindowSamples - PreSamples;

        /// <summary>Whether the signal is filtered.</summary>
        public bool HasFilter => Filter != null;

        /// <summary>Whether the threshold is the optimal one of each channel.</summary>
        public bool AutoThreshold => !(FixedThreshold > 0);

        /// <summary>One training spike per this many samples at most.</summary>
        public int SpikePeriodSamples => Math.Max(TemplateSamples, (int)Math.Round(SpikePeriodMs * SamplingRate / 1000.0));

        /// <summary>
        /// Settings from user units.
        /// </summary>
        /// <param name="templateMs">template length, ms</param>
        /// <param name="trainingS">training length, s</param>
        /// <param name="refinements">template re-estimations</param>
        /// <param name="mteoMultiplier">threshold of the training MTEO, a multiple of its median</param>
        /// <param name="minSnr">lowest SNR_m of a template</param>
        /// <param name="fixedThreshold">threshold on the filter output; 0 for the optimal one</param>
        /// <param name="cutoffHz">cutoff of the default high-pass (second-order causal Butterworth), Hz; 0 for no filter</param>
        /// <param name="windowMs">spike window, ms</param>
        /// <param name="refractoryMs">refractory period after a peak, ms</param>
        /// <param name="prePostRatio">pre-peak / post-peak length ratio</param>
        /// <param name="samplingRate">sampling rate, Hz</param>
        /// <param name="filter">filter instead of that high-pass; an FIR one is made zero-phase</param>
        public static FirSettings FromUserUnits(double templateMs, double trainingS, int refinements, double mteoMultiplier, double minSnr,
            double fixedThreshold, double cutoffHz, double windowMs, double refractoryMs, double prePostRatio, double samplingRate,
            FilterSpec? filter = null)
        {
            if (!(samplingRate > 0)) { throw new ArgumentOutOfRangeException(nameof(samplingRate), "Sampling rate is unknown."); }
            filter = FilterSpec.ForDetection(cutoffHz, filter, samplingRate);
            int tf = (int)Math.Round(templateMs * samplingRate / 1000.0);
            if (tf < 3) { throw new ArgumentOutOfRangeException(nameof(templateMs), "Template is shorter than three samples."); }
            if (tf > 512) { throw new ArgumentOutOfRangeException(nameof(templateMs), "Template is longer than 512 samples."); }
            if (!(trainingS > 0)) { throw new ArgumentOutOfRangeException(nameof(trainingS), "Training length must be positive."); }
            long training = (long)Math.Round(trainingS * samplingRate);
            if (training > int.MaxValue / 2) { throw new ArgumentOutOfRangeException(nameof(trainingS), "Training is too long."); }
            if (refinements < 0) { throw new ArgumentOutOfRangeException(nameof(refinements)); }
            if (!(mteoMultiplier > 0)) { throw new ArgumentOutOfRangeException(nameof(mteoMultiplier), "Training threshold must be positive."); }
            if (!(minSnr >= 0)) { throw new ArgumentOutOfRangeException(nameof(minSnr)); }
            if (!(fixedThreshold >= 0)) { throw new ArgumentOutOfRangeException(nameof(fixedThreshold), "Threshold must not be negative."); }
            if (!(refractoryMs >= 0)) { throw new ArgumentOutOfRangeException(nameof(refractoryMs)); }
            if (!(prePostRatio >= 0)) { throw new ArgumentOutOfRangeException(nameof(prePostRatio)); }

            int window = (int)Math.Round(windowMs * samplingRate / 1000.0);
            if (window < 2) { throw new ArgumentOutOfRangeException(nameof(windowMs), "Spike window is shorter than two samples."); }
            int pre = Math.Clamp((int)Math.Round(window * prePostRatio / (1 + prePostRatio)), 0, window - 1);
            int refractory = (int)Math.Round(refractoryMs * samplingRate / 1000.0);
            return new FirSettings(tf, (int)training, refinements, mteoMultiplier, minSnr, fixedThreshold, filter, samplingRate, window, pre, refractory);
        }
    }

    /// <summary>
    /// Template and filter of a channel.
    /// </summary>
    public sealed class FirModel
    {
        /// <summary>Template ξ (mean aligned spike of the filtered signal), µV.</summary>
        public double[] Template { get; init; } = Array.Empty<double>();

        /// <summary>Filter f = R⁻¹ξ / (ξᵀR⁻¹ξ): its response to ξ is 1.</summary>
        public double[] Filter { get; init; } = Array.Empty<double>();

        /// <summary>Threshold on the filter output.</summary>
        public double Threshold { get; init; }

        /// <summary>Standard deviation of the filter's response to noise, σ = √(fᵀCf).</summary>
        public double NoiseSigma { get; init; }

        /// <summary>SNR_m = √(ξᵀC⁻¹ξ / T_f) (Franke et al. eq. 10).</summary>
        public double Snr { get; init; }

        /// <summary>Spikes the template was last estimated from.</summary>
        public int TrainingSpikes { get; init; }

        /// <summary>Spikes the filter finds in the training data, false ones discounted.</summary>
        public int EstimatedSpikes { get; init; }

        /// <summary>False detections the threshold lets through in the training data (estimated).</summary>
        public int EstimatedFalse { get; init; }

        /// <summary>
        /// The spike's peak, from the template's start: the extremum of the template's leading
        /// phase (<see cref="SpikeDetectorEmphasizer.EmphasizerDetection.LeadingPeak"/>). The
        /// high-pass makes a spike's rebound about as large as its main phase, so the largest
        /// |ξ| would mark either, depending on the channel.
        /// </summary>
        public int PeakIndex { get; init; }

        /// <summary>Whether the channel is searched for spikes with this filter.</summary>
        public bool Usable { get; init; }

        /// <summary>Why the channel has no usable filter; empty if it has one.</summary>
        public string Reason { get; init; } = "";

        /// <summary>A channel without a filter.</summary>
        public static FirModel None(string reason) => new() { Reason = reason };
    }

    /// <summary>
    /// Spike detection with an optimal linear (FIR) filter per channel (Franke, Natora,
    /// Boucsein, Munk, Obermayer 2010, doi 10.1007/s10827-009-0163-5), one template per channel.
    /// </summary>
    /// <remarks>
    /// <para>Training: spikes found by the MTEO (k = 1, 3, 5, threshold a multiple of its
    /// median, one per 1.5 ms) are cut out and aligned iteratively to their mean, the
    /// template ξ. The paper's 3.5 × median feeds a clustering that sets the noise apart;
    /// with one template and no clustering the threshold must keep noise out of the
    /// template itself. From the data covariance R and the noise covariance C (samples
    /// outside the spikes) the filter f = R⁻¹ξ / (ξᵀR⁻¹ξ) responds with 1 to ξ and minimally
    /// to the rest of the data. The template is then re-estimated from the spikes the
    /// filter finds.</para>
    /// <para>Threshold: as in the paper's Appendix C it minimizes misses plus false
    /// detections, misses from a response to a spike of 1 ± σ (σ² = fᵀCf). False detections
    /// are counted rather than modelled: the filter's response to noise is symmetric, so
    /// its negative peaks below −ε are as many as the noise peaks above +ε (the paper's
    /// count of template-long noise stretches underestimates them about tenfold, since
    /// the output crosses a level far more often). A channel whose positive peaks above the
    /// threshold do not outnumber its negative ones by at least 3 standard deviations of
    /// the difference (and by 5) has no neuron the filter tells from noise, and gets no
    /// filter.</para>
    /// <para>Detection: a spike is the maximum of the filter output after it crosses ε
    /// upwards, its peak that of the template's leading phase.</para>
    /// </remarks>
    public static class FirDetection
    {
        /// <summary>The k values of the MTEO, samples.</summary>
        public static readonly int[] MteoK = { 1, 3, 5 };

        /// <summary>Samples on either side of n that the MTEO at n reads (k, and 2k for half its window).</summary>
        public static int MteoReach => 3 * MteoK[^1];

        /// <summary>
        /// Multiresolution Teager energy operator (Choi et al. 2006): for each k,
        /// x[n]² − x[n−k]·x[n+k] smoothed with a Hamming window of 4k+1 samples and divided
        /// by the median of its |value| (its noise level, so the k are comparable); the
        /// largest of them. 0 within <see cref="MteoReach"/> of the ends.
        /// </summary>
        public static void Mteo(ReadOnlySpan<double> x, Span<double> psi)
        {
            int n = x.Length;
            int reach = MteoReach;
            psi[..n].Fill(0);
            if (n <= 2 * reach) { return; }
            var teo = new double[n];
            var smooth = new double[n];
            // The noise level from every 4th sample: as good a median, a quarter of the work.
            const int stride = 4;
            var scratch = new double[(n - 2 * reach + stride - 1) / stride];
            bool first = true;
            foreach (int k in MteoK)
            {
                for (int i = k; i < n - k; ++i) { teo[i] = x[i] * x[i] - x[i - k] * x[i + k]; }
                int half = 2 * k;
                var w = new double[4 * k + 1];
                for (int j = 0; j < w.Length; ++j) { w[j] = 0.54 - 0.46 * Math.Cos(Math.PI * j / half); }
                // smooth[t] = Σ w[j]·teo[t+j]: the window centred on t + half.
                Apply(teo, w, smooth);
                int m = 0;
                for (int i = reach; i < n - reach; i += stride) { scratch[m++] = Math.Abs(smooth[i - half]); }
                double level = Select(scratch.AsSpan(0, m), m / 2);
                if (!(level > 0)) { continue; }
                double inv = 1 / level;
                for (int i = reach; i < n - reach; ++i)
                {
                    double v = smooth[i - half] * inv;
                    psi[i] = first ? v : Math.Max(psi[i], v);
                }
                first = false;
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
                double a = v[lo], b = v[lo + (hi - lo) / 2], c = v[hi];
                double pivot = Math.Max(Math.Min(a, b), Math.Min(Math.Max(a, b), c));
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

        /// <summary>Σ a[i]·b[i].</summary>
        public static double Dot(ReadOnlySpan<double> a, ReadOnlySpan<double> b)
        {
            int n = a.Length;
            int i = 0;
            double sum = 0;
            if (Vector.IsHardwareAccelerated && n >= 2 * Vector<double>.Count)
            {
                var acc = Vector<double>.Zero;
                int last = n - Vector<double>.Count;
                for (; i <= last; i += Vector<double>.Count)
                {
                    acc += new Vector<double>(a.Slice(i)) * new Vector<double>(b.Slice(i));
                }
                sum = Vector.Sum(acc);
            }
            for (; i < n; ++i) { sum += a[i] * b[i]; }
            return sum;
        }

        /// <summary>
        /// Filter output y[t] = Σ_τ f[τ]·x[t+τ] (cross-correlation; the template starts at t)
        /// for t in [0, x.Length − f.Length]; the rest of <paramref name="y"/> is set to 0.
        /// </summary>
        public static void Apply(ReadOnlySpan<double> x, ReadOnlySpan<double> f, Span<double> y)
        {
            int tf = f.Length;
            int m = x.Length - tf + 1;
            y[..x.Length].Clear();
            if (m <= 0) { return; }
            Span<double> o = y[..m];
            // One pass per tap over the whole span: y += f[τ]·x[τ..], vectorized.
            for (int tau = 0; tau < tf; ++tau)
            {
                double c = f[tau];
                ReadOnlySpan<double> s = x.Slice(tau, m);
                int i = 0;
                if (Vector.IsHardwareAccelerated)
                {
                    var vc = new Vector<double>(c);
                    int last = m - Vector<double>.Count;
                    for (; i <= last; i += Vector<double>.Count)
                    {
                        (new Vector<double>(o.Slice(i)) + vc * new Vector<double>(s.Slice(i))).CopyTo(o.Slice(i));
                    }
                }
                for (; i < m; ++i) { o[i] += c * s[i]; }
            }
        }

        /// <summary>
        /// Autocorrelation r[l] = mean of x[t]·x[t+l] over the t where both samples are
        /// marked, for l = 0 … <paramref name="lags"/> − 1.
        /// </summary>
        /// <param name="x">samples</param>
        /// <param name="mask">1 for samples to use, 0 otherwise</param>
        /// <param name="lags">number of lags</param>
        public static double[] Autocorrelation(ReadOnlySpan<double> x, ReadOnlySpan<double> mask, int lags)
        {
            LaggedSums(x, mask, lags, out double[] sums, out double[] pairs);
            var r = new double[lags];
            for (int l = 0; l < lags; ++l) { r[l] = pairs[l] > 0 ? sums[l] / pairs[l] : 0; }
            return r;
        }

        /// <summary>
        /// Sums of x[t]·x[t+l] and numbers of such pairs over the t where both samples are
        /// marked, for l = 0 … <paramref name="lags"/> − 1.
        /// </summary>
        public static void LaggedSums(ReadOnlySpan<double> x, ReadOnlySpan<double> mask, int lags, out double[] sums, out double[] pairs)
        {
            int n = x.Length;
            var xm = new double[n];
            for (int i = 0; i < n; ++i) { xm[i] = x[i] * mask[i]; }
            sums = new double[lags];
            pairs = new double[lags];
            for (int l = 0; l < lags && l < n; ++l)
            {
                pairs[l] = Dot(mask[..(n - l)], mask[l..]);
                sums[l] = Dot(xm.AsSpan(0, n - l), xm.AsSpan(l));
            }
        }

        /// <summary>
        /// Solve T·z = b for the symmetric Toeplitz matrix T with first row <paramref name="r"/>
        /// (Cholesky); a small ridge is added when T is not positive definite.
        /// </summary>
        public static double[] SolveToeplitz(double[] r, double[] b)
        {
            int n = b.Length;
            double ridge = 1e-9 * Math.Max(Math.Abs(r[0]), double.Epsilon);
            for (int attempt = 0; attempt < 12; ++attempt, ridge *= 10)
            {
                var l = new double[n, n];
                bool ok = true;
                for (int i = 0; i < n && ok; ++i)
                {
                    for (int j = 0; j <= i; ++j)
                    {
                        double s = r[i - j] + (i == j ? ridge : 0);
                        for (int k = 0; k < j; ++k) { s -= l[i, k] * l[j, k]; }
                        if (i == j)
                        {
                            if (!(s > 0)) { ok = false; break; }
                            l[i, i] = Math.Sqrt(s);
                        }
                        else
                        {
                            l[i, j] = s / l[j, j];
                        }
                    }
                }
                if (!ok) { continue; }
                var z = new double[n];
                for (int i = 0; i < n; ++i)
                {
                    double s = b[i];
                    for (int k = 0; k < i; ++k) { s -= l[i, k] * z[k]; }
                    z[i] = s / l[i, i];
                }
                for (int i = n - 1; i >= 0; --i)
                {
                    double s = z[i];
                    for (int k = i + 1; k < n; ++k) { s -= l[k, i] * z[k]; }
                    z[i] = s / l[i, i];
                }
                return z;
            }
            throw new ArithmeticException("The covariance matrix is singular.");
        }

        /// <summary>vᵀ·T·v for the symmetric Toeplitz matrix T with first row <paramref name="r"/>.</summary>
        public static double ToeplitzForm(double[] r, double[] v)
        {
            double s = 0;
            for (int i = 0; i < v.Length; ++i)
            {
                for (int j = 0; j < v.Length; ++j) { s += v[i] * r[Math.Abs(i - j)] * v[j]; }
            }
            return s;
        }

        /// <summary>
        /// Peaks of the filter output: local maxima above <paramref name="floor"/> and local
        /// minima below −floor (as depths), each the extremum within a template length on
        /// either side; none within a template length of an invalid sample.
        /// </summary>
        /// <param name="y">filter output</param>
        /// <param name="count">complete outputs</param>
        /// <param name="bad">invalid prefix counts of the samples</param>
        /// <param name="tf">template length</param>
        /// <param name="floor">lowest height or depth of interest, at least 0</param>
        /// <param name="positive">heights of the positive peaks, ascending</param>
        /// <param name="negative">depths of the negative peaks, ascending</param>
        public static void Peaks(ReadOnlySpan<double> y, int count, int[] bad, int tf, double floor, out double[] positive, out double[] negative)
        {
            var pos = new List<double>();
            var neg = new List<double>();
            for (int i = 1; i + 1 < count; ++i)
            {
                double v = y[i];
                bool local = v > floor ? v > y[i - 1] && v >= y[i + 1] : v < -floor && v < y[i - 1] && v <= y[i + 1];
                if (!local) { continue; }
                int from = Math.Max(0, i - tf), to = Math.Min(count, i + tf + 1);
                bool extremum = true;
                for (int j = from; j < to && extremum; ++j)
                {
                    extremum = v > 0 ? y[j] <= v : y[j] >= v;
                }
                if (!extremum || AnyInvalid(bad, i - tf, i + 2 * tf)) { continue; }
                if (v > 0) { pos.Add(v); } else { neg.Add(-v); }
            }
            positive = pos.Order().ToArray();
            negative = neg.Order().ToArray();
        }

        /// <summary>Number of values of an ascending array above a level.</summary>
        public static int CountAbove(double[] sorted, double level)
        {
            int lo = 0, hi = sorted.Length;
            while (lo < hi)
            {
                int mid = (lo + hi) >> 1;
                if (sorted[mid] <= level) { lo = mid + 1; } else { hi = mid; }
            }
            return sorted.Length - lo;
        }

        /// <summary>
        /// Threshold that minimizes misses plus false detections: misses of spikes whose
        /// response is 1 ± σ, false detections counted as the negative peaks deeper than the
        /// threshold. The spike count is the positive peaks above ½ less the negative ones.
        /// </summary>
        /// <param name="positive">heights of the positive peaks, ascending</param>
        /// <param name="negative">depths of the negative peaks, ascending</param>
        /// <param name="sigma">σ of the response to noise</param>
        /// <returns>threshold in [<see cref="LowestThreshold"/>, 0.95]</returns>
        public static double OptimalThreshold(double[] positive, double[] negative, double sigma)
        {
            double spikes = Math.Max(0, CountAbove(positive, 0.5) - CountAbove(negative, 0.5));
            double best = 0.5, bestError = double.MaxValue;
            for (int k = (int)Math.Round(100 * LowestThreshold); k <= 95; ++k)
            {
                double eps = k / 100.0;
                double error = spikes * NormalCdf((eps - 1) / Math.Max(sigma, 1e-9)) + CountAbove(negative, eps);
                // Of equal errors the highest threshold: with no spikes, the one that lets least noise through.
                if (error <= bestError + 1e-12) { bestError = Math.Min(bestError, error); best = eps; }
            }
            return best;
        }

        /// <summary>Lowest threshold <see cref="OptimalThreshold"/> chooses.</summary>
        public const double LowestThreshold = 0.2;

        /// <summary>Standard normal cumulative distribution.</summary>
        public static double NormalCdf(double z)
        {
            // Abramowitz–Stegun 7.1.26 for erf, accurate to 1.5e-7.
            double x = Math.Abs(z) / Math.Sqrt(2);
            double t = 1 / (1 + 0.3275911 * x);
            double erf = 1 - (((((1.061405429 * t - 1.453152027) * t) + 1.421413741) * t - 0.284496736) * t + 0.254829592) * t * Math.Exp(-x * x);
            return z >= 0 ? 0.5 * (1 + erf) : 0.5 * (1 - erf);
        }

        /// <summary>
        /// Filter and threshold for a template, from the data and noise autocorrelations.
        /// </summary>
        /// <param name="x">training samples</param>
        /// <param name="bad">invalid prefix counts of the samples</param>
        /// <param name="template">ξ</param>
        /// <param name="rData">autocorrelation of the data (R)</param>
        /// <param name="rNoise">autocorrelation of the noise (C)</param>
        /// <param name="spikes">spikes the template was estimated from</param>
        /// <param name="settings">settings</param>
        /// <param name="y">work buffer of x.Length samples; holds the filter output afterwards</param>
        public static FirModel Model(ReadOnlySpan<double> x, int[] bad, double[] template, double[] rData, double[] rNoise, int spikes,
            FirSettings settings, double[] y)
        {
            int tf = template.Length;
            double[] rinvXi = SolveToeplitz(rData, template);
            double norm = Dot(template, rinvXi);
            if (!(norm > 0)) { return FirModel.None("flat template"); }
            double[] f = rinvXi.Select(v => v / norm).ToArray();
            double sigma = Math.Sqrt(Math.Max(0, ToeplitzForm(rNoise, f)));
            double snr = Math.Sqrt(Math.Max(0, Dot(template, SolveToeplitz(rNoise, template))) / tf);

            Apply(x, f, y);
            double floor = settings.AutoThreshold ? LowestThreshold : Math.Min(LowestThreshold, settings.FixedThreshold);
            Peaks(y, x.Length - tf + 1, bad, tf, floor, out double[] positive, out double[] negative);
            double threshold = settings.AutoThreshold ? OptimalThreshold(positive, negative, sigma) : settings.FixedThreshold;
            int falses = CountAbove(negative, threshold);
            int found = Math.Max(0, CountAbove(positive, threshold) - falses);

            int peak = SpikeDetectorEmphasizer.EmphasizerDetection.LeadingPeak(template, 0, tf);
            // Positive peaks beyond the noise's: at least MinSpikes, and significant (3 standard
            // deviations of the difference of two counts).
            int above = found + 2 * falses;
            bool significant = found >= FirSettings.MinSpikes && found >= 3 * Math.Sqrt(above);
            string reason = snr < settings.MinSnr ? $"SNR {snr:0.00} < {settings.MinSnr:0.##}"
                : !significant ? "no spikes above the noise"
                : "";
            return new FirModel
            {
                Template = template,
                Filter = f,
                Threshold = threshold,
                NoiseSigma = sigma,
                Snr = snr,
                TrainingSpikes = spikes,
                EstimatedSpikes = found,
                EstimatedFalse = falses,
                PeakIndex = peak,
                Usable = reason.Length == 0,
                Reason = reason,
            };
        }

        /// <summary>
        /// Learn the template and the filter of a channel.
        /// </summary>
        /// <param name="x">filtered samples from the start of the channel</param>
        /// <param name="invalid">samples that were invalid (ADC rail); empty for none. No spike or covariance uses them.</param>
        /// <param name="settings">settings</param>
        public static FirModel Train(ReadOnlySpan<double> x, ReadOnlySpan<bool> invalid, FirSettings settings)
        {
            int n = x.Length;
            int tf = settings.TemplateSamples;
            if (n < 20 * tf || n <= 4 * MteoReach) { return FirModel.None("too few samples"); }

            int[] bad = InvalidPrefix(invalid, n);
            var valid = new double[n];
            for (int i = 0; i < n; ++i) { valid[i] = bad[i + 1] == bad[i] ? 1 : 0; }

            // MTEO spikes: one per spike period, at the MTEO's maximum.
            var psi = new double[n];
            Mteo(x, psi);
            int reach = MteoReach;
            // Its median from every 4th valid sample.
            var levels = new List<double>(n / 4 + 1);
            for (int i = reach; i < n - reach; i += 4) { if (!AnyInvalid(bad, i - reach, i + reach + 1)) { levels.Add(psi[i]); } }
            if (levels.Count < 3 * tf) { return FirModel.None("too few valid samples"); }
            double mteoThr = settings.MteoMultiplier * Select(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(levels), levels.Count / 2);
            if (!(mteoThr > 0)) { return FirModel.None("flat signal"); }

            int period = settings.SpikePeriodSamples;
            var mteoPeaks = new List<int>();
            for (int i = reach; i < n - reach; ++i)
            {
                if (psi[i] <= mteoThr) { continue; }
                int end = Math.Min(n - reach, i + period);
                int best = i;
                for (int j = i + 1; j < end; ++j) { if (psi[j] > psi[best]) { best = j; } }
                if (!AnyInvalid(bad, best - reach, best + reach + 1)) { mteoPeaks.Add(best); }
                i = end - 1;
            }
            if (mteoPeaks.Count < FirSettings.MinSpikes) { return FirModel.None("too few spikes"); }

            // Cut tf samples around each MTEO peak and align them to their mean.
            int pre = tf / 2;
            int[] starts = Align(x, bad, mteoPeaks.Select(p => p - pre).ToArray(), tf);
            if (starts.Length < FirSettings.MinSpikes) { return FirModel.None("too few spikes"); }

            LaggedSums(x, valid, tf, out double[] sums, out double[] pairs);
            double[] rData = sums.Select((v, l) => pairs[l] > 0 ? v / pairs[l] : 0).ToArray();
            double[] template = Mean(x, starts, tf);
            var y = new double[n];
            FirModel model = Model(x, bad, template, rData, NoiseAutocorrelation(x, valid, sums, pairs, starts, tf), starts.Length, settings, y);

            // Re-estimate the template from the spikes the filter finds, aligned by the filter.
            // A channel whose filter finds no spikes beyond the noise peaks is noise: not refined.
            for (int r = 0; r < settings.Refinements && model.Filter.Length > 0 && model.EstimatedSpikes >= FirSettings.MinSpikes; ++r)
            {
                // y holds the output of the current filter.
                var found = new List<long>();
                long next = 0;
                DetectStarts(y, n - tf + 1, bad, 0, 0, n, model.Threshold, tf, settings.RefractorySamples, ref next, found);
                int[] s = found.Select(t => (int)t).ToArray();
                if (s.Length < FirSettings.MinSpikes) { break; }
                model = Model(x, bad, Mean(x, s, tf), rData, NoiseAutocorrelation(x, valid, sums, pairs, s, tf), s.Length, settings, y);
            }
            return model;
        }

        /// <summary>
        /// Align spikes to their mean: each is shifted, within a quarter of the template, to
        /// the start where it differs least from the mean of all; repeated until no spike
        /// moves (at most 20 times), their median shift kept at 0. Then the spikes are shifted together so the mean's
        /// leading phase peaks at 0.4 of the template, and aligned once more.
        /// </summary>
        /// <param name="x">samples</param>
        /// <param name="bad">invalid prefix counts (see <see cref="InvalidPrefix"/>)</param>
        /// <param name="starts">initial starts</param>
        /// <param name="tf">template length</param>
        /// <returns>starts of the aligned spikes; spikes that leave the samples or touch an invalid one are dropped</returns>
        public static int[] Align(ReadOnlySpan<double> x, int[] bad, int[] starts, int tf)
        {
            int n = x.Length;
            int maxShift = Math.Max(2, tf / 4);
            bool Fits(int s) => s >= 0 && s + tf <= n && !AnyInvalid(bad, s, s + tf);
            var cur = starts.Where(Fits).ToList();

            for (int pass = 0; pass < 2; ++pass)
            {
                int[] origin = cur.ToArray();
                for (int it = 0; it < 20 && cur.Count > 0; ++it)
                {
                    double[] mean = Mean(x, cur, tf);
                    bool moved = false;
                    for (int i = 0; i < cur.Count; ++i)
                    {
                        int best = cur[i];
                        double bestErr = double.MaxValue;
                        for (int s = origin[i] - maxShift; s <= origin[i] + maxShift; ++s)
                        {
                            if (!Fits(s)) { continue; }
                            double err = 0;
                            for (int j = 0; j < tf; ++j) { double d = x[s + j] - mean[j]; err += d * d; }
                            if (err < bestErr) { bestErr = err; best = s; }
                        }
                        if (best != cur[i]) { cur[i] = best; moved = true; }
                    }
                    // Aligning to their own mean, the spikes may drift together, and the
                    // spike out of the template: keep their median shift at 0.
                    int drift = Median(cur.Select((c, i) => c - origin[i]).ToArray());
                    if (drift != 0)
                    {
                        for (int i = 0; i < cur.Count; ++i) { if (Fits(cur[i] - drift)) { cur[i] -= drift; } }
                    }
                    if (!moved) { break; }
                }
                if (pass == 1 || cur.Count == 0) { break; }

                // Put the template's peak at 0.4 of its length, so the spike lies inside it.
                double[] m = Mean(x, cur, tf);
                int peak = SpikeDetectorEmphasizer.EmphasizerDetection.LeadingPeak(m, 0, tf);
                int d0 = peak - (int)Math.Round(0.4 * tf);
                cur = cur.Select(s => s + d0).Where(Fits).ToList();
            }
            return cur.ToArray();
        }

        private static int Median(int[] v)
        {
            if (v.Length == 0) { return 0; }
            Array.Sort(v);
            return v[v.Length / 2];
        }

        /// <summary>Mean of x[s..s+tf) over the starts.</summary>
        public static double[] Mean(ReadOnlySpan<double> x, IReadOnlyList<int> starts, int tf)
        {
            var m = new double[tf];
            if (starts.Count == 0) { return m; }
            foreach (int s in starts)
            {
                for (int j = 0; j < tf; ++j) { m[j] += x[s + j]; }
            }
            for (int j = 0; j < tf; ++j) { m[j] /= starts.Count; }
            return m;
        }

        /// <summary>
        /// Autocorrelation of the noise: of the valid samples outside the spikes'
        /// template windows. Computed from the sums over all valid samples
        /// (<paramref name="sums"/>, <paramref name="pairs"/>) less the pairs that touch a
        /// spike: far fewer than the samples.
        /// </summary>
        private static double[] NoiseAutocorrelation(ReadOnlySpan<double> x, double[] valid, double[] sums, double[] pairs, IEnumerable<int> starts, int tf)
        {
            int n = x.Length;
            int lags = sums.Length;
            var excluded = new bool[n];
            var spikeSamples = new List<int>();
            foreach (int st in starts)
            {
                int from = Math.Max(0, st), to = Math.Min(n, st + tf);
                for (int i = from; i < to; ++i)
                {
                    if (valid[i] > 0 && !excluded[i]) { excluded[i] = true; spikeSamples.Add(i); }
                }
            }
            var r = new double[lags];
            for (int l = 0; l < lags; ++l)
            {
                double sum = sums[l], count = pairs[l];
                // Pairs (t, t+l) with t in a spike, then those with only t+l in one.
                foreach (int t in spikeSamples)
                {
                    int u = t + l;
                    if (u < n && valid[u] > 0) { sum -= x[t] * x[u]; count -= 1; }
                }
                foreach (int u in spikeSamples)
                {
                    int t = u - l;
                    if (t >= 0 && valid[t] > 0 && !excluded[t]) { sum -= x[t] * x[u]; count -= 1; }
                }
                r[l] = count > 0 ? sum / count : 0;
            }
            return r;
        }

        /// <summary>
        /// Prefix counts of invalid samples: bad[i] invalid samples precede i; all 0 for none.
        /// </summary>
        public static int[] InvalidPrefix(ReadOnlySpan<bool> invalid, int n)
        {
            var bad = new int[n + 1];
            if (invalid.IsEmpty) { return bad; }
            for (int i = 0; i < n; ++i) { bad[i + 1] = bad[i] + (invalid[i] ? 1 : 0); }
            return bad;
        }

        /// <summary>Whether an invalid sample lies in [from, to) (clamped to the samples).</summary>
        public static bool AnyInvalid(int[] bad, int from, int to)
        {
            from = Math.Clamp(from, 0, bad.Length - 1);
            to = Math.Clamp(to, 0, bad.Length - 1);
            return to > from && bad[to] != bad[from];
        }

        /// <summary>
        /// Spikes in a span of filter output: where y crosses the threshold upwards, the
        /// maximum of y within a template length while it stays above.
        /// </summary>
        /// <param name="y">filter output; y[0] is at <paramref name="spanStart"/></param>
        /// <param name="count">outputs of y that are complete</param>
        /// <param name="bad">invalid prefix counts of the samples; no spike whose filter window comes within a template length of an invalid sample</param>
        /// <param name="spanStart">position of y[0] in the recording</param>
        /// <param name="from">first position where a crossing is looked for</param>
        /// <param name="to">position after the last one where a crossing is looked for</param>
        /// <param name="threshold">threshold</param>
        /// <param name="tf">template length</param>
        /// <param name="refractory">no spike within this many samples after one</param>
        /// <param name="nextAllowed">first position where a spike may start; updated</param>
        /// <param name="starts">template starts of the spikes (positions in the recording) are added here</param>
        public static void DetectStarts(ReadOnlySpan<double> y, int count, int[] bad, long spanStart, long from, long to,
            double threshold, int tf, int refractory, ref long nextAllowed, List<long> starts)
        {
            int i = (int)Math.Clamp(Math.Max(from, nextAllowed) - spanStart, 0, count);
            int end = (int)Math.Clamp(to - spanStart, 0, count);
            for (; i < end; ++i)
            {
                if (y[i] <= threshold) { continue; }
                // A crossing: the output was below the threshold just before (or the recording starts here).
                bool crossing = i == 0 ? spanStart == 0 : y[i - 1] <= threshold;
                if (!crossing) { continue; }
                int peak = i;
                int runEnd = Math.Min(count, i + tf);
                for (int j = i + 1; j < runEnd && y[j] > threshold; ++j) { if (y[j] > y[peak]) { peak = j; } }
                if (AnyInvalid(bad, peak - tf, peak + 2 * tf)) { continue; }
                long pos = spanStart + peak;
                starts.Add(pos);
                nextAllowed = Math.Max(pos + Math.Max(1, refractory), spanStart + i + 1);
                i = (int)Math.Clamp(nextAllowed - spanStart, 0, count) - 1;
            }
        }
    }
}
