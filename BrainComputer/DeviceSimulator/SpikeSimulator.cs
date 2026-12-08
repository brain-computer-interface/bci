using System.Globalization;

namespace DeviceSimulator
{
    /// <summary>
    /// Makes a recording: on each electrode white Gaussian noise, a slow LFP and the spikes of
    /// a few neurons, each with its own waveform (a negative trough followed by a smaller
    /// positive repolarization), firing as a Poisson process with a refractory period. Either
    /// each electrode has neurons of its own, or neurons are placed over the array, each seen by
    /// the electrodes near its soma and along its axon (<see cref="SimulatorSettings.Neurons"/>).
    /// </summary>
    public static class SpikeSimulator
    {
        /// <summary>Neurons do not fire again within this time, s.</summary>
        public const double RefractoryS = 0.002;

        /// <summary>Waveform extent before the trough, s.</summary>
        public const double BeforeS = 0.001;

        /// <summary>Waveform extent after the trough, s.</summary>
        public const double AfterS = 0.002;

        /// <summary>Spike amplitude varies by up to this fraction around the neuron's own.</summary>
        public const double AmplitudeJitter = 0.1;

        /// <summary>Kinds of neuron (<see cref="SimulatorSettings.NeuronTypes"/>).</summary>
        public static readonly string[] TypeNames = { "narrow", "broad", "triphasic", "slow repolarization", "strong repolarization", "very broad" };

        /// <summary>Number of kinds of neuron.</summary>
        public const int TypeCount = 6;

        /// <summary>Each shape parameter of a kind varies by up to this fraction between neurons.</summary>
        public const double TypeJitter = 0.1;

        /// <summary>Shape of a kind of neuron.</summary>
        /// <param name="Width">trough half-width parameter, s</param>
        /// <param name="RepolDelay">repolarization peak after the trough, s</param>
        /// <param name="RepolWidth">repolarization width, s</param>
        /// <param name="Repol">repolarization height, part of the trough depth</param>
        /// <param name="Pre">positive peak before the trough (axonal, triphasic), part of the trough depth</param>
        private readonly record struct Shape(double Width, double RepolDelay, double RepolWidth, double Repol, double Pre);

        private static readonly Shape[] Shapes =
        {
            new(0.00008, 0.00025, 0.00015, 0.6, 0),     // narrow: fast-spiking, interneuron-like
            new(0.00022, 0.00055, 0.00045, 0.25, 0),    // broad: regular-spiking, pyramidal-like
            new(0.0001, 0.00035, 0.00025, 0.3, 0.4),    // triphasic: positive peak first, axonal
            new(0.00015, 0.0008, 0.0006, 0.15, 0),      // slow, shallow repolarization
            new(0.00012, 0.0004, 0.0003, 0.8, 0),       // strong repolarization
            new(0.00035, 0.0009, 0.0006, 0.35, 0),      // very broad
        };

        private const int Block = 1 << 16;

        /// <summary>One neuron of an electrode.</summary>
        /// <param name="Waveform">waveform, trough = -1</param>
        /// <param name="Trough">trough sample within the waveform</param>
        /// <param name="Amplitude">trough amplitude, µV</param>
        /// <param name="Type">kind, -1 for a random waveform</param>
        internal sealed record Unit(double[] Waveform, int Trough, double Amplitude, int Type);

        internal readonly record struct Spike(long Start, int Unit, double Amplitude);

        /// <summary>A waveform added to an electrode's signal; it may start before or end after the recording.</summary>
        internal readonly record struct Event(long Start, double[] Waveform, double Amplitude);

        /// <summary>
        /// Distance from the soma at which its spike falls to half, µm: amplitude
        /// A / (1 + (d / this)²), d measured in the electrode plane.
        /// </summary>
        public const double SomaFalloffUm = 30;

        /// <summary>Distance from the axon (or a dendrite) at which its signal falls to half, µm.</summary>
        public const double AxonFalloffUm = 10;

        /// <summary>Spike of the axon initial segment, part of the soma's amplitude.</summary>
        public const double AisAmplitudeRatio = 0.5;

        /// <summary>The spike starts in the axon initial segment this long before the soma's trough, s.</summary>
        public const double AisLeadS = 0.0001;

        /// <summary>Return current of a dendrite, part of the soma's amplitude (its waveform upside down).</summary>
        public const double DendriteAmplitudeRatio = 0.15;

        /// <summary>Electrodes get no part of a spike smaller than this, µV.</summary>
        private const double SmallestUv = 0.2;

