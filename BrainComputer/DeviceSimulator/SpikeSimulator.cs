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
        private sealed record Unit(double[] Waveform, int Trough, double Amplitude, int Type);

        private readonly record struct Spike(long Start, int Unit, double Amplitude);

        /// <summary>A waveform added to an electrode's signal; it may start before or end after the recording.</summary>
        private readonly record struct Event(long Start, double[] Waveform, double Amplitude);

        /// <summary>
        /// Distance from the soma at which its spike falls to half, µm: amplitude
        /// A / (1 + (d / this)²), d measured in the electrode plane.
        /// </summary>
        public const double SomaFalloffUm = 30;

        /// <summary>Distance from the axon at which the axonal spike falls to half, µm.</summary>
        public const double AxonFalloffUm = 10;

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
                int pct = (int)(d * 100 / totalBlocks);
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
                (neurons, List<Event>[] events) = SpreadNeurons(s, spikes);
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
            return new SimulatedRecording(s, raw, truth, neurons);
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
        /// in a random direction, bending slowly. An electrode gets the soma's spike, falling with
        /// distance (<see cref="SomaFalloffUm"/>), and the axonal spike of the nearest point of the
        /// axon, falling with distance from it (<see cref="AxonFalloffUm"/>), delayed by the path
        /// along the axon over the conduction velocity.
        /// </summary>
        /// <param name="s">settings</param>
        /// <param name="truth">filled: each spike at the electrode nearest to its soma</param>
        /// <returns>the neurons, and the waveforms each channel gets, ordered by start</returns>
        private static (SimulatedNeuron[] Neurons, List<Event>[] Events) SpreadNeurons(SimulatorSettings s,
            List<(int Ch, long Peak, int Unit, int Type)>[] truth)
        {
            var rnd = new Random(unchecked(s.Seed * 7_368_787 + 101));
            double fs = s.SamplingRate, p = s.PitchUm;
            int rows = s.Rows, cols = s.Cols, channels = s.Channels;
            for (int ch = 0; ch < channels; ++ch) { truth[ch] = new(); }
            var events = Enumerable.Range(0, channels).Select(_ => new List<Event>()).ToArray();
            var neurons = new SimulatedNeuron[s.Neurons];
            double perMs = s.VelocityMps * 1000 / p;   // electrodes per ms

            int axBefore = (int)Math.Ceiling(AxonBeforeS * fs), axAfter = (int)Math.Ceiling(AxonAfterS * fs);
            for (int i = 0; i < s.Neurons; ++i)
            {
                Unit unit = MakeUnit(rnd, fs, s.SpikeAmplitudeUv * (0.5 + 0.5 * rnd.NextDouble()), s.NeuronTypes);
                // Soma and axon in electrode units: column x, row y.
                double x0 = rnd.NextDouble() * (cols - 1), y0 = rnd.NextDouble() * (rows - 1);
                (double[] ax, double[] ay, double[] path) = Axon(rnd, x0, y0, s.AxonLengthUm / p, rows, cols, Math.Min(0.1, 5 / p), p);
                neurons[i] = new SimulatedNeuron(i, unit.Type, y0, x0, unit.Amplitude, ay, ax, perMs);

                List<Spike> spikes = FiringTimes(rnd, s, new[] { unit }, s.Samples);
                int home = (int)Math.Round(y0) * cols + (int)Math.Round(x0);
                truth[home].AddRange(spikes.Select(sp => (home, sp.Start + unit.Trough, i, unit.Type)));

                for (int ch = 0; ch < channels; ++ch)
                {
                    double ex = ch % cols, ey = ch / cols;
                    double soma = unit.Amplitude * Falloff(Math.Sqrt((ex - x0) * (ex - x0) + (ey - y0) * (ey - y0)) * p, SomaFalloffUm);
                    if (soma >= SmallestUv)
                    {
                        double a = soma / unit.Amplitude;
                        events[ch].AddRange(spikes.Select(sp => new Event(sp.Start, unit.Waveform, sp.Amplitude * a)));
                    }
                    if (ax.Length < 2 || s.AxonAmplitudeUv <= 0) { continue; }
                    int near = 0;
                    double best = double.MaxValue;
                    for (int j = 0; j < ax.Length; ++j)
                    {
                        double d = (ex - ax[j]) * (ex - ax[j]) + (ey - ay[j]) * (ey - ay[j]);
                        if (d < best) { best = d; near = j; }
                    }
                    double axon = s.AxonAmplitudeUv * Falloff(Math.Sqrt(best) * p, AxonFalloffUm);
                    if (axon < SmallestUv) { continue; }
                    // Delay in samples from the soma's trough; its fraction goes into the waveform.
                    double delay = path[near] / perMs / 1000 * fs;
                    int whole = (int)Math.Floor(delay);
                    double[] w = AxonWaveform(axBefore, axAfter, delay - whole, fs);
                    double a2 = axon / unit.Amplitude;
                    events[ch].AddRange(spikes.Select(sp => new Event(sp.Start + unit.Trough + whole - axBefore, w, sp.Amplitude * a2)));
                }
            }
            foreach (List<Event> list in events) { list.Sort((a, b) => a.Start.CompareTo(b.Start)); }
            return (neurons, events);
        }

        private static double Falloff(double distanceUm, double halfUm) => 1 / (1 + distanceUm * distanceUm / (halfUm * halfUm));

        /// <summary>
        /// An axon from (x0, y0), electrode units: steps of <paramref name="step"/> in a direction
        /// that turns a little at random each step, until its length or the array's edge (half an
        /// electrode beyond the outer ones).
        /// </summary>
        /// <returns>points, and the path length from the soma to each</returns>
        private static (double[] X, double[] Y, double[] Path) Axon(Random rnd, double x0, double y0, double length, int rows, int cols, double step, double pitchUm)
        {
            var xs = new List<double> { x0 };
            var ys = new List<double> { y0 };
            var path = new List<double> { 0 };
            double angle = 2 * Math.PI * rnd.NextDouble();
            // Random turning of 0.3 rad per √(100 µm) of path: the axon bends, but runs mostly straight.
            double turn = 0.3 * Math.Sqrt(step * pitchUm / 100);
            for (double s = step; s <= length; s += step)
            {
                angle += turn * Gaussian(rnd);
                double x = xs[^1] + step * Math.Cos(angle), y = ys[^1] + step * Math.Sin(angle);
                if (x < -0.5 || y < -0.5 || x > cols - 0.5 || y > rows - 0.5) { break; }
                xs.Add(x);
                ys.Add(y);
                path.Add(s);
            }
            return (xs.ToArray(), ys.ToArray(), path.ToArray());
        }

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
            double fs = s.SamplingRate;
            long n = s.Samples;

            // LFP: three sinusoids of 1..10 Hz.
            const int lfpParts = 3;
            var lfpW = new double[lfpParts];
            var lfpPhase = new double[lfpParts];
            for (int i = 0; i < lfpParts; ++i)
            {
                lfpW[i] = 2 * Math.PI * (1 + 9 * rnd.NextDouble()) / fs;
                lfpPhase[i] = 2 * Math.PI * rnd.NextDouble();
            }
            double lfpA = s.LfpAmplitudeUv / lfpParts;

            double min = -s.RangeUv;
            int maxDigit = (1 << s.BitsAdc) - 1;
            double perUv = maxDigit / (2 * s.RangeUv);

            var raw = new ushort[n];
            var x = new double[Block];
            int first = 0;
            for (long start = 0; start < n; start += Block)
            {
                cancel.ThrowIfCancellationRequested();
                int len = (int)Math.Min(Block, n - start);
                for (int i = 0; i < len; ++i)
                {
                    long t = start + i;
                    double v = s.NoiseRmsUv * Gaussian(rnd);
                    for (int k = 0; k < lfpParts; ++k)
                    {
                        v += lfpA * Math.Sin(lfpW[k] * t + lfpPhase[k]);
                    }
                    x[i] = v;
                }

                // Spikes overlapping this block; they are ordered by start.
                // Waveforms are at most a few ms long: skip those that ended a block ago.
                while (first < spikes.Count && spikes[first].Start + spikes[first].Waveform.Length <= start - Block)
                {
                    ++first;
                }
                for (int j = first; j < spikes.Count && spikes[j].Start < start + len; ++j)
                {
                    Event sp = spikes[j];
                    double[] w = sp.Waveform;
                    if (sp.Start + w.Length <= start) { continue; }
                    int from = (int)Math.Max(0, start - sp.Start);
                    int to = (int)Math.Min(w.Length, start + len - sp.Start);
                    for (int k = from; k < to; ++k)
                    {
                        x[sp.Start + k - start] += sp.Amplitude * w[k];
                    }
                }

                for (int i = 0; i < len; ++i)
                {
                    raw[start + i] = (ushort)Math.Clamp(Math.Round((x[i] - min) * perUv), 0, maxDigit);
                }
                blockDone();
            }
            return raw;
        }

        /// <summary>
        /// A neuron. Without kinds (<paramref name="types"/> 0) its waveform is random: trough of
        /// 0.1..0.25 ms half-width and a repolarization of 0.25..0.45 of its depth, 0.3..0.6 ms
        /// later. With kinds, it takes one of the first <paramref name="types"/> at random and
        /// varies each shape parameter by up to <see cref="TypeJitter"/>.
        /// </summary>
        private static Unit MakeUnit(Random rnd, double fs, double amplitude, int types)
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

        private static double Gaussian(Random rnd)
        {
            double u1 = 1 - rnd.NextDouble(), u2 = rnd.NextDouble();
            return Math.Sqrt(-2 * Math.Log(u1)) * Math.Cos(2 * Math.PI * u2);
        }
    }
}
