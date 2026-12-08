using System.Globalization;
using DeviceSimulator;
using NeuroInterfaces;

namespace CultureTraining
{
    /// <summary>
    /// A culture as a program sees it through a device: <see cref="Advance"/> reads the stream's
    /// raw samples chunk by chunk and finds the spikes in them online, and the pulses go through
    /// the stream (<see cref="IStimulatingStream"/>), artifact and all. A program played on it
    /// sees each spike only once the stream has been read past the end of its detection, as it
    /// would live: the chunk, then the detector's delay.
    /// <para>
    /// Detections on an electrode just after a pulse on it (<see cref="BlankMs"/>) are dropped:
    /// they are the pulse's artifact, not the culture, though a spike it evokes that soon is
    /// dropped as well.
    /// </para>
    /// Time is the stream's, from <see cref="StartMs"/> at its first sample. Used from one
    /// thread; it owns the stream.
    /// </summary>
    public sealed class StreamLoop : IClosedLoop, IDisposable
    {
        /// <summary>Detections dropped after a pulse on the electrode, ms, unless said otherwise.</summary>
        public const double DefaultBlankMs = 3;

        private readonly IBrainStream _stream;
        private readonly IOnlineSpikeDetector _detector;
        private readonly CancellationToken _cancel;
        private readonly double _fs;
        private readonly ushort[][] _raw;
        private readonly double[][] _uv;
        private readonly double[] _table;
        private readonly List<OnlineSpike> _found = new();
        private readonly Queue<(long At, ElectrodeSpike Spike)> _ready = new();
        private readonly List<long>[] _pulsed;
        private readonly long _blank, _before;
        private long _ms, _latencySum, _delaySum;

        /// <summary>A loop on a stream.</summary>
        /// <param name="stream">the stream; it stimulates if it is an <see cref="IStimulatingStream"/></param>
        /// <param name="detector">online detection for the stream's format</param>
        /// <param name="blankMs">detections dropped after a pulse on their electrode, ms</param>
        /// <param name="cancel">stops a read that waits for the device</param>
        public StreamLoop(IBrainStream stream, IOnlineSpikeDetector detector, double blankMs = DefaultBlankMs, CancellationToken cancel = default)
        {
            if (!(blankMs >= 0)) { throw new ArgumentOutOfRangeException(nameof(blankMs), "The blanking must not be negative."); }
            _stream = stream;
            _detector = detector;
            _cancel = cancel;
            StreamFormat f = stream.Format;
            _fs = f.SamplingRate;
            _raw = Enumerable.Range(0, f.Channels).Select(_ => new ushort[stream.ChunkSamples]).ToArray();
            _uv = Enumerable.Range(0, f.Channels).Select(_ => new double[stream.ChunkSamples]).ToArray();
            _table = Enumerable.Range(0, f.MaxDigit + 1).Select(d => f.ToAnalog((ushort)d)).ToArray();
            _pulsed = Enumerable.Range(0, f.Channels).Select(_ => new List<long>()).ToArray();
            _blank = (long)Math.Round(blankMs * _fs / 1000);
            // A peak a little before the pulse is still its artifact: the filter smears it.
            _before = (long)Math.Round(0.5 * _fs / 1000);
            BlankMs = blankMs;
            if (stream is CultureStream culture)
            {
                StartMs = culture.StartMs;
                Source = culture.Culture;
            }
        }

        /// <summary>The stream read.</summary>
        public IBrainStream Stream => _stream;

        /// <summary>The detector used.</summary>
        public IOnlineSpikeDetector Detector => _detector;

        /// <summary>
        /// The simulated culture the stream records, when it is one: what a program may reward,
        /// as it may a culture it plays on directly. Null for a real device.
        /// </summary>
        public IClosedLoop? Source { get; }

        /// <summary>Time of the stream's first sample, ms (the culture's, for a simulated one).</summary>
        public long StartMs { get; }

        /// <summary>Detections dropped after a pulse on their electrode, ms.</summary>
        public double BlankMs { get; }

        /// <inheritdoc />
        public int Rows => _stream.Format.Rows;

        /// <inheritdoc />
        public int Cols => _stream.Format.Cols;

        /// <inheritdoc />
        public long TimeMs => StartMs + _ms;

        /// <summary>Spikes found, blanked ones not counted.</summary>
        public long SpikesFound { get; private set; }

        /// <summary>Detections dropped as a pulse's artifact.</summary>
        public long SpikesBlanked { get; private set; }