        /// <summary>Axonal waveform extent before and after its trough, s.</summary>
        private const double AxonBeforeS = 0.0005, AxonAfterS = 0.0007;

        /// <summary>
        /// Make the recording.
        /// </summary>
        /// <param name="s">settings; validated here</param>
        /// <param name="progress">0..100, or null</param>
        /// <param name="cancel">cancellation: throws <see cref="OperationCanceledException"/></param>
        public static SimulatedRecording Record(SimulatorSettings s, IProgress<int>? progress, CancellationToken cancel)
        {
            s.Validate();
            return Record(s, null, null, progress, 0, cancel);
        }

        /// <summary>Most neurons of a culture a recording places over the array.</summary>
        public const int MaxCultureNeurons = 5000;

        /// <summary>
        /// Record a culture: it runs for the recording's duration, and every spike of each of its
        /// neurons on the lowest layer (those that lie on the array) becomes that neuron's spike in
        /// the recording, somewhere within its millisecond. The neurons are where the culture has
        /// them, each with an axon, dendrites and a waveform as <see cref="SpreadNeurons"/> gives
        /// them; the axons conduct at the culture's velocity, so the delays along them are those
        /// of its synapses. The array and the velocity come from the culture; firing rate and
        /// network bursts are the culture's own, and the settings' are not used. The culture is
        /// changed: it has lived the recording's time.
        /// </summary>
        /// <param name="s">settings of the signal, neurons and trees; validated here</param>
        /// <param name="culture">the culture</param>
        /// <param name="progress">0..100, or null</param>
        /// <param name="cancel">cancellation: throws <see cref="OperationCanceledException"/></param>
        public static SimulatedRecording Record(SimulatorSettings s, CultureNetwork culture, IProgress<int>? progress, CancellationToken cancel)
        {
            s = s with
            {
                Rows = culture.Rows,
                Cols = culture.Cols,
                VelocityMps = culture.Settings.VelocityElectrodesPerMs * s.PitchUm / 1000,
                Neurons = 0,
            };
            s.Validate();
            int[] on = Enumerable.Range(0, culture.NeuronCount).Where(i => culture.LayerOf(i) == 0).ToArray();
            if (on.Length > MaxCultureNeurons)
            {
                throw new ArgumentException($"The culture has {on.Length:N0} neurons on the array; a recording takes {MaxCultureNeurons:N0} at most.");
            }
            var index = new int[culture.NeuronCount];
            Array.Fill(index, -1);
            for (int k = 0; k < on.Length; ++k) { index[on[k]] = k; }
            var times = on.Select(_ => new List<long>()).ToArray();

            // The culture's time, a fifth of the progress.
            const int share = 20;
            long ms = (long)Math.Ceiling(s.DurationS * 1000);
            Action<int, long>? before = culture.NeuronFired;
            long start = culture.TimeMs;
            culture.NeuronFired = (i, t) =>
            {
                before?.Invoke(i, t);
                if (index[i] >= 0) { times[index[i]].Add(t - start); }
            };
            try
            {
                int reported = -1;
                for (long done = 0; done < ms;)
                {
                    cancel.ThrowIfCancellationRequested();
                    int step = (int)Math.Min(1000, ms - done);
                    culture.Advance(step);
                    done += step;
                    int pct = (int)(done * share / ms);
                    if (pct > reported) { reported = pct; progress?.Report(pct); }
                }
            }
            finally
            {
                culture.NeuronFired = before;
            }

            var drive = new CultureDrive(
                on.Select(i => Math.Clamp(culture.Row[i], -0.49, s.Rows - 0.51)).ToArray(),
                on.Select(i => Math.Clamp(culture.Col[i], -0.49, s.Cols - 0.51)).ToArray(),
                times);
            string source = string.Format(CultureInfo.InvariantCulture, "culture of {0} neurons ({1} on the array), from {2} ms: {3}",
                culture.NeuronCount, on.Length, start, culture.Settings);
            return Record(s with { Neurons = on.Length }, drive, new CultureSource(source, on), progress, share, cancel);
        }

        /// <summary>Neurons of a culture on the array, electrodes, and the times of their spikes, ms from the recording's start.</summary>
        private sealed record CultureDrive(double[] Rows, double[] Cols, List<long>[] TimesMs);

