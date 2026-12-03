using System.Globalization;

namespace SignalFilters
{
    /// <summary>Filter family.</summary>
    public enum FilterFamily
    {
        /// <summary>IIR, maximally flat pass band.</summary>
        Butterworth,

        /// <summary>IIR, maximally flat group delay: the least ringing; the cutoff is its −3 dB point.</summary>
        Bessel,

        /// <summary>FIR, windowed sinc: linear phase; the cutoff is its −6 dB point.</summary>
        Fir,
    }

    /// <summary>Which band the filter passes.</summary>
    public enum FilterBand
    {
        /// <summary>Below <see cref="FilterSpec.HighHz"/>.</summary>
        LowPass,

        /// <summary>Above <see cref="FilterSpec.LowHz"/>.</summary>
        HighPass,

        /// <summary>Between <see cref="FilterSpec.LowHz"/> and <see cref="FilterSpec.HighHz"/>.</summary>
        BandPass,
    }

    /// <summary>How a span of samples is filtered.</summary>
    public enum FilterPhase
    {
        /// <summary>
        /// Forward only, as a device filters live: an IIR filter distorts the phase (a spike's
        /// peak moves and a rebound follows it), an FIR filter delays the signal by
        /// (taps − 1) / 2 samples.
        /// </summary>
        Causal,

        /// <summary>
        /// No phase shift: an IIR filter is run forward and backward (its magnitude response is
        /// squared), an FIR filter is centred on each sample. Needs samples after the span.
        /// </summary>
        ZeroPhase,
    }

    /// <summary>Window of an FIR filter: wider main lobe (longer filter) for lower side lobes.</summary>
    public enum FirWindow
    {
        /// <summary>Side lobes about −53 dB; about 3.3·fs/Δf taps.</summary>
        Hamming,

        /// <summary>Side lobes about −74 dB; about 5.5·fs/Δf taps.</summary>
        Blackman,

        /// <summary>Kaiser window with β = <see cref="FilterSpec.KaiserBeta"/>.</summary>
        Kaiser,
    }

