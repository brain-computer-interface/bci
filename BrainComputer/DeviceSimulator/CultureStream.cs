using System.Diagnostics;
using System.Globalization;
using NeuroInterfaces;

namespace DeviceSimulator
{
    /// <summary>
    /// A culture recorded live: the signal is made chunk by chunk as the culture runs, as
    /// <see cref="SpikeSimulator.Record(SimulatorSettings, CultureNetwork, IProgress{int}?, CancellationToken)"/>
    /// makes it whole: its neurons on the lowest layer, where the culture has them, axons at its
    /// velocity, each spike at a random moment within its millisecond. The culture runs
    /// <see cref="LeadMs"/> ahead of the samples given out, since a spike's waveform starts before
    /// its trough. It keeps to real time times <see cref="Speed"/> (0: as fast as it can); it ends
    /// after the settings' duration, or at the largest recording. The culture is the stream's
    /// while it is open.
    /// <para>
    /// It stimulates too (<see cref="IStimulatingStream"/>): a pulse reaches the culture at its
    /// next millisecond, which is <see cref="LeadMs"/> or so past the samples given out, and its
    /// artifact (<see cref="ArtifactUv"/>) is added to the electrodes pulsed from there on.
    /// </para>
    /// </summary>
    public sealed class CultureStream : IStimulatingStream
    {
        /// <summary>How far the culture runs ahead of the samples given out, ms.</summary>
        public const int LeadMs = 2;

        /// <summary>Each phase of the biphasic pulse's artifact, ms.</summary>
        public const double ArtifactPhaseMs = 0.2;

        /// <summary>Time constant of the artifact's tail after the pulse, ms.</summary>
        public const double ArtifactTailMs = 1;

        private readonly SimulatorSettings _s;
        private readonly CultureNetwork _culture;
        private readonly Action<int, long>? _before;
        private readonly long _startMs, _total;
        private readonly int[] _index;
        private readonly SpikeSimulator.PlacedNeuron[] _placed;
        private readonly SpikeSimulator.ChannelSignal[] _signal;
        private readonly List<SpikeSimulator.Event>[] _pending;
        private readonly ushort[][] _raw;
        private readonly List<(int Ch, long Peak, int Unit, int Type)> _truth = new();
        private readonly Random _jitter;
        private readonly double[][] _x;
        private readonly Stopwatch _clock = new();
        private readonly string _source;
        private readonly bool _keep;
        private readonly double[] _artifact;
        private readonly List<StreamPulse> _pulses = new();
        private long _position;
        private bool _disposed;

        /// <summary>Open a stream of a culture.</summary>
        /// <param name="s">settings of the signal, neurons and trees, and the longest duration; the array and velocity come from the culture</param>
        /// <param name="culture">the culture; it runs as the stream is read</param>
        /// <param name="speed">real time times this; 0 for as fast as it can</param>
        /// <param name="chunkMs">samples of one read, ms</param>
        /// <param name="keep">
        /// whether to keep the samples and the truth for <see cref="Recording"/>; without them the
        /// stream may run as long as the settings' duration, however long, in little memory
        /// </param>
        /// <exception cref="ArgumentException">a setting is out of range, or too many neurons</exception>
        public CultureStream(SimulatorSettings s, CultureNetwork culture, double speed = 1, int chunkMs = 10, bool keep = true)
        {
            if (!(speed >= 0)) { throw new ArgumentOutOfRangeException(nameof(speed), "Speed must not be negative."); }
            if (chunkMs < 1) { throw new ArgumentOutOfRangeException(nameof(chunkMs), "A chunk must be at least 1 ms."); }
            s = s with
            {
                Rows = culture.Rows,
                Cols = culture.Cols,
                VelocityMps = culture.Settings.VelocityElectrodesPerMs * s.PitchUm / 1000,
                Neurons = 0,
            };
            // Without the samples kept, the duration is not bounded by what a recording holds.
            (keep ? s : s with { DurationS = Math.Min(s.DurationS, 1) }).Validate();
            int[] on = Enumerable.Range(0, culture.NeuronCount).Where(i => culture.LayerOf(i) == 0).ToArray();
            if (on.Length > SpikeSimulator.MaxCultureNeurons)
            {
                throw new ArgumentException($"The culture has {on.Length:N0} neurons on the array; a recording takes {SpikeSimulator.MaxCultureNeurons:N0} at most.");
            }
            _s = s with { Neurons = on.Length };
            _culture = culture;
            Speed = speed;
            int channels = s.Channels;
            double fs = s.SamplingRate;
            ChunkSamples = Math.Max(1, (int)Math.Round(chunkMs * fs / 1000));
            _keep = keep;
            _total = keep ? Math.Min(s.Samples, SimulatorSettings.MaxTotalSamples / channels) : s.Samples;
            _artifact = Artifact(fs);
            Format = new StreamFormat(s.Rows, s.Cols, fs, s.BitsAdc, 0, (ushort)((1 << s.BitsAdc) - 1), -s.RangeUv, s.RangeUv);

            // Neurons placed as a recording of the culture places them.
            var rnd = new Random(unchecked(s.Seed * 7_368_787 + 101));
            _placed = new SpikeSimulator.PlacedNeuron[on.Length];
            for (int k = 0; k < on.Length; ++k)
            {
                int i = on[k];
                _placed[k] = SpikeSimulator.Place(rnd, _s, k,
                    (Math.Clamp(culture.Row[i], -0.49, s.Rows - 0.51), Math.Clamp(culture.Col[i], -0.49, s.Cols - 0.51)));
            }
            _index = new int[culture.NeuronCount];
            Array.Fill(_index, -1);
            for (int k = 0; k < on.Length; ++k) { _index[on[k]] = k; }
            Neurons = on;
            _jitter = new Random(unchecked(s.Seed * 3_571_429 + 11));
            _signal = Enumerable.Range(0, channels)
                .Select(ch => new SpikeSimulator.ChannelSignal(s, new Random(unchecked(s.Seed * 1_000_003 + ch * 7919 + 17)))).ToArray();
            _pending = Enumerable.Range(0, channels).Select(_ => new List<SpikeSimulator.Event>()).ToArray();
            _raw = Enumerable.Range(0, channels)
                .Select(_ => new ushort[keep ? Math.Min(_total, (long)Math.Ceiling(fs)) : ChunkSamples]).ToArray();
            _x = Enumerable.Range(0, channels).Select(_ => new double[ChunkSamples]).ToArray();

            _startMs = culture.TimeMs;
            _source = string.Format(CultureInfo.InvariantCulture, "culture of {0} neurons ({1} on the array), from {2} ms, live: {3}",
                culture.NeuronCount, on.Length, _startMs, culture.Settings);
            _before = culture.NeuronFired;
            culture.NeuronFired = (i, t) =>
            {
                _before?.Invoke(i, t);
                if (_index[i] >= 0) { Fired(_index[i], t - _startMs); }
            };
        }