        private static SimulatedRecording Record(SimulatorSettings s, CultureDrive? drive, CultureSource? source,
            IProgress<int>? progress, int progressFrom, CancellationToken cancel)
        {
            int channels = s.Channels;
            long n = s.Samples;
            var raw = new ushort[channels][];
            var spikes = new List<(int Ch, long Peak, int Unit, int Type)>[channels];

            long blocksPerChannel = (n + Block - 1) / Block;
            long totalBlocks = blocksPerChannel * channels;
            long done = 0;
            int reported = -1;
            object progressLock = new();

            void BlockDone()
            {
                long d = Interlocked.Increment(ref done);
                int pct = progressFrom + (int)(d * (100 - progressFrom) / totalBlocks);
                lock (progressLock)
                {
                    if (pct > reported)
                    {
                        reported = pct;
                        progress?.Report(pct);
                    }
                }
            }

            var options = new ParallelOptions { CancellationToken = cancel };
            SimulatedNeuron[] neurons = Array.Empty<SimulatedNeuron>();
            if (s.Neurons > 0)
            {
                (neurons, List<Event>[] events) = SpreadNeurons(s, spikes, drive);
                Parallel.For(0, channels, options, ch =>
                {
                    var rnd = new Random(unchecked(s.Seed * 1_000_003 + ch * 7919 + 17));
                    raw[ch] = RecordChannel(s, rnd, events[ch], cancel, BlockDone);
                });
            }
            else
            {
                Parallel.For(0, channels, options, ch =>
                {
                    raw[ch] = RecordOwnNeurons(s, ch, cancel, BlockDone, out spikes[ch]);
                });
            }

            var all = spikes.SelectMany(l => l)
                .OrderBy(x => x.Peak).ThenBy(x => x.Ch).ThenBy(x => x.Unit).ToArray();
            var truth = new GroundTruth(all.Select(x => x.Ch).ToArray(), all.Select(x => x.Peak).ToArray(),
                all.Select(x => x.Unit).ToArray(), all.Select(x => x.Type).ToArray());
            return new SimulatedRecording(s, raw, truth, neurons, source);
        }

        /// <summary>A channel whose neurons no other channel sees.</summary>
        private static ushort[] RecordOwnNeurons(SimulatorSettings s, int ch, CancellationToken cancel, Action blockDone,
            out List<(int Ch, long Peak, int Unit, int Type)> truth)
        {
            // A generator per channel: the result does not depend on the order channels run in.
            var rnd = new Random(unchecked(s.Seed * 1_000_003 + ch * 7919 + 17));
            Unit[] units = Enumerable.Range(0, s.UnitsPerChannel)
                .Select(u => MakeUnit(rnd, s.SamplingRate, s.UnitsPerChannel == 1 ? s.SpikeAmplitudeUv
                    : s.SpikeAmplitudeUv * (1 - 0.5 * u / (s.UnitsPerChannel - 1)), s.NeuronTypes))
                .ToArray();
            List<Spike> spikes = FiringTimes(rnd, s, units, s.Samples);
            truth = spikes.Select(sp => (ch, sp.Start + units[sp.Unit].Trough, sp.Unit, units[sp.Unit].Type)).ToList();
            var events = spikes.Select(sp => new Event(sp.Start, units[sp.Unit].Waveform, sp.Amplitude)).ToList();
            return RecordChannel(s, rnd, events, cancel, blockDone);
        }

