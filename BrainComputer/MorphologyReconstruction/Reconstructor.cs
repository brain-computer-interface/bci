using System.Globalization;
using NeuroInterfaces;

namespace MorphologyReconstruction
{
    /// <summary>How the neurons are found.</summary>
    public enum ReconstructionMethod
    {
        /// <summary>The average signal around a unit's spikes (<see cref="Reconstructor"/>).</summary>
        Footprint,

        /// <summary>Breadth-first search from electrode to electrode on each spike (<see cref="PropagationSearch"/>).</summary>
        Propagation,
    }

    /// <summary>Reconstruction parameters.</summary>
    public sealed record ReconstructionSettings
    {
        /// <summary>How the neurons are found.</summary>
        public ReconstructionMethod Method { get; init; } = ReconstructionMethod.Footprint;

        /// <summary>
        /// Search on each spike (<see cref="ReconstructionMethod.Propagation"/>): a neighbour
        /// joins when it exceeds the threshold within this time of the electrode it is reached
        /// from, either side, ms.
        /// </summary>
        public double StepMs { get; init; } = 0.5;

        /// <summary>Search on each spike: neighbours are the electrodes within this many rows and columns.</summary>
        public int NeighbourElectrodes { get; init; } = 1;

        /// <summary>Search on each spike: an electrode belongs to the neuron when the search reaches it on at least this share of its spikes.</summary>
        public double ReachShare { get; init; } = 0.5;

        /// <summary>Footprint window before the trigger spike, ms: the soma can fire before the axon spike a detector caught.</summary>
        public double BeforeMs { get; init; } = 2;

        /// <summary>Footprint window after the trigger spike, ms: how far along the axon the spike is followed.</summary>
        public double AfterMs { get; init; } = 5;

        /// <summary>Zero-phase high-pass cutoff of the signal averaged, Hz.</summary>
        public double HighPassHz { get; init; } = 300;

        /// <summary>An electrode belongs to the footprint when its average exceeds this many noise levels of the average.</summary>
        public double ThresholdSigma { get; init; } = 5;

        /// <summary>
        /// Electrodes per neuron taken for axon by chance that are accepted, on average: the
        /// axon's threshold rises above <see cref="ThresholdSigma"/> with the number of
        /// electrodes and samples searched (<see cref="Reconstructor.AxonThreshold"/>). 0: the
        /// threshold stays <see cref="ThresholdSigma"/>, however large the array.
        /// </summary>
        public double FalseAxonElectrodes { get; init; } = 0.05;

        /// <summary>Units with fewer spikes are not reconstructed.</summary>
        public int MinSpikes { get; init; } = 30;

        /// <summary>At most this many spikes of a unit are averaged, spread over the recording.</summary>
        public int MaxSpikes { get; init; } = 300;

        /// <summary>Footprints are averaged within this many electrodes of the unit's own; 0: the whole array (or block).</summary>
        public int RadiusElectrodes { get; init; }

        /// <summary>
        /// Rows of a block of electrodes that records a culture of its own (an array made of
        /// separate wells): a neuron is never followed into another block. 0: the array is one culture.
        /// </summary>
        public int BlockRows { get; init; }

        /// <summary>Columns of a block (see <see cref="BlockRows"/>); 0: the array is one culture.</summary>
        public int BlockCols { get; init; }

        /// <summary>
        /// An axon electrode farther than this from the soma and from every other axon electrode
        /// is taken for noise, electrodes; 0: no limit. On a coarse array, where an
        /// axon is seen only where it passes close to an electrode, it may need raising.
        /// </summary>
        public double MaxGapElectrodes { get; init; } = 3;

        /// <summary>Each trigger is moved to the trough of its spike (<see cref="Reconstructor.AlignS"/>).</summary>
        public bool AlignToTrough { get; init; } = true;

        /// <summary>Spikes of an electrode are split into units by their classification, when there is one.</summary>
        public bool UseGroups { get; init; } = true;

        /// <summary>How the spikes were sorted into units just before reconstruction (<see cref="MorphologyReconstructor.Sorted"/>), for the description; null when they were not.</summary>
        public string? Sorting { get; init; }

        /// <summary>
        /// Two units with their somata on the same or neighbouring electrodes are one neuron when
        /// at least this share of the smaller one's spikes comes with a spike of the other, at
        /// the delay the footprint shows.
        /// </summary>
        public double SameNeuronShare { get; init; } = 0.5;

        /// <summary>
        /// Two units whose somata lie on the same electrode closer than this, electrodes, and
        /// whose spikes keep each other's refractory period (<see cref="Reconstructor.RefractoryMs"/>)
        /// are one neuron: parts of its spikes (sorted into several units, or caught on
        /// neighbouring electrodes) give the same footprint, so the same soma, and never come
        /// within its refractory period of each other, as two neurons' spikes do now and then.
        /// 0: never so.
        /// </summary>
        public double SameSomaElectrodes { get; init; } = 0.1;