        /// <summary>Real time times this; 0: as fast as it can.</summary>
        public double Speed { get; }

        /// <summary>The culture recorded.</summary>
        public CultureNetwork Culture => _culture;

        /// <summary>The culture's time at the stream's first sample, ms.</summary>
        public long StartMs => _startMs;

        /// <summary>Peak of a pulse's artifact on the electrode pulsed, µV (set before the first pulse).</summary>
        public double ArtifactUv { get; init; } = 800;

        /// <inheritdoc />
        public IReadOnlyList<StreamPulse> Pulses => _pulses;

        /// <summary>
        /// The artifact's shape, peak 1: a biphasic pulse (negative phase first), then a tail of
        /// the opposite sign as the electrode discharges.
        /// </summary>
        private static double[] Artifact(double fs)
        {
            int phase = Math.Max(1, (int)Math.Round(ArtifactPhaseMs * fs / 1000));
            double tau = ArtifactTailMs * fs / 1000;
            int tail = (int)Math.Ceiling(5 * tau);
            var w = new double[2 * phase + tail];
            for (int i = 0; i < phase; ++i) { w[i] = -1; w[phase + i] = 1; }
            for (int i = 0; i < tail; ++i) { w[2 * phase + i] = -0.3 * Math.Exp(-i / tau); }
            return w;
        }

        /// <inheritdoc />
        public long Stimulate(IReadOnlyCollection<int> channels)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            int[] pulsed = channels.ToArray();
            // Checks the channels; the culture gets the pulse at the start of its next millisecond.
            _culture.Stimulate(pulsed);
            long sample = Math.Max(_position, (long)Math.Ceiling((_culture.TimeMs - _startMs) * _s.SamplingRate / 1000));
            foreach (int ch in pulsed.Distinct())
            {
                _pending[ch].Add(new SpikeSimulator.Event(sample, _artifact, ArtifactUv));
            }
            _pulses.Add(new StreamPulse(sample, pulsed));
            return sample;
        }

        /// <summary>Settings of the signal as it is made (the culture's array and velocity).</summary>
        public SimulatorSettings Settings => _s;

        /// <summary>The culture's neuron of each neuron in the recording.</summary>
        public IReadOnlyList<int> Neurons { get; }

        /// <summary>The neurons over the array.</summary>
        public IReadOnlyList<SimulatedNeuron> Placed => _placed.Select(p => p.Neuron).ToArray();

        /// <inheritdoc />
        public StreamFormat Format { get; }

        /// <inheritdoc />
        public int ChunkSamples { get; }

        /// <inheritdoc />
        public long Position => _position;