        /// <summary>
        /// Neurons over the array: each has a soma at a random place and an axon that leaves it
        /// in a random direction, bending slowly, and may branch; it may have dendrites and an
        /// axon initial segment. An electrode gets
        /// <list type="bullet">
        /// <item>the soma's spike, falling with distance (<see cref="SomaFalloffUm"/>);</item>
        /// <item>from each branch of the axon, the axonal spike of its nearest point, falling with
        /// distance from it (<see cref="AxonFalloffUm"/>), delayed by the path along the axon over
        /// the conduction velocity; along the initial segment it is larger
        /// (<see cref="AisAmplitudeRatio"/> of the soma's) and the spike starts there,
        /// <see cref="AisLeadS"/> before the soma's;</item>
        /// <item>from each dendrite, the return current of the soma's spike: its waveform upside
        /// down, <see cref="DendriteAmplitudeRatio"/> of its size, at the same time.</item>
        /// </list>
        /// </summary>
        /// <param name="s">settings</param>
        /// <param name="truth">filled: each spike at the electrode nearest to its soma</param>
        /// <param name="drive">a culture's neurons: their places and spikes instead of random ones; null for none</param>
        /// <returns>the neurons, and the waveforms each channel gets, ordered by start</returns>
        private static (SimulatedNeuron[] Neurons, List<Event>[] Events) SpreadNeurons(SimulatorSettings s,
            List<(int Ch, long Peak, int Unit, int Type)>[] truth, CultureDrive? drive)
        {
            var rnd = new Random(unchecked(s.Seed * 7_368_787 + 101));
            int cols = s.Cols, channels = s.Channels;
            for (int ch = 0; ch < channels; ++ch) { truth[ch] = new(); }
            var events = Enumerable.Range(0, channels).Select(_ => new List<Event>()).ToArray();
            var neurons = new SimulatedNeuron[s.Neurons];
            long[] bursts = BurstStarts(s);
            for (int i = 0; i < s.Neurons; ++i)
            {
                PlacedNeuron placed = Place(rnd, s, i, drive == null ? null : (drive.Rows[i], drive.Cols[i]));
                neurons[i] = placed.Neuron;
                Unit unit = placed.Unit;

                List<Spike> spikes;
                if (drive != null) { spikes = CultureTimes(rnd, s, unit, drive.TimesMs[i]); }
                else
                {
                    spikes = FiringTimes(rnd, s, new[] { unit }, s.Samples);
                    if (bursts.Length > 0) { spikes = WithBursts(s, i, unit, spikes, bursts); }
                }
                int home = placed.Home;
                truth[home].AddRange(spikes.Select(sp => (home, sp.Start + unit.Trough, i, unit.Type)));
                foreach (Part part in placed.Parts)
                {
                    events[part.Channel].AddRange(spikes.Select(sp => new Event(sp.Start + part.Offset, part.Waveform, sp.Amplitude * part.Factor)));
                }
            }
            foreach (List<Event> list in events) { list.Sort((a, b) => a.Start.CompareTo(b.Start)); }
            return (neurons, events);
        }

        /// <summary>What an electrode gets of each spike of a neuron: a waveform, starting this many samples after the spike's start, this part of its amplitude.</summary>
        internal readonly record struct Part(int Channel, int Offset, double[] Waveform, double Factor);

        /// <summary>A neuron over the array, its waveform, the electrode nearest its soma and what each electrode gets of its spikes.</summary>
        internal sealed record PlacedNeuron(SimulatedNeuron Neuron, Unit Unit, int Home, Part[] Parts);

        /// <summary>
        /// A neuron as <see cref="SpreadNeurons"/> describes it: its waveform, soma (at
        /// <paramref name="at"/>, row and column, or at random), axon and dendrites, and the
        /// parts of its spike each electrode gets, in electrode order: soma, dendrites, axon.
        /// </summary>
        internal static PlacedNeuron Place(Random rnd, SimulatorSettings s, int i, (double Row, double Col)? at)
        {
            double fs = s.SamplingRate, p = s.PitchUm;
            int rows = s.Rows, cols = s.Cols, channels = s.Channels;
            double step = Math.Min(0.1, 5 / p);   // electrodes
            double aisLength = s.AisLengthUm / p;
            double lead = s.AisLengthUm > 0 ? AisLeadS : 0;
            int axBefore = (int)Math.Ceiling(AxonBeforeS * fs), axAfter = (int)Math.Ceiling(AxonAfterS * fs);

            Unit unit = MakeUnit(rnd, fs, s.SpikeAmplitudeUv * (0.5 + 0.5 * rnd.NextDouble()), s.NeuronTypes);
            // Soma and trees in electrode units: column x, row y.
            double x0, y0;
            if (at is { } place) { x0 = place.Col; y0 = place.Row; }
            else { x0 = rnd.NextDouble() * (cols - 1); y0 = rnd.NextDouble() * (rows - 1); }
            double perMs = s.VelocityMps * 1000 / p;   // electrodes per ms
            if (s.VelocitySpread > 0) { perMs *= 1 + s.VelocitySpread * (2 * rnd.NextDouble() - 1); }
            var axon = new Tree();
            axon.Grow(rnd, -1, x0, y0, 2 * Math.PI * rnd.NextDouble(), s.AxonLengthUm / p, rows, cols, step, p,
                s.BranchesPerMm * step * p / 1000, depth: 0, withSoma: true);
            var dendrites = new Tree();
            for (int d = 0; d < s.Dendrites; ++d)
            {
                dendrites.Grow(rnd, -1, x0, y0, 2 * Math.PI * rnd.NextDouble(), s.DendriteLengthUm / p * (0.5 + 0.5 * rnd.NextDouble()),
                    rows, cols, step, p, 0, depth: 0, withSoma: false);
            }
            var neuron = new SimulatedNeuron(i, unit.Type, y0, x0, unit.Amplitude, axon.Points(), dendrites.Points(), perMs, s.AisLengthUm / p);
            int home = (int)Math.Round(y0) * cols + (int)Math.Round(x0);
            double[] inverted = unit.Waveform.Select(v => -v).ToArray();

            var parts = new List<Part>();
            for (int ch = 0; ch < channels; ++ch)
            {
                double ex = ch % cols, ey = ch / cols;
                double soma = unit.Amplitude * Falloff(Math.Sqrt((ex - x0) * (ex - x0) + (ey - y0) * (ey - y0)) * p, SomaFalloffUm);
                if (soma >= SmallestUv) { parts.Add(new Part(ch, 0, unit.Waveform, soma / unit.Amplitude)); }
                // Within the soma's own reach its spike stands for the dendrites' return current too.
                foreach ((int near, double distance) in dendrites.Nearest(ex, ey, SomaFalloffUm / p))
                {
                    double a = DendriteAmplitudeRatio * Falloff(distance * p, AxonFalloffUm);
                    if (a * unit.Amplitude < SmallestUv) { continue; }
                    parts.Add(new Part(ch, 0, inverted, a));
                }
                if (s.AxonAmplitudeUv <= 0 && aisLength <= 0) { continue; }
                foreach ((int near, double distance) in axon.Nearest(ex, ey))
                {
                    double path = axon.Path[near];
                    double peak = path < aisLength ? AisAmplitudeRatio * unit.Amplitude : s.AxonAmplitudeUv;
                    double amplitude = peak * Falloff(distance * p, AxonFalloffUm);
                    if (amplitude < SmallestUv) { continue; }
                    // Delay in samples from the soma's trough; its fraction goes into the waveform.
                    double delay = (path / perMs / 1000 - lead) * fs;
                    int whole = (int)Math.Floor(delay);
                    double[] w = AxonWaveform(axBefore, axAfter, delay - whole, fs);
                    parts.Add(new Part(ch, unit.Trough + whole - axBefore, w, amplitude / unit.Amplitude));
                }
            }
            return new PlacedNeuron(neuron, unit, home, parts.ToArray());
        }