        /// <summary>Throw if a setting is out of range.</summary>
        public void Validate()
        {
            if (!(BeforeMs >= 0) || !(AfterMs > 0) || BeforeMs + AfterMs > 50) { throw new ArgumentOutOfRangeException(nameof(AfterMs), "The window must be positive and at most 50 ms."); }
            if (!(HighPassHz >= 0)) { throw new ArgumentOutOfRangeException(nameof(HighPassHz), "High-pass cutoff must not be negative."); }
            if (!(ThresholdSigma > 0)) { throw new ArgumentOutOfRangeException(nameof(ThresholdSigma), "Threshold must be positive."); }
            if (!(FalseAxonElectrodes >= 0)) { throw new ArgumentOutOfRangeException(nameof(FalseAxonElectrodes), "Chance axon electrodes must not be negative."); }
            if (MinSpikes < 1) { throw new ArgumentOutOfRangeException(nameof(MinSpikes), "At least one spike."); }
            if (MaxSpikes < MinSpikes) { throw new ArgumentOutOfRangeException(nameof(MaxSpikes), "Spikes averaged must not be fewer than the least."); }
            if (RadiusElectrodes < 0) { throw new ArgumentOutOfRangeException(nameof(RadiusElectrodes), "Radius must not be negative."); }
            if (!(MaxGapElectrodes >= 0)) { throw new ArgumentOutOfRangeException(nameof(MaxGapElectrodes), "Largest gap must not be negative."); }
            if (BlockRows < 0 || BlockCols < 0) { throw new ArgumentOutOfRangeException(nameof(BlockRows), "Block size must not be negative."); }
            if (!(SameNeuronShare > 0 && SameNeuronShare <= 1)) { throw new ArgumentOutOfRangeException(nameof(SameNeuronShare), "Share must be in (0, 1]."); }
            if (!(SameSomaElectrodes >= 0 && SameSomaElectrodes < 1)) { throw new ArgumentOutOfRangeException(nameof(SameSomaElectrodes), "Same-soma distance must be 0..1 electrode."); }
            if (!(StepMs > 0 && StepMs <= 10)) { throw new ArgumentOutOfRangeException(nameof(StepMs), "Step must be in (0, 10] ms."); }
            if (NeighbourElectrodes is < 1 or > 10) { throw new ArgumentOutOfRangeException(nameof(NeighbourElectrodes), "Neighbours must be within 1..10 electrodes."); }
            if (!(ReachShare > 0 && ReachShare <= 1)) { throw new ArgumentOutOfRangeException(nameof(ReachShare), "Share of spikes must be in (0, 1]."); }
        }

        /// <summary>E.g. "spike-triggered footprint −2..5 ms, high-pass 300 Hz, threshold 5σ, 30..300 spikes".</summary>
        public override string ToString() => string.Format(CultureInfo.InvariantCulture,
            "{9} −{0:0.##}..{1:0.##} ms, {2}, threshold {3:0.##}σ, {4}..{5} spikes per unit{6}{7}{8}",
            BeforeMs, AfterMs, HighPassHz > 0 ? $"zero-phase high-pass {HighPassHz:0.#} Hz" : "no filter", ThresholdSigma, MinSpikes, MaxSpikes,
            RadiusElectrodes > 0 ? $", within {RadiusElectrodes} electrodes" : "",
            BlockRows > 0 && BlockCols > 0 ? $", cultures of {BlockRows}×{BlockCols} electrodes" : "",
            Sorting != null ? $", units sorted on each electrode ({Sorting})" : UseGroups ? ", units by classification" : "",
            Method == ReconstructionMethod.Propagation
                ? $"search on each spike (step ±{StepMs:0.##} ms, neighbours within {NeighbourElectrodes}, reached on {ReachShare:P0} of spikes), window"
                : "spike-triggered footprint");
    }

    /// <summary>Spikes to reconstruct from.</summary>
    /// <param name="Rows">electrode rows</param>
    /// <param name="Cols">electrode columns</param>
    /// <param name="SamplingRate">Hz</param>
    /// <param name="Samples">samples of each channel</param>
    /// <param name="Channels">channel of each spike</param>
    /// <param name="Peaks">peak sample of each spike</param>
    /// <param name="Groups">group of each spike from a classification, -1 where it has none; null without classification</param>
    /// <param name="Read">signal of a channel (channel, start, count), filtered as it is to be averaged; null where unavailable</param>
    public sealed record SpikeInput(int Rows, int Cols, double SamplingRate, long Samples, int[] Channels, long[] Peaks, int[]? Groups,
        Func<int, long, int, double[]?> Read);

    /// <summary>
    /// The average signal of every electrode around a unit's spikes: its electrical footprint.
    /// Arrays are per channel, NaN (or false, null) where the channel was not averaged.
    /// </summary>
    /// <param name="Amplitude">largest |average|, µV</param>
    /// <param name="LatencyMs">time of the largest |average| from the trigger spike, ms</param>
    /// <param name="Noise">noise level of the average (σ / √spikes), µV</param>
    /// <param name="Significant">amplitude above the threshold</param>
    /// <param name="Average">average waveform from −before to +after; in a reconstructed neuron, kept for the electrodes above the threshold only</param>
    /// <param name="Error">noise of the average at each of its samples (spread of the spikes over √spikes); not kept in a reconstructed neuron</param>
    /// <param name="PreSamples">samples of the window before the trigger</param>
    public sealed record Footprint(double[] Amplitude, double[] LatencyMs, double[] Noise, bool[] Significant, double[]?[] Average,
        double[]?[] Error, int PreSamples);

    /// <summary>A reconstructed neuron, in electrode units.</summary>
    /// <param name="HomeChannel">electrode whose spikes were the trigger</param>
    /// <param name="Group">their group in the classification, -1 without</param>
    /// <param name="Spikes">spikes of the unit; <see cref="Footprint"/> averages at most <see cref="ReconstructionSettings.MaxSpikes"/> of them</param>
    /// <param name="SomaChannel">electrode with the largest average</param>
    /// <param name="SomaRow">soma row, the amplitude-weighted centre of the soma's electrode and its neighbours</param>
    /// <param name="SomaCol">soma column</param>
    /// <param name="AmplitudeUv">amplitude on <paramref name="SomaChannel"/>, µV</param>
    /// <param name="Snr">that amplitude over the noise of the average</param>
    /// <param name="SomaChannels">electrodes that see the soma's spike at its own time</param>
    /// <param name="AxonChannels">electrodes reached later, in order of their latency</param>
    /// <param name="AxonParents">for each axon electrode, the one it was reached from: the nearest reached before</param>
    /// <param name="AxonPath">path length from the soma to each axon electrode along the tree, electrodes</param>
    /// <param name="AxonDelayMs">latency of each axon electrode after the soma's, ms</param>
    /// <param name="VelocityElectrodesPerMs">slope of path length over delay; NaN with fewer than 3 axon electrodes or no positive slope</param>
    /// <param name="MergedHomes">home electrodes of other units found to be this neuron</param>
    /// <param name="Footprint">the footprint</param>
    public sealed record NeuronMorphology(int HomeChannel, int Group, int Spikes, int SomaChannel, double SomaRow, double SomaCol,
        double AmplitudeUv, double Snr, int[] SomaChannels, int[] AxonChannels, int[] AxonParents, double[] AxonPath, double[] AxonDelayMs,
        double VelocityElectrodesPerMs, int[] MergedHomes, Footprint Footprint)
    {
        /// <summary>Path from the soma to the farthest axon electrode, electrodes.</summary>
        public double AxonLength => AxonPath.Length == 0 ? 0 : AxonPath.Max();

        /// <summary>
        /// Threshold the axon was found with, noise levels: raised above the settings' on a large
        /// array (<see cref="Reconstructor.AxonThreshold"/>).
        /// </summary>
        public double AxonThresholdSigma { get; init; } = double.NaN;

        /// <summary>Share of the unit's spikes on which each channel was reached (search on each spike); null otherwise.</summary>
        public double[]? Reached { get; init; }
    }

