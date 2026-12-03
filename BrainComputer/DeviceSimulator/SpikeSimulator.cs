namespace DeviceSimulator
{
    /// <summary>
    /// Makes a recording: on each electrode white Gaussian noise, a slow LFP and the spikes of
    /// a few neurons, each with its own waveform (a negative trough followed by a smaller
    /// positive repolarization), firing as a Poisson process with a refractory period.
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
            Parallel.For(0, channels, options, ch =>
            {
                raw[ch] = RecordChannel(s, ch, cancel, BlockDone, out spikes[ch]);
            });

            var all = spikes.SelectMany(l => l)
                .OrderBy(x => x.Peak).ThenBy(x => x.Ch).ThenBy(x => x.Unit).ToArray();
            var truth = new GroundTruth(all.Select(x => x.Ch).ToArray(), all.Select(x => x.Peak).ToArray(),
                all.Select(x => x.Unit).ToArray(), all.Select(x => x.Type).ToArray());
            return new SimulatedRecording(s, raw, truth);
        }

        private static ushort[] RecordChannel(SimulatorSettings s, int ch, CancellationToken cancel, Action blockDone,
            out List<(int Ch, long Peak, int Unit, int Type)> truth)
        {
            // A generator per channel: the result does not depend on the order channels run in.
            var rnd = new Random(unchecked(s.Seed * 1_000_003 + ch * 7919 + 17));
            double fs = s.SamplingRate;
            long n = s.Samples;

            Unit[] units = Enumerable.Range(0, s.UnitsPerChannel)
                .Select(u => MakeUnit(rnd, fs, s.UnitsPerChannel == 1 ? s.SpikeAmplitudeUv
                    : s.SpikeAmplitudeUv * (1 - 0.5 * u / (s.UnitsPerChannel - 1)), s.NeuronTypes))
                .ToArray();
            List<Spike> spikes = FiringTimes(rnd, s, units, n);
            truth = spikes.Select(sp => (ch, sp.Start + units[sp.Unit].Trough, sp.Unit, units[sp.Unit].Type)).ToList();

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
                while (first < spikes.Count && spikes[first].Start + units[spikes[first].Unit].Waveform.Length <= start)
                {
                    ++first;
                }
                for (int j = first; j < spikes.Count && spikes[j].Start < start + len; ++j)
                {
                    Spike sp = spikes[j];
                    double[] w = units[sp.Unit].Waveform;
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