        /// <summary>Starts of the network bursts, samples; a generator of their own, so other draws stay as they were.</summary>
        private static long[] BurstStarts(SimulatorSettings s)
        {
            if (s.BurstRateHz <= 0 || s.BurstSpikes <= 0) { return Array.Empty<long>(); }
            var rnd = new Random(unchecked(s.Seed * 4_256_249 + 303));
            var starts = new List<long>();
            double t = -Math.Log(1 - rnd.NextDouble()) / s.BurstRateHz;
            while (t * s.SamplingRate < s.Samples)
            {
                starts.Add((long)Math.Round(t * s.SamplingRate));
                t += s.BurstMs / 1000 - Math.Log(1 - rnd.NextDouble()) / s.BurstRateHz;
            }
            return starts.ToArray();
        }

        /// <summary>
        /// A neuron's spikes with those of the network bursts added: a Poisson number with mean
        /// <see cref="SimulatorSettings.BurstSpikes"/> in each, at random within it; spikes
        /// closer than the refractory period to an earlier one are dropped.
        /// </summary>
        private static List<Spike> WithBursts(SimulatorSettings s, int neuron, Unit unit, List<Spike> own, long[] bursts)
        {
            var rnd = new Random(unchecked(s.Seed * 2_654_435 + neuron * 40_503 + 7));
            double fs = s.SamplingRate;
            long last = s.Samples - unit.Waveform.Length, span = Math.Max(1, (long)Math.Round(s.BurstMs / 1000 * fs));
            var all = new List<Spike>(own);
            double limit = Math.Exp(-s.BurstSpikes);
            foreach (long b in bursts)
            {
                // Knuth's Poisson draw.
                double prod = rnd.NextDouble();
                for (int k = 0; prod > limit; ++k, prod *= rnd.NextDouble())
                {
                    long start = b + (long)(rnd.NextDouble() * span);
                    double jitter = 1 + AmplitudeJitter * (2 * rnd.NextDouble() - 1);
                    if (start <= last) { all.Add(new Spike(start, 0, unit.Amplitude * jitter)); }
                }
            }
            all.Sort((a, b) => a.Start.CompareTo(b.Start));
            long refractory = (long)Math.Ceiling(RefractoryS * fs);
            var kept = new List<Spike>(all.Count);
            foreach (Spike sp in all)
            {
                if (kept.Count == 0 || sp.Start - kept[^1].Start >= refractory) { kept.Add(sp); }
            }
            return kept;
        }