    /// <summary>Result of a reconstruction.</summary>
    public sealed class ReconstructionResult : IReconstructedMorphology
    {
        /// <summary>Settings.</summary>
        public required ReconstructionSettings Settings { get; init; }

        /// <summary>Electrode rows.</summary>
        public required int Rows { get; init; }

        /// <summary>Electrode columns.</summary>
        public required int Cols { get; init; }

        /// <summary>Sampling rate, Hz.</summary>
        public required double SamplingRate { get; init; }

        /// <summary>The neurons, largest first.</summary>
        public required IReadOnlyList<NeuronMorphology> Morphologies { get; init; }

        /// <summary>Units with enough spikes.</summary>
        public required int Units { get; init; }

        /// <summary>Units whose footprint had no electrode above the threshold.</summary>
        public required int Silent { get; init; }

        /// <inheritdoc />
        public IReadOnlyList<ReconstructedNeuron> Neurons => Morphologies.Select(n => new ReconstructedNeuron(n.SomaChannel, n.SomaRow, n.SomaCol,
            n.AmplitudeUv, n.Spikes, n.AxonChannels, n.AxonParents,
            n.VelocityElectrodesPerMs, n.AxonLength)).ToList();

        /// <inheritdoc />
        public string AlgorithmInfo => Settings.ToString();

        /// <summary>
        /// Median conduction velocity of the neurons that have one, electrodes per ms; NaN if none has.
        /// </summary>
        public double MedianVelocity
        {
            get
            {
                double[] v = Morphologies.Select(n => n.VelocityElectrodesPerMs).Where(double.IsFinite).Order().ToArray();
                return v.Length == 0 ? double.NaN : v.Length % 2 == 1 ? v[v.Length / 2] : (v[v.Length / 2 - 1] + v[v.Length / 2]) / 2;
            }
        }

        /// <summary>
        /// Electrode pitch that a conduction velocity in m/s would give for a measured one in electrodes per ms, µm.
        /// </summary>
        public static double PitchFor(double velocityMps, double electrodesPerMs) => velocityMps * 1000 / electrodesPerMs;
    }

    /// <summary>
    /// Reconstructs neurons from their electrical footprints: the signal of every electrode
    /// averaged around the spikes of a unit (spike-triggered average). The soma is where the
    /// average is largest; electrodes the spike reaches later trace the axon, each joined to the
    /// nearest electrode reached before it, and the slope of path length over delay is the
    /// conduction velocity. Units found on several electrodes (the same neuron detected near
    /// its soma and along its axon) are merged by their coincident spikes.
    /// </summary>
    public static class Reconstructor
    {
        private const int Chunk = 1 << 20;

        /// <summary>A unit: the spikes of one electrode (and group).</summary>
        internal sealed record Unit(int Home, int Group, long[] Peaks, long[] Averaged);

        /// <summary>Reconstruct.</summary>
        public static ReconstructionResult Reconstruct(SpikeInput input, ReconstructionSettings s, IProgress<int>? progress, CancellationToken cancel)
        {
            s.Validate();
            if (s.Method == ReconstructionMethod.Propagation) { return PropagationSearch.Reconstruct(input, s, progress, cancel); }
            int channels = input.Rows * input.Cols;
            double fs = input.SamplingRate;
            int pre = (int)Math.Round(s.BeforeMs * fs / 1000), post = (int)Math.Round(s.AfterMs * fs / 1000);

            Unit[] units = Units(input, s);
            if (s.AlignToTrough)
            {
                Parallel.For(0, units.Length, new ParallelOptions { CancellationToken = cancel }, u => units[u] = AlignToTrough(units[u], input, fs));
            }
            // Channels each unit's footprint covers.
            bool[][] covers = units.Select(u => Enumerable.Range(0, channels).Select(ch => Covered(input, s, u.Home, ch)).ToArray()).ToArray();

            // Units in batches whose sums fit in MaxWorkingBytes: on a large array every unit's
            // sums on every electrode would not. Each batch reads the recording once more.
            long perChannel = (long)(pre + post + 1) * 2 * sizeof(double);
            var batches = new List<List<int>>();
            long used = 0;
            for (int u = 0; u < units.Length; ++u)
            {
                long bytes = covers[u].Count(c => c) * perChannel;
                if (batches.Count == 0 || used + bytes > MaxWorkingBytes) { batches.Add(new List<int>()); used = 0; }
                batches[^1].Add(u);
                used += bytes;
            }

            var sums = units.Select(u => new double[]?[channels]).ToArray();
            var squares = units.Select(u => new double[]?[channels]).ToArray();
            var counts = units.Select(u => new int[channels]).ToArray();
            var found = new List<NeuronMorphology>();
            int silent = 0, done = 0, steps = Math.Max(1, batches.Count * channels);
            foreach (List<int> batch in batches)
            {
                int[][] unitsOf = Enumerable.Range(0, channels).Select(ch => batch.Where(u => covers[u][ch]).ToArray()).ToArray();
                Parallel.For(0, channels, new ParallelOptions { CancellationToken = cancel }, ch =>
                {
                    Accumulate(input, ch, unitsOf[ch], units, pre, post, sums, squares, counts, cancel);
                    int d = Interlocked.Increment(ref done);
                    progress?.Report((int)(90L * d / steps));
                });
                foreach (int u in batch)
                {
                    Footprint fp = Average(sums[u], squares[u], counts[u], pre, fs, s.ThresholdSigma);
                    sums[u] = squares[u] = Array.Empty<double[]?>();
                    NeuronMorphology? n = Describe(units[u], fp, input, s, fs);
                    if (n == null) { ++silent; } else { found.Add(n with { Footprint = Pruned(n.Footprint) }); }
                }
            }
            progress?.Report(95);
            List<NeuronMorphology> neurons = Merge(found, units, input, s, fs);
            progress?.Report(100);
            return new ReconstructionResult
            {
                Settings = s, Rows = input.Rows, Cols = input.Cols, SamplingRate = fs,
                Morphologies = neurons.OrderByDescending(n => n.AmplitudeUv).ToList(), Units = units.Length, Silent = silent,
            };
        }