        /// <summary>Pulses given (each a set of electrodes pulsed together).</summary>
        public long PulseCount { get; private set; }

        /// <summary>Longest time from a spike's peak to the read it was known after, ms.</summary>
        public double MaxLatencyMs { get; private set; }

        /// <summary>Mean time from a spike's peak to the read it was known after, ms.</summary>
        public double MeanLatencyMs => SpikesFound == 0 ? double.NaN : _latencySum / (double)SpikesFound * 1000 / _fs;

        /// <summary>Mean time from asking for a pulse to its delivery, ms.</summary>
        public double MeanPulseDelayMs => PulseCount == 0 ? double.NaN : _delaySum / (double)PulseCount * 1000 / _fs;

        /// <summary>Longest time from asking for a pulse to its delivery, ms.</summary>
        public double MaxPulseDelayMs { get; private set; }

        /// <summary>Detector, blanking and timing so far, one line.</summary>
        public string Description => string.Format(CultureInfo.InvariantCulture,
            "spikes found online in the raw signal ({0}); detections within {1} ms after a pulse on their electrode dropped as its artifact; "
            + "spike to program {2:0.0} ms on average (at most {3:0.0}), pulse asked to delivered {4:0.0} ms",
            _detector.Description, BlankMs, MeanLatencyMs, MaxLatencyMs, MeanPulseDelayMs);

        /// <summary>The stream's sample at the loop's present.</summary>
        private long Now => (long)Math.Ceiling(_ms * _fs / 1000);

        /// <inheritdoc />
        /// <exception cref="EndOfStreamException">the stream has ended</exception>
        public IReadOnlyList<ElectrodeSpike> Advance(int ms)
        {
            if (ms < 0) { throw new ArgumentOutOfRangeException(nameof(ms)); }
            _ms += ms;
            long now = Now;
            while (_stream.Position < now) { ReadChunk(); }
            var seen = new List<ElectrodeSpike>();
            while (_ready.Count > 0 && _ready.Peek().At <= now) { seen.Add(_ready.Dequeue().Spike); }
            return seen;
        }

        private void ReadChunk()
        {
            int n = _stream.Read(_raw, _cancel);
            if (n == 0) { throw new EndOfStreamException("The stream has ended."); }
            for (int ch = 0; ch < _raw.Length; ++ch)
            {
                ushort[] r = _raw[ch];
                double[] v = _uv[ch];
                for (int i = 0; i < n; ++i) { v[i] = r[i] < _table.Length ? _table[r[i]] : _table[^1]; }
            }
            _found.Clear();
            _detector.Process(_uv, n, _found);
            long at = _stream.Position;
            foreach (OnlineSpike s in _found.OrderBy(x => x.Peak).ThenBy(x => x.Channel))
            {
                if (Blanked(s)) { ++SpikesBlanked; continue; }
                ++SpikesFound;
                long latency = at - s.Peak;
                _latencySum += latency;
                MaxLatencyMs = Math.Max(MaxLatencyMs, latency * 1000 / _fs);
                _ready.Enqueue((at, new ElectrodeSpike(s.Channel, StartMs + (long)Math.Floor(s.Peak * 1000 / _fs))));
            }
            // Pulses whose blanking is over for any spike still to be reported.
            long old = at - _detector.DelaySamples - _stream.ChunkSamples - _blank;
            foreach (List<long> p in _pulsed) { p.RemoveAll(x => x < old); }
        }

        private bool Blanked(OnlineSpike s)
        {
            foreach (long p in _pulsed[s.Channel])
            {
                if (s.Peak >= p - _before && s.Peak < p + _blank) { return true; }
            }
            return false;
        }

        /// <inheritdoc />
        /// <exception cref="NotSupportedException">the device does not stimulate</exception>
        public void Stimulate(IReadOnlyCollection<int> channels)
        {
            if (channels.Count == 0) { return; }
            if (_stream is not IStimulatingStream stimulating) { throw new NotSupportedException("The device does not stimulate."); }
            long sample = stimulating.Stimulate(channels);
            foreach (int ch in channels) { _pulsed[ch].Add(sample); }
            long delay = Math.Max(0, sample - Now);
            _delaySum += delay;
            MaxPulseDelayMs = Math.Max(MaxPulseDelayMs, delay * 1000 / _fs);
            ++PulseCount;
        }

        /// <summary>Close the stream.</summary>
        public void Dispose() => _stream.Dispose();
    }
}