        private static double Falloff(double distanceUm, double halfUm) => 1 / (1 + distanceUm * distanceUm / (halfUm * halfUm));

        /// <summary>
        /// A tree of points in electrode units (column x, row y), grown chain by chain: an axon
        /// with its branches, or the dendrites of a soma.
        /// </summary>
        private sealed class Tree
        {
            private readonly List<double> _x = new(), _y = new(), _path = new();
            private readonly List<int> _parent = new();
            private readonly List<(int From, int To)> _chains = new();

            /// <summary>Path of each point from the soma, electrodes.</summary>
            public List<double> Path => _path;

            /// <summary>
            /// A chain from point <paramref name="from"/> (-1: from the soma at x0, y0) in a
            /// direction that turns a little at random each step, until its length or the
            /// array's edge (half an electrode beyond the outer ones). With a branching
            /// probability per step, side branches grow from it, at 0.4..0.9 rad to either side,
            /// 0.3..0.8 of the length it had left; they branch again, two levels deep at most.
            /// </summary>
            /// <param name="withSoma">a chain from the soma starts with a point at the soma (an axon's does)</param>
            public void Grow(Random rnd, int from, double x0, double y0, double angle, double length, int rows, int cols,
                double step, double pitchUm, double branching, int depth, bool withSoma)
            {
                // Random turning of 0.3 rad per √(100 µm) of path: it bends, but runs mostly straight.
                double turn = 0.3 * Math.Sqrt(step * pitchUm / 100);
                double x = x0, y = y0, start = from < 0 ? 0 : _path[from];
                int first = _x.Count, parent = from;
                if (from < 0 && withSoma)
                {
                    _x.Add(x0); _y.Add(y0); _path.Add(0); _parent.Add(-1);
                    parent = _x.Count - 1;
                }
                var branches = new List<(int At, double Angle, double Left)>();
                for (double s = step; s <= length; s += step)
                {
                    angle += turn * Gaussian(rnd);
                    x += step * Math.Cos(angle);
                    y += step * Math.Sin(angle);
                    if (x < -0.5 || y < -0.5 || x > cols - 0.5 || y > rows - 0.5) { break; }
                    _x.Add(x); _y.Add(y); _path.Add(start + s); _parent.Add(parent);
                    parent = _x.Count - 1;
                    if (branching > 0 && depth < 2 && rnd.NextDouble() < branching)
                    {
                        double side = (0.4 + 0.5 * rnd.NextDouble()) * (rnd.NextDouble() < 0.5 ? -1 : 1);
                        branches.Add((parent, angle + side, (length - s) * (0.3 + 0.5 * rnd.NextDouble())));
                    }
                }
                // A chain of the soma alone (no length) gives no signal of its own.
                if (_x.Count - first > (from < 0 && withSoma ? 1 : 0)) { _chains.Add((first, _x.Count)); }
                foreach ((int at, double a, double left) in branches)
                {
                    Grow(rnd, at, _x[at], _y[at], a, left, rows, cols, step, pitchUm, branching, depth + 1, withSoma: false);
                }
            }

            /// <summary>
            /// For each chain, its point nearest to (x, y), among those at least
            /// <paramref name="minPath"/> from the soma along the tree, and the distance to it, electrodes.
            /// </summary>
            public IEnumerable<(int Point, double Distance)> Nearest(double x, double y, double minPath = 0)
            {
                foreach ((int from, int to) in _chains)
                {
                    int near = -1;
                    double best = double.MaxValue;
                    for (int j = from; j < to; ++j)
                    {
                        if (_path[j] < minPath) { continue; }
                        double d = (x - _x[j]) * (x - _x[j]) + (y - _y[j]) * (y - _y[j]);
                        if (d < best) { best = d; near = j; }
                    }
                    if (near >= 0) { yield return (near, Math.Sqrt(best)); }
                }
            }

            /// <summary>The tree's points, rows and columns.</summary>
            public NeuroInterfaces.TreePoints Points() => new(_y.ToArray(), _x.ToArray(), _parent.ToArray(), _path.ToArray());
        }

        /// <summary>
        /// <summary>
        /// Axonal spike, trough = -1 at sample <paramref name="before"/> + <paramref name="frac"/>:
        /// a narrow trough between two small positive peaks.
        /// </summary>
        private static double[] AxonWaveform(int before, int after, double frac, double fs)
        {
            static double At(double t)
            {
                double a = t / 0.00007, b = (t + 0.00012) / 0.00008, c = (t - 0.00015) / 0.0001;
                return -Math.Exp(-a * a) + 0.35 * Math.Exp(-b * b) + 0.35 * Math.Exp(-c * c);
            }
            // The positive peaks raise the trough a little: scale it back to -1.
            double depth = -At(0);
            var w = new double[before + 1 + after + 1];
            for (int i = 0; i < w.Length; ++i) { w[i] = At((i - before - frac) / fs) / depth; }
            return w;
        }