    /// <summary>
    /// What filter to make; <see cref="Design"/> makes it for a sampling rate.
    /// </summary>
    /// <param name="Family">family</param>
    /// <param name="Band">band</param>
    /// <param name="LowHz">lower edge, Hz: the cutoff of a high-pass, the lower edge of a band-pass</param>
    /// <param name="HighHz">upper edge, Hz: the cutoff of a low-pass, the upper edge of a band-pass</param>
    /// <param name="Order">IIR: order 1..8 (a band-pass has twice as many poles). FIR: taps − 1, even; 0 chooses it from the narrowest transition</param>
    /// <param name="Phase">causal or zero-phase</param>
    /// <param name="Window">window of an FIR filter</param>
    public sealed record FilterSpec(FilterFamily Family, FilterBand Band, double LowHz, double HighHz, int Order,
        FilterPhase Phase = FilterPhase.Causal, FirWindow Window = FirWindow.Hamming)
    {
        /// <summary>Highest IIR order.</summary>
        public const int MaxIirOrder = 8;

        /// <summary>Most FIR taps.</summary>
        public const int MaxFirTaps = 16385;

        /// <summary>β of the Kaiser window: side lobes about −86 dB.</summary>
        public double KaiserBeta { get; init; } = 8.6;

        /// <summary>Whether the filter is an IIR one.</summary>
        public bool IsIir => Family != FilterFamily.Fir;

        /// <summary>Default order: 2 for an IIR filter, chosen (0) for an FIR one.</summary>
        public static int DefaultOrder(FilterFamily family) => family == FilterFamily.Fir ? 0 : 2;

        /// <summary>A high-pass; by default the second-order causal Butterworth the detectors used.</summary>
        public static FilterSpec HighPass(double hz, FilterFamily family = FilterFamily.Butterworth, int? order = null,
            FilterPhase phase = FilterPhase.Causal, FirWindow window = FirWindow.Hamming) =>
            new(family, FilterBand.HighPass, hz, 0, order ?? DefaultOrder(family), phase, window);

        /// <summary>A low-pass.</summary>
        public static FilterSpec LowPass(double hz, FilterFamily family = FilterFamily.Butterworth, int? order = null,
            FilterPhase phase = FilterPhase.Causal, FirWindow window = FirWindow.Hamming) =>
            new(family, FilterBand.LowPass, 0, hz, order ?? DefaultOrder(family), phase, window);

        /// <summary>A band-pass.</summary>
        public static FilterSpec BandPass(double lowHz, double highHz, FilterFamily family = FilterFamily.Butterworth, int? order = null,
            FilterPhase phase = FilterPhase.Causal, FirWindow window = FirWindow.Hamming) =>
            new(family, FilterBand.BandPass, lowHz, highHz, order ?? DefaultOrder(family), phase, window);

        /// <summary>
        /// Throw if the filter cannot be made for a sampling rate.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">the message says what is wrong</exception>
        public void Validate(double samplingRate)
        {
            if (!(samplingRate > 0)) { throw new ArgumentOutOfRangeException(nameof(samplingRate), "Sampling rate is unknown."); }
            double nyquist = samplingRate / 2;
            string limit = string.Format(CultureInfo.InvariantCulture, "between 0 and {0:0} Hz (half the sampling rate)", nyquist);
            if (Band != FilterBand.LowPass && !(LowHz > 0 && LowHz < nyquist))
            {
                throw new ArgumentOutOfRangeException(nameof(LowHz), $"{(Band == FilterBand.HighPass ? "High-pass cutoff" : "Lower edge")} must be {limit}.");
            }
            if (Band != FilterBand.HighPass && !(HighHz > 0 && HighHz < nyquist))
            {
                throw new ArgumentOutOfRangeException(nameof(HighHz), $"{(Band == FilterBand.LowPass ? "Low-pass cutoff" : "Upper edge")} must be {limit}.");
            }
            if (Band == FilterBand.BandPass && !(LowHz < HighHz))
            {
                throw new ArgumentOutOfRangeException(nameof(LowHz), "The lower edge must be below the upper edge.");
            }
            if (IsIir)
            {
                if (Order < 1 || Order > MaxIirOrder)
                {
                    throw new ArgumentOutOfRangeException(nameof(Order), $"Order must be 1..{MaxIirOrder}.");
                }
            }
            else
            {
                if (Order < 0 || Order % 2 != 0 || Order + 1 > MaxFirTaps)
                {
                    throw new ArgumentOutOfRangeException(nameof(Order), $"FIR order (taps − 1) must be even, 0..{MaxFirTaps - 1}; 0 chooses it.");
                }
                if (Window == FirWindow.Kaiser && !(KaiserBeta >= 0))
                {
                    throw new ArgumentOutOfRangeException(nameof(KaiserBeta));
                }
            }
        }

        /// <summary>
        /// This filter, or for a causal FIR one its zero-phase version: the same magnitude with
        /// its (taps − 1) / 2 samples of delay taken out, so that detected peaks stay in place.
        /// </summary>
        public FilterSpec WithoutDelay() => IsIir || Phase == FilterPhase.ZeroPhase ? this : this with { Phase = FilterPhase.ZeroPhase };

        /// <summary>
        /// The filter of a detector: <paramref name="filter"/> if given, else the default high-pass
        /// at <paramref name="cutoffHz"/> (none for 0); without delay (<see cref="WithoutDelay"/>);
        /// checked that it can be made.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">a negative cutoff, or see <see cref="Design"/></exception>
        public static FilterSpec? ForDetection(double cutoffHz, FilterSpec? filter, double samplingRate)
        {
            if (!(cutoffHz >= 0)) { throw new ArgumentOutOfRangeException(nameof(cutoffHz), "High-pass cutoff must not be negative."); }
            filter ??= cutoffHz > 0 ? HighPass(cutoffHz) : null;
            filter = filter?.WithoutDelay();
            filter?.Design(samplingRate);
            return filter;
        }

        /// <summary>Make the filter for a sampling rate.</summary>
        /// <exception cref="ArgumentOutOfRangeException">see <see cref="Validate"/>; an FIR filter needing more than <see cref="MaxFirTaps"/> taps</exception>
        public SignalFilter Design(double samplingRate)
        {
            Validate(samplingRate);
            return IsIir
                ? new SignalFilter(this, samplingRate, IirDesign.Sections(this, samplingRate))
                : new SignalFilter(this, samplingRate, FirDesign.Taps(this, samplingRate));
        }

        /// <summary>Band and edges, e.g. "high-pass 100 Hz".</summary>
        public string BandText => Band switch
        {
            FilterBand.LowPass => string.Format(CultureInfo.InvariantCulture, "low-pass {0:0.#} Hz", HighHz),
            FilterBand.HighPass => string.Format(CultureInfo.InvariantCulture, "high-pass {0:0.#} Hz", LowHz),
            _ => string.Format(CultureInfo.InvariantCulture, "band-pass {0:0.#}–{1:0.#} Hz", LowHz, HighHz),
        };

        /// <summary>
        /// Short description, e.g. "high-pass 100 Hz (Butterworth, order 2)" or
        /// "high-pass 100 Hz (FIR, Hamming, zero-phase)".
        /// </summary>
        public override string ToString()
        {
            var parts = new List<string> { Family == FilterFamily.Fir ? "FIR" : Family.ToString() };
            if (IsIir) { parts.Add($"order {Order}"); }
            else
            {
                parts.Add(Window == FirWindow.Kaiser ? string.Format(CultureInfo.InvariantCulture, "Kaiser β {0:0.#}", KaiserBeta) : Window.ToString());
                if (Order > 0) { parts.Add($"{Order + 1} taps"); }
            }
            if (Phase == FilterPhase.ZeroPhase) { parts.Add("zero-phase"); }
            return $"{BandText} ({string.Join(", ", parts)})";
        }
    }
}