        /// <summary>Most memory the sums of one batch of units take, bytes.</summary>
        public const long MaxWorkingBytes = 512L * 1024 * 1024;

        /// <summary>
        /// A footprint keeping the averages of the electrodes above the threshold only, and no
        /// noise of the averages: what is shown once a neuron has been described.
        /// </summary>
        private static Footprint Pruned(Footprint fp)
        {
            var average = new double[]?[fp.Average.Length];
            for (int ch = 0; ch < average.Length; ++ch) { if (fp.Significant[ch]) { average[ch] = fp.Average[ch]; } }
            return fp with { Average = average, Error = new double[]?[fp.Error.Length] };
        }

        /// <summary>Spikes grouped by electrode (and group), those with enough spikes; the spikes to average spread evenly over them.</summary>
        internal static Unit[] Units(SpikeInput input, ReconstructionSettings s)
        {
            bool groups = s.UseGroups && input.Groups != null;
            return Enumerable.Range(0, input.Peaks.Length)
                .Where(i => !groups || input.Groups![i] >= 0)
                .GroupBy(i => (input.Channels[i], groups ? input.Groups![i] : -1))
                .Select(g =>
                {
                    long[] peaks = g.Select(i => input.Peaks[i]).Order().ToArray();
                    long[] averaged = peaks.Length <= s.MaxSpikes ? peaks
                        : Enumerable.Range(0, s.MaxSpikes).Select(k => peaks[(int)((long)k * peaks.Length / s.MaxSpikes)]).ToArray();
                    return new Unit(g.Key.Item1, g.Key.Item2, peaks, averaged);
                })
                .Where(u => u.Peaks.Length >= s.MinSpikes)
                .OrderBy(u => u.Home).ThenBy(u => u.Group).ToArray();
        }

        /// <summary>Half-width of the span a trigger is moved within to its trough, s.</summary>
        public const double AlignS = 0.0005;

        /// <summary>
        /// Each spike averaged moved to the lowest sample of its electrode within
        /// <see cref="AlignS"/>: a detector may mark either phase of a spike, and averaging
        /// both would blur the footprint.
        /// </summary>
        internal static Unit AlignToTrough(Unit unit, SpikeInput input, double fs)
        {
            int half = Math.Max(1, (int)Math.Round(AlignS * fs));
            var aligned = new long[unit.Averaged.Length];
            for (int i = 0; i < aligned.Length; ++i)
            {
                long p = unit.Averaged[i];
                aligned[i] = p;
                if (p - half < 0 || p + half >= input.Samples) { continue; }
                double[]? x = input.Read(unit.Home, p - half, 2 * half + 1);
                if (x == null) { continue; }
                int low = half;
                for (int j = 0; j < x.Length; ++j) { if (x[j] < x[low]) { low = j; } }
                aligned[i] = p - half + low;
            }
            Array.Sort(aligned);
            return unit with { Averaged = aligned };
        }

        /// <summary>Whether a unit of electrode <paramref name="home"/> is averaged on <paramref name="ch"/>.</summary>
        internal static bool Covered(SpikeInput input, ReconstructionSettings s, int home, int ch)
        {
            int hr = home / input.Cols, hc = home % input.Cols, r = ch / input.Cols, c = ch % input.Cols;
            if (!SameBlock(s, hr, hc, r, c)) { return false; }
            return s.RadiusElectrodes == 0 || (r - hr) * (r - hr) + (c - hc) * (c - hc) <= s.RadiusElectrodes * s.RadiusElectrodes;
        }

        private static bool SameBlock(ReconstructionSettings s, int r1, int c1, int r2, int c2) =>
            s.BlockRows <= 0 || s.BlockCols <= 0 || (r1 / s.BlockRows == r2 / s.BlockRows && c1 / s.BlockCols == c2 / s.BlockCols);

        /// <summary>
        /// Add the channel's signal (and its square) around the spikes of each unit it serves, chunk by chunk.
        /// </summary>
        private static void Accumulate(SpikeInput input, int ch, int[] serve, Unit[] units, int pre, int post,
            double[]?[][] sums, double[]?[][] squares, int[][] counts, CancellationToken cancel)
        {
            if (serve.Length == 0) { return; }
            int window = pre + post + 1;
            var first = new int[serve.Length];
            for (long a = 0; a < input.Samples; a += Chunk)
            {
                cancel.ThrowIfCancellationRequested();
                long b = Math.Min(input.Samples, a + Chunk);
                long from = Math.Max(0, a - pre), to = Math.Min(input.Samples, b + post);
                double[]? x = input.Read(ch, from, (int)(to - from));
                if (x == null) { continue; }
                for (int k = 0; k < serve.Length; ++k)
                {
                    int u = serve[k];
                    long[] peaks = units[u].Averaged;
                    double[]? sum = sums[u][ch], sq = squares[u][ch];
                    int i = first[k];
                    for (; i < peaks.Length && peaks[i] < b; ++i)
                    {
                        long p = peaks[i];
                        if (p < a || p - pre < from || p + post >= to) { continue; }
                        sum ??= sums[u][ch] = new double[window];
                        sq ??= squares[u][ch] = new double[window];
                        int offset = (int)(p - pre - from);
                        for (int j = 0; j < window; ++j)
                        {
                            double v = x[offset + j];
                            sum[j] += v;
                            sq[j] += v * v;
                        }
                        ++counts[u][ch];
                    }
                    first[k] = i;
                }
            }
        }