        /// <summary>A channel's signal: noise, LFP and the given waveforms.</summary>
        private static ushort[] RecordChannel(SimulatorSettings s, Random rnd, List<Event> spikes, CancellationToken cancel, Action blockDone)
        {
            long n = s.Samples;
            var signal = new ChannelSignal(s, rnd);
            var raw = new ushort[n];
            var x = new double[Block];
            int first = 0;
            for (long start = 0; start < n; start += Block)
            {
                cancel.ThrowIfCancellationRequested();
                int len = (int)Math.Min(Block, n - start);
                Span<double> part = x.AsSpan(0, len);
                signal.Background(start, part);

                // Spikes overlapping this block; they are ordered by start.
                // Waveforms are at most a few ms long: skip those that ended a block ago.
                while (first < spikes.Count && spikes[first].Start + spikes[first].Waveform.Length <= start - Block)
                {
                    ++first;
                }
                for (int j = first; j < spikes.Count && spikes[j].Start < start + len; ++j)
                {
                    Add(spikes[j], start, part);
                }
                signal.Digitize(part, raw.AsSpan((int)start, len));
                blockDone();
            }
            return raw;
        }

        /// <summary>Add the part of a waveform that falls on samples <paramref name="start"/>.. of <paramref name="x"/>.</summary>
        internal static void Add(Event sp, long start, Span<double> x)
        {
            double[] w = sp.Waveform;
            if (sp.Start + w.Length <= start || sp.Start >= start + x.Length) { return; }
            int from = (int)Math.Max(0, start - sp.Start);
            int to = (int)Math.Min(w.Length, start + x.Length - sp.Start);
            for (int k = from; k < to; ++k)
            {
                x[(int)(sp.Start + k - start)] += sp.Amplitude * w[k];
            }
        }

        /// <summary>
        /// The background of a channel, white noise and LFP (three sinusoids of 1..10 Hz), and
        /// its ADC; one generator, drawn in sample order, so a channel made in pieces is the same
        /// as one made whole.
        /// </summary>
        internal sealed class ChannelSignal
        {
            private const int LfpParts = 3;
            private readonly Random _rnd;
            private readonly double _noise, _lfpA, _min, _perUv;
            private readonly double[] _lfpW = new double[LfpParts], _lfpPhase = new double[LfpParts];
            private readonly int _maxDigit;

            public ChannelSignal(SimulatorSettings s, Random rnd)
            {
                _rnd = rnd;
                double fs = s.SamplingRate;
                for (int i = 0; i < LfpParts; ++i)
                {
                    _lfpW[i] = 2 * Math.PI * (1 + 9 * rnd.NextDouble()) / fs;
                    _lfpPhase[i] = 2 * Math.PI * rnd.NextDouble();
                }
                _lfpA = s.LfpAmplitudeUv / LfpParts;
                _noise = s.NoiseRmsUv;
                _min = -s.RangeUv;
                _maxDigit = (1 << s.BitsAdc) - 1;
                _perUv = _maxDigit / (2 * s.RangeUv);
            }

            /// <summary>Noise and LFP of samples <paramref name="start"/>.., µV; the next call goes on from where this one ended.</summary>
            public void Background(long start, Span<double> x)
            {
                for (int i = 0; i < x.Length; ++i)
                {
                    long t = start + i;
                    double v = _noise * Gaussian(_rnd);
                    for (int k = 0; k < LfpParts; ++k)
                    {
                        v += _lfpA * Math.Sin(_lfpW[k] * t + _lfpPhase[k]);
                    }
                    x[i] = v;
                }
            }