        /// <summary>Samples the stream gives at most.</summary>
        public long Length => _total;

        /// <summary>A spike of the culture: its waveforms go to the electrodes, and it is known as truth.</summary>
        private void Fired(int k, long ms)
        {
            SpikeSimulator.PlacedNeuron p = _placed[k];
            double fs = _s.SamplingRate;
            long start = (long)Math.Floor((ms + _jitter.NextDouble()) * fs / 1000) - p.Unit.Trough;
            double amplitude = p.Unit.Amplitude * (1 + SpikeSimulator.AmplitudeJitter * (2 * _jitter.NextDouble() - 1));
            if (start < 0) { return; }
            foreach (SpikeSimulator.Part part in p.Parts)
            {
                _pending[part.Channel].Add(new SpikeSimulator.Event(start + part.Offset, part.Waveform, amplitude * part.Factor));
            }
            if (_keep) { _truth.Add((p.Home, start + p.Unit.Trough, k, p.Unit.Type)); }
        }

        /// <inheritdoc />
        public int Read(ushort[][] chunk, CancellationToken cancel)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (chunk.Length < Format.Channels) { throw new ArgumentException("An array for every channel is needed.", nameof(chunk)); }
            if (_position >= _total) { return 0; }
            cancel.ThrowIfCancellationRequested();
            if (!_clock.IsRunning) { _clock.Start(); }
            double fs = _s.SamplingRate;
            int n = (int)Math.Min(ChunkSamples, _total - _position);
            long start = _position, end = start + n;

            // The culture up to the last millisecond whose spikes may reach this chunk.
            long needMs = (long)Math.Ceiling(end * 1000 / fs) + LeadMs;
            long ahead = needMs - (_culture.TimeMs - _startMs);
            if (ahead > 0) { _culture.Advance((int)ahead); }

            if (_keep) { Grow(end); }
            int at = _keep ? (int)start : 0;
            Parallel.For(0, Format.Channels, ch =>
            {
                Span<double> x = _x[ch].AsSpan(0, n);
                _signal[ch].Background(start, x);
                List<SpikeSimulator.Event> pending = _pending[ch];
                foreach (SpikeSimulator.Event e in pending) { SpikeSimulator.Add(e, start, x); }
                pending.RemoveAll(e => e.Start + e.Waveform.Length <= end);
                _signal[ch].Digitize(x, _raw[ch].AsSpan(at, n));
                _raw[ch].AsSpan(at, n).CopyTo(chunk[ch]);
            });
            _position = end;

            if (Speed > 0)
            {
                // Not before the moment the last sample is recorded.
                double due = end / fs / Speed * 1000 - _clock.Elapsed.TotalMilliseconds;
                if (due > 1) { cancel.WaitHandle.WaitOne(TimeSpan.FromMilliseconds(due)); }
                cancel.ThrowIfCancellationRequested();
            }
            return n;
        }

        private void Grow(long end)
        {
            if (_raw[0].Length >= end) { return; }
            long size = Math.Min(_total, Math.Max(end, 2L * _raw[0].Length));
            for (int ch = 0; ch < _raw.Length; ++ch)
            {
                var bigger = new ushort[size];
                Array.Copy(_raw[ch], bigger, _position);
                _raw[ch] = bigger;
            }
        }

        /// <summary>
        /// The samples given out so far, with their truth: the spikes whose waveform lies
        /// within them, and the neurons.
        /// </summary>
        /// <exception cref="InvalidOperationException">the stream keeps no samples</exception>
        public SimulatedRecording Recording()
        {
            if (!_keep) { throw new InvalidOperationException("This stream keeps no samples: open it with keep to record."); }
            long n = _position;
            var raw = _raw.Select(r => r.AsSpan(0, (int)n).ToArray()).ToArray();
            var spikes = _truth.Where(t => t.Peak - _placed[t.Unit].Unit.Trough + _placed[t.Unit].Unit.Waveform.Length <= n)
                .OrderBy(x => x.Peak).ThenBy(x => x.Ch).ThenBy(x => x.Unit).ToArray();
            var truth = new GroundTruth(spikes.Select(x => x.Ch).ToArray(), spikes.Select(x => x.Peak).ToArray(),
                spikes.Select(x => x.Unit).ToArray(), spikes.Select(x => x.Type).ToArray());
            SimulatorSettings s = _s with { DurationS = n / _s.SamplingRate };
            return new SimulatedRecording(s, raw, truth, Placed, new CultureSource(_source, Neurons));
        }

        /// <inheritdoc />
        public IBrainRawData Recorded() => Recording();

        /// <summary>Give the culture back: it no longer feeds the stream.</summary>
        public void Dispose()
        {
            if (_disposed) { return; }
            _disposed = true;
            _culture.NeuronFired = _before;
        }
    }
}