        /// <summary>
        /// The averages, their amplitudes and latencies, and which stand out of the noise. The
        /// noise of the average at a sample is the spread of the spikes there over √spikes: a
        /// time where other neurons' spikes fall at random is noisier, so their chance
        /// coincidences do not pass for the unit's own signal.
        /// </summary>
        private static Footprint Average(double[]?[] sums, double[]?[] squares, int[] counts, int pre, double fs, double threshold)
        {
            int channels = sums.Length;
            var amp = Enumerable.Repeat(double.NaN, channels).ToArray();
            var lat = Enumerable.Repeat(double.NaN, channels).ToArray();
            var noise = Enumerable.Repeat(double.NaN, channels).ToArray();
            var sig = new bool[channels];
            var avg = new double[]?[channels];
            var err = new double[]?[channels];
            for (int ch = 0; ch < channels; ++ch)
            {
                if (sums[ch] is not { } sum || squares[ch] is not { } sq || counts[ch] < 2) { continue; }
                int n = counts[ch];
                var w = new double[sum.Length];
                var se = new double[sum.Length];
                int best = 0;
                for (int j = 0; j < w.Length; ++j)
                {
                    w[j] = sum[j] / n;
                    se[j] = Math.Sqrt(Math.Max(0, (sq[j] - n * w[j] * w[j]) / (n - 1)) / n);
                    if (Math.Abs(w[j]) * se[best] > Math.Abs(w[best]) * se[j]) { best = j; }
                }
                avg[ch] = w;
                err[ch] = se;
                amp[ch] = Math.Abs(w[best]);
                lat[ch] = (Peak(w, best) - pre) * 1000 / fs;
                noise[ch] = se[best];
                sig[ch] = amp[ch] > threshold * noise[ch];
            }
            return new Footprint(amp, lat, noise, sig, avg, err, pre);
        }

        /// <summary>Position of an extremum between samples, from the parabola through it and its neighbours.</summary>
        internal static double Peak(double[] w, int i)
        {
            if (i <= 0 || i >= w.Length - 1) { return i; }
            double a = w[i - 1], b = w[i], c = w[i + 1];
            double d = a - 2 * b + c;
            return d == 0 ? i : i + Math.Clamp(0.5 * (a - c) / d, -0.5, 0.5);
        }

        /// <summary>
        /// The axon's spike left on an electrode must be at least this part of the soma's spike
        /// there: near the soma, what is left of a mixture of soma, initial segment and dendrites
        /// is not taken for axon.
        /// </summary>
        public const double SomaDominance = 0.25;

        /// <summary>
        /// Largest shift of the soma's spike its slope takes away, s: about the lead of the
        /// initial segment; larger would take the axon's own spike near the soma away too.
        /// </summary>
        public const double MaxShiftS = 0.0001;

        /// <summary>An axon electrode whose neighbour sees the same spike at the same time this many times larger is beside the axon.</summary>
        public const double LateralRatio = 3;