            /// <summary>Through the ADC.</summary>
            public void Digitize(ReadOnlySpan<double> x, Span<ushort> raw)
            {
                for (int i = 0; i < x.Length; ++i)
                {
                    raw[i] = (ushort)Math.Clamp(Math.Round((x[i] - _min) * _perUv), 0, _maxDigit);
                }
            }
        }
        /// <summary>
        /// A neuron. Without kinds (<paramref name="types"/> 0) its waveform is random: trough of
        /// 0.1..0.25 ms half-width and a repolarization of 0.25..0.45 of its depth, 0.3..0.6 ms
        /// later. With kinds, it takes one of the first <paramref name="types"/> at random and
        /// varies each shape parameter by up to <see cref="TypeJitter"/>.
        /// </summary>
        internal static Unit MakeUnit(Random rnd, double fs, double amplitude, int types)
        {
            double width, repolWidth, repolDelay, repol, pre = 0;
            int type = -1;
            if (types == 0)
            {
                width = 0.0001 + 0.00015 * rnd.NextDouble();
                repolWidth = 0.0003 + 0.0003 * rnd.NextDouble();
                repolDelay = 0.0003 + 0.0003 * rnd.NextDouble();
                repol = 0.25 + 0.2 * rnd.NextDouble();
            }
            else
            {
                type = rnd.Next(types);
                Shape k = Shapes[type];
                double Vary(double v) => v * (1 + TypeJitter * (2 * rnd.NextDouble() - 1));
                width = Vary(k.Width);
                repolWidth = Vary(k.RepolWidth);
                repolDelay = Vary(k.RepolDelay);
                repol = Vary(k.Repol);
                pre = Vary(k.Pre);
            }
            // The positive peak of a triphasic spike, before the trough.
            const double preDelay = 0.00025, preWidth = 0.0001;

            int before = (int)Math.Ceiling(BeforeS * fs);
            int after = (int)Math.Ceiling(AfterS * fs);
            var w = new double[before + 1 + after];
            for (int i = 0; i < w.Length; ++i)
            {
                double t = (i - before) / fs;
                double a = t / width, b = (t - repolDelay) / repolWidth, c = (t + preDelay) / preWidth;
                w[i] = -Math.Exp(-a * a) + repol * Math.Exp(-b * b) + pre * Math.Exp(-c * c);
            }

            int trough = 0;
            for (int i = 1; i < w.Length; ++i)
            {
                if (w[i] < w[trough]) { trough = i; }
            }
            double depth = -w[trough];
            for (int i = 0; i < w.Length; ++i)
            {
                w[i] /= depth;
            }
            return new Unit(w, trough, amplitude, type);
        }

        /// <summary>Spikes of every neuron, whole waveforms within the recording, ordered by start.</summary>
        private static List<Spike> FiringTimes(Random rnd, SimulatorSettings s, Unit[] units, long n)
        {
            var spikes = new List<Spike>();
            if (s.FiringRateHz <= 0 || s.SpikeAmplitudeUv <= 0) { return spikes; }

            double fs = s.SamplingRate;
            // Mean interval 1/rate: the refractory period plus an exponential remainder.
            double meanFree = Math.Max(1 / s.FiringRateHz - RefractoryS, 0.1 * RefractoryS);
            for (int u = 0; u < units.Length; ++u)
            {
                long last = n - units[u].Waveform.Length;
                double t = -Math.Log(1 - rnd.NextDouble()) * meanFree;
                while (true)
                {
                    long start = (long)Math.Round(t * fs);
                    if (start > last) { break; }
                    double jitter = 1 + AmplitudeJitter * (2 * rnd.NextDouble() - 1);
                    spikes.Add(new Spike(start, u, units[u].Amplitude * jitter));
                    t += RefractoryS - Math.Log(1 - rnd.NextDouble()) * meanFree;
                }
            }
            spikes.Sort((a, b) => a.Start.CompareTo(b.Start));
            return spikes;
        }

        /// <summary>
        /// A culture neuron's spikes: the trough at a random moment within each millisecond it
        /// fired in; whole waveforms within the recording, ordered by start.
        /// </summary>
        internal static List<Spike> CultureTimes(Random rnd, SimulatorSettings s, Unit unit, List<long> timesMs)
        {
            double fs = s.SamplingRate;
            long last = s.Samples - unit.Waveform.Length;
            var spikes = new List<Spike>(timesMs.Count);
            foreach (long t in timesMs)
            {
                long start = (long)Math.Floor((t + rnd.NextDouble()) * fs / 1000) - unit.Trough;
                double jitter = 1 + AmplitudeJitter * (2 * rnd.NextDouble() - 1);
                if (start >= 0 && start <= last) { spikes.Add(new Spike(start, 0, unit.Amplitude * jitter)); }
            }
            spikes.Sort((a, b) => a.Start.CompareTo(b.Start));
            return spikes;
        }

        private static double Gaussian(Random rnd)
        {
            double u1 = 1 - rnd.NextDouble(), u2 = rnd.NextDouble();
            return Math.Sqrt(-2 * Math.Log(u1)) * Math.Cos(2 * Math.PI * u2);
        }
    }
}