        /// <summary>Soma and axon of a unit's footprint; null if no electrode stands out.</summary>
        private static NeuronMorphology? Describe(Unit unit, Footprint fp, SpikeInput input, ReconstructionSettings s, double fs)
        {
            int cols = input.Cols, channels = fp.Amplitude.Length;
            int soma = -1;
            for (int ch = 0; ch < channels; ++ch)
            {
                if (fp.Significant[ch] && (soma < 0 || fp.Amplitude[ch] > fp.Amplitude[soma])) { soma = ch; }
            }
            if (soma < 0) { return null; }
            int sr = soma / cols, sc = soma % cols;
            double t0 = fp.LatencyMs[soma];
            // The soma's own spike reaches its neighbours at once; a sample of tolerance for the latency's noise.
            double tolerance = Math.Max(1000 / fs, 0.05);

            // On each electrode, the soma's waveform scaled to fit it (over the soma's spike) is
            // taken away: what stands out of the noise later is the axon's spike. An electrode
            // with nothing left belongs to the soma. Near the soma, where its spike swamps the
            // axon's, the axon is still found.
            double[] template = fp.Average[soma]!;
            int somaAt = (int)Math.Round(fp.PreSamples + t0 * fs / 1000);
            int tFrom = Math.Max(0, somaAt - (int)Math.Round(0.0005 * fs)), tTo = Math.Min(template.Length - 1, somaAt + (int)Math.Round(0.001 * fs));
            // The template's slope too: a soma's spike that reaches an electrode a little earlier or
            // later (a mixture of soma, initial segment and dendrites seen from elsewhere) is
            // template + shift × slope, and is taken away whole instead of leaving a tail.
            var slope = new double[template.Length];
            for (int k = 1; k < template.Length - 1; ++k) { slope[k] = (template[k + 1] - template[k - 1]) / 2; }
            double tt = 0, td = 0, dd = 0;
            for (int k = tFrom; k <= tTo; ++k) { tt += template[k] * template[k]; td += template[k] * slope[k]; dd += slope[k] * slope[k]; }
            double det = tt * dd - td * td;
            int later = somaAt + (int)Math.Ceiling(tolerance * fs / 1000);
            // Every averaged electrode and every later sample is a chance for noise to pass the
            // threshold: on a large array some would. The axon's threshold rises with their number.
            int searched = fp.Average.Count(a => a != null) * Math.Max(1, template.Length - 1 - later);
            double axonThreshold = AxonThreshold(s, searched, unit.Averaged.Length);
            var somaChannels = new List<int> { soma };
            var axon = new List<int>();
            var axonLatency = new Dictionary<int, double>();
            var somaShare = new Dictionary<int, double> { [soma] = 1 };
            // Whether the axon's spike is larger than the soma's on an electrode: where it is not,
            // the soma's, taken away imperfectly, shifts the axon's delay.
            var axonClear = new Dictionary<int, bool>();
            var axonAmplitude = new Dictionary<int, double>();
            double templatePeak = template.Max(Math.Abs);
            for (int ch = 0; ch < channels; ++ch)
            {
                if (!fp.Significant[ch] || ch == soma) { continue; }
                double[] w = fp.Average[ch]!, e = fp.Error[ch]!;
                double wt = 0, wd = 0;
                for (int k = tFrom; k <= tTo; ++k) { wt += w[k] * template[k]; wd += w[k] * slope[k]; }
                double alpha, beta = 0;
                if (det > 1e-9 * tt * dd)
                {
                    alpha = (wt * dd - wd * td) / det;
                    beta = (wd * tt - wt * td) / det;
                    // No more than a small shift: beyond it, it is not the soma's spike arriving late.
                    double most = MaxShiftS * fs * Math.Abs(alpha);
                    if (Math.Abs(beta) > most)
                    {
                        beta = Math.Sign(beta) * most;
                        alpha = (wt - beta * td) / tt;
                    }
                }
                else { alpha = tt > 0 ? wt / tt : 0; }
                somaShare[ch] = alpha;
                var residual = new double[w.Length];
                int best = -1;
                double bestT = 0;
                for (int j = 0; j < w.Length; ++j)
                {
                    residual[j] = w[j] - alpha * template[j] - beta * slope[j];
                    double t = e[j] > 0 ? Math.Abs(residual[j]) / e[j] : 0;
                    if (j > later && t > bestT) { bestT = t; best = j; }
                }
                if (best >= 0 && bestT > axonThreshold && Math.Abs(residual[best]) >= SomaDominance * Math.Abs(alpha) * templatePeak)
                {
                    axon.Add(ch);
                    axonLatency[ch] = (Peak(residual, best) - fp.PreSamples) * 1000 / fs;
                    axonClear[ch] = Math.Abs(residual[best]) > Math.Abs(alpha) * templatePeak;
                    axonAmplitude[ch] = Math.Abs(residual[best]);
                }
                else if (alpha > 0) { somaChannels.Add(ch); }
            }

            // An electrode beside the axon sees its spike too, at the same time as the electrode
            // on it but several times smaller: it is not the axon's own path, and following it
            // would zigzag the path and overstate the velocity.
            double same = Math.Max(2 * 1000 / fs, 0.1);
            int[] found = axon.ToArray();
            axon.RemoveAll(ch => found.Any(o => o != ch
                && Math.Abs(o / cols - ch / cols) <= 1 && Math.Abs(o % cols - ch % cols) <= 1
                && axonAmplitude[o] >= LateralRatio * axonAmplitude[ch]
                && Math.Abs(axonLatency[o] - axonLatency[ch]) <= same));

            // Soma position: centre of the soma electrode and its neighbours, each weighted by the soma's share of its signal.
            double wsum = 0, rsum = 0, csum = 0;
            foreach ((int ch, double share) in somaShare)
            {
                int r = ch / cols, c = ch % cols;
                if (Math.Abs(r - sr) > 1 || Math.Abs(c - sc) > 1 || share <= 0) { continue; }
                wsum += share; rsum += share * r; csum += share * c;
            }
            double somaRow = rsum / wsum, somaCol = csum / wsum;

            // An electrode farther than the largest gap from the soma and from every other axon
            // electrode is noise: an axon runs on, it does not stand alone. A run of them is kept
            // even where a hole separates it from the soma, so one electrode missed near the soma
            // does not lose the rest of the axon.
            if (s.MaxGapElectrodes > 0)
            {
                double gap2 = s.MaxGapElectrodes * s.MaxGapElectrodes;
                double Dist2(double r1, double c1, double r2, double c2) => (r1 - r2) * (r1 - r2) + (c1 - c2) * (c1 - c2);
                int[] candidates = axon.ToArray();
                axon.RemoveAll(ch => Dist2(ch / cols, ch % cols, somaRow, somaCol) > gap2
                    && !candidates.Any(o => o != ch && Dist2(ch / cols, ch % cols, o / cols, o % cols) <= gap2));
            }

            // Axon tree: in order of latency, each electrode joins the nearest reached before (the soma for the first ones).
            axon.Sort((a, b) => axonLatency[a].CompareTo(axonLatency[b]));
            var kept = new List<int>();
            var parents = new List<int>();
            var path = new List<double>();
            var delay = new List<double>();
            foreach (int ch in axon)
            {
                double r = ch / cols, c = ch % cols;
                int parent = soma;
                double best = Math.Sqrt((r - somaRow) * (r - somaRow) + (c - somaCol) * (c - somaCol));
                double from = 0;
                for (int j = 0; j < kept.Count; ++j)
                {
                    double pr = kept[j] / cols, pc = kept[j] % cols;
                    double d = Math.Sqrt((r - pr) * (r - pr) + (c - pc) * (c - pc));
                    if (d < best) { best = d; parent = kept[j]; from = path[j]; }
                }
                kept.Add(ch);
                parents.Add(parent);
                path.Add(from + best);
                delay.Add(axonLatency[ch] - t0);
            }

            // Velocity from the electrodes where the axon's spike outweighs the soma's.
            double velocity = TreeVelocity(kept.Select(ch => (double)(ch / cols)).ToArray(), kept.Select(ch => (double)(ch % cols)).ToArray(),
                parents.Select(p => kept.IndexOf(p)).ToArray(), path.ToArray(), delay.ToArray(), kept.Select(ch => axonClear[ch]).ToArray());

            return new NeuronMorphology(unit.Home, unit.Group, unit.Peaks.Length, soma, somaRow, somaCol, fp.Amplitude[soma],
                fp.Amplitude[soma] / fp.Noise[soma], somaChannels.ToArray(), kept.ToArray(), parents.ToArray(), path.ToArray(), delay.ToArray(),
                velocity, Array.Empty<int>(), fp) { AxonThresholdSigma = axonThreshold };
        }

        /// <summary>
        /// Threshold of the axon's spike, noise levels of the average: <see cref="ReconstructionSettings.ThresholdSigma"/>,
        /// or higher, so that among <paramref name="tests"/> samples of noise averaged over
        /// <paramref name="spikes"/> spikes the expected number passing it is
        /// <see cref="ReconstructionSettings.FalseAxonElectrodes"/> (Student's t with spikes − 1
        /// degrees of freedom, two-sided, Bonferroni).
        /// </summary>
        public static double AxonThreshold(ReconstructionSettings s, int tests, int spikes)
        {
            if (!(s.FalseAxonElectrodes > 0) || tests < 1 || spikes < 3) { return s.ThresholdSigma; }
            double p = Math.Min(0.5, s.FalseAxonElectrodes / tests / 2);
            return Math.Max(s.ThresholdSigma, StudentQuantile(1 - p, spikes - 1));
        }

        /// <summary>Quantile of the standard normal distribution (Acklam's rational approximation, relative error below 1.2e-9).</summary>
        public static double NormalQuantile(double p)
        {
            if (p <= 0) { return double.NegativeInfinity; }
            if (p >= 1) { return double.PositiveInfinity; }
            double[] a = { -3.969683028665376e+01, 2.209460984245205e+02, -2.759285104469687e+02, 1.383577518672690e+02, -3.066479806614716e+01, 2.506628277459239e+00 };
            double[] b = { -5.447609879822406e+01, 1.615858368580409e+02, -1.556989798598866e+02, 6.680131188771972e+01, -1.328068155288572e+01 };
            double[] c = { -7.784894002430293e-03, -3.223964580411365e-01, -2.400758277161838e+00, -2.549732539343734e+00, 4.374664141464968e+00, 2.938163982698783e+00 };
            double[] d = { 7.784695709041462e-03, 3.224671290700398e-01, 2.445134137142996e+00, 3.754408661907416e+00 };
            const double low = 0.02425;
            if (p < low)
            {
                double q = Math.Sqrt(-2 * Math.Log(p));
                return (((((c[0] * q + c[1]) * q + c[2]) * q + c[3]) * q + c[4]) * q + c[5]) / ((((d[0] * q + d[1]) * q + d[2]) * q + d[3]) * q + 1);
            }
            if (p > 1 - low)
            {
                double q = Math.Sqrt(-2 * Math.Log(1 - p));
                return -(((((c[0] * q + c[1]) * q + c[2]) * q + c[3]) * q + c[4]) * q + c[5]) / ((((d[0] * q + d[1]) * q + d[2]) * q + d[3]) * q + 1);
            }
            double r = p - 0.5, s2 = r * r;
            return (((((a[0] * s2 + a[1]) * s2 + a[2]) * s2 + a[3]) * s2 + a[4]) * s2 + a[5]) * r / (((((b[0] * s2 + b[1]) * s2 + b[2]) * s2 + b[3]) * s2 + b[4]) * s2 + 1);
        }

        /// <summary>
        /// Quantile of Student's t distribution with <paramref name="df"/> degrees of freedom,
        /// from the normal one by the Cornish–Fisher expansion (Abramowitz &amp; Stegun 26.7.5);
        /// within about 1 % in the far tail for 10 or more degrees of freedom.
        /// </summary>
        public static double StudentQuantile(double p, int df)
        {
            double z = NormalQuantile(p), z2 = z * z, v = df;
            return z
                + z * (z2 + 1) / (4 * v)
                + z * ((5 * z2 + 16) * z2 + 3) / (96 * v * v)
                + z * (((3 * z2 + 19) * z2 + 17) * z2 - 15) / (384 * v * v * v)
                + z * ((((79 * z2 + 776) * z2 + 1482) * z2 - 1920) * z2 - 945) / (92160 * v * v * v * v);
        }

        /// <summary>Shortest straight distance between two axon electrodes whose delays give a slope, electrodes.</summary>
        public const double MinPairDistance = 2;

        /// <summary>
        /// Electrodes per ms along an axon tree: the median, over pairs of electrodes one of which
        /// the spike reaches through the other (an ancestor in the tree) and at least
        /// <see cref="MinPairDistance"/> apart, of their straight distance over their delay
        /// (Theil–Sen). The straight distance, unlike the path from electrode to electrode, does
        /// not zigzag around the axon running between the electrodes. Only electrodes marked
        /// <paramref name="use"/> count. NaN as <see cref="Velocity"/>.
        /// </summary>
        /// <param name="rows">row of each electrode</param>
        /// <param name="cols">column of each electrode</param>
        /// <param name="parents">index of each one's parent, -1 for the soma</param>
        /// <param name="path">path from the soma, electrodes</param>
        /// <param name="delayMs">delay after the soma, ms</param>
        /// <param name="use">which electrodes count</param>
        public static double TreeVelocity(double[] rows, double[] cols, int[] parents, double[] path, double[] delayMs, bool[] use)
        {
            int[] idx = Enumerable.Range(0, rows.Length).Where(i => use[i]).ToArray();
            if (idx.Length < 3 || idx.Max(i => path[i]) - idx.Min(i => path[i]) < MinVelocitySpan) { return double.NaN; }
            var slopes = new List<double>();
            foreach (int j in idx)
            {
                for (int a = parents[j]; a >= 0; a = parents[a])
                {
                    if (!use[a]) { continue; }
                    double d = Math.Sqrt((rows[j] - rows[a]) * (rows[j] - rows[a]) + (cols[j] - cols[a]) * (cols[j] - cols[a]));
                    if (d >= MinPairDistance) { slopes.Add((delayMs[j] - delayMs[a]) / d); }
                }
            }
            if (slopes.Count == 0) { return double.NaN; }
            slopes.Sort();
            double median = slopes.Count % 2 == 1 ? slopes[slopes.Count / 2] : (slopes[slopes.Count / 2 - 1] + slopes[slopes.Count / 2]) / 2;
            return median > 0 ? 1 / median : double.NaN;
        }

        /// <summary>Shortest span of path lengths a velocity is measured over, electrodes.</summary>
        public const double MinVelocitySpan = 3;

        /// <summary>
        /// Electrodes per ms: path length over delay, by the median of the slopes between pairs
        /// of axon electrodes at least an electrode apart along the path (Theil–Sen), so a stray
        /// electrode does not tilt it; NaN with fewer than 3 electrodes, a span of path below
        /// <see cref="MinVelocitySpan"/>, or no positive slope.
        /// </summary>
        public static double Velocity(double[] path, double[] delayMs)
        {
            int n = path.Length;
            if (n < 3 || path.Max() - path.Min() < MinVelocitySpan) { return double.NaN; }
            var slopes = new List<double>();
            for (int i = 0; i < n; ++i)
            {
                for (int j = i + 1; j < n; ++j)
                {
                    double dx = path[j] - path[i];
                    if (Math.Abs(dx) >= 1) { slopes.Add((delayMs[j] - delayMs[i]) / dx); }
                }
            }
            if (slopes.Count == 0) { return double.NaN; }
            slopes.Sort();
            double median = slopes.Count % 2 == 1 ? slopes[slopes.Count / 2] : (slopes[slopes.Count / 2 - 1] + slopes[slopes.Count / 2]) / 2;
            return median > 0 ? 1 / median : double.NaN;   // ms per electrode → electrodes per ms
        }

        /// <summary>
        /// Units with their somata on the same or neighbouring electrodes whose spikes come
        /// together, at the delay one's footprint shows on the other's electrode, are one neuron;
        /// so are units with the same soma (<see cref="ReconstructionSettings.SameSomaElectrodes"/>),
        /// whose spikes are parts of one neuron's: it keeps the footprint with the best signal to
        /// noise.
        /// </summary>
        internal static List<NeuronMorphology> Merge(List<NeuronMorphology> found, Unit[] units, SpikeInput input, ReconstructionSettings s, double fs)
        {
            int n = found.Count, cols = input.Cols;
            var parent = Enumerable.Range(0, n).ToArray();
            int Root(int i) { while (parent[i] != i) { i = parent[i] = parent[parent[i]]; } return i; }
            var peaksOf = found.Select(f => units.First(u => u.Home == f.HomeChannel && u.Group == f.Group).Peaks).ToArray();
            long tolerance = Math.Max(2, (long)Math.Round(0.0003 * fs));
            long refractory = Math.Max(1, (long)Math.Round(RefractoryMs * fs / 1000));
            long maxLag = (long)Math.Round((s.BeforeMs + s.AfterMs) * fs / 1000);

            for (int a = 0; a < n; ++a)
            {
                for (int b = a + 1; b < n; ++b)
                {
                    if (Root(a) == Root(b)) { continue; }
                    NeuronMorphology x = found[a], y = found[b];
                    if (Math.Abs(x.SomaChannel / cols - y.SomaChannel / cols) > 1 || Math.Abs(x.SomaChannel % cols - y.SomaChannel % cols) > 1) { continue; }
                    double apart = Math.Sqrt((x.SomaRow - y.SomaRow) * (x.SomaRow - y.SomaRow) + (x.SomaCol - y.SomaCol) * (x.SomaCol - y.SomaCol));
                    if (x.SomaChannel == y.SomaChannel && apart < s.SameSomaElectrodes &&
                        Violations(peaksOf[a], peaksOf[b], refractory) <= RefractoryShare * Math.Min(peaksOf[a].Length, peaksOf[b].Length))
                    {
                        parent[Root(a)] = Root(b);
                        continue;
                    }
                    int together = Coincident(peaksOf[a], peaksOf[b], maxLag, tolerance);
                    if (together >= s.SameNeuronShare * Math.Min(peaksOf[a].Length, peaksOf[b].Length))
                    {
                        parent[Root(a)] = Root(b);
                    }
                }
            }
            return Enumerable.Range(0, n).GroupBy(Root).Select(g =>
            {
                NeuronMorphology best = g.Select(i => found[i]).MaxBy(f => f.Snr)!;
                return best with { MergedHomes = g.Select(i => found[i]).Where(f => f != best).Select(f => f.HomeChannel).Distinct().Order().ToArray() };
            }).ToList();
        }

        /// <summary>Spikes of one neuron never come closer than this, ms.</summary>
        public const double RefractoryMs = 1.5;

        /// <summary>Spikes of two units closer than the refractory period, of the smaller one's, that one neuron's may still have (misplaced peaks).</summary>
        public const double RefractoryShare = 0.01;

        /// <summary>Pairs of a spike of <paramref name="a"/> and one of <paramref name="b"/> (both sorted) less than <paramref name="refractory"/> samples apart.</summary>
        public static int Violations(long[] a, long[] b, long refractory)
        {
            int count = 0, first = 0;
            foreach (long t in a)
            {
                while (first < b.Length && b[first] <= t - refractory) { ++first; }
                for (int j = first; j < b.Length && b[j] < t + refractory; ++j) { ++count; }
            }
            return count;
        }

        /// <summary>
        /// Pairs of spikes of <paramref name="a"/> and <paramref name="b"/> (both sorted) at the
        /// most common delay within ±<paramref name="maxLag"/>: the largest count of delays b − a
        /// within any span of 2·<paramref name="tolerance"/> samples (the peak of their cross-correlogram).
        /// </summary>
        public static int Coincident(long[] a, long[] b, long maxLag, long tolerance)
        {
            var lags = new List<long>();
            int first = 0;
            foreach (long t in a)
            {
                while (first < b.Length && b[first] < t - maxLag) { ++first; }
                for (int j = first; j < b.Length && b[j] <= t + maxLag; ++j) { lags.Add(b[j] - t); }
            }
            lags.Sort();
            int best = 0;
            for (int lo = 0, hi = 0; hi < lags.Count; ++hi)
            {
                while (lags[hi] - lags[lo] > 2 * tolerance) { ++lo; }
                best = Math.Max(best, hi - lo + 1);
            }
            return best;
        }
    }
}
