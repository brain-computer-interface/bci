using System.Diagnostics;
using NeuroInterfaces;

namespace BrainComputer
{
    /// <summary>
    /// A live recording: reads a stream chunk by chunk on a worker and gives each chunk, in µV,
    /// to an online detector; the spikes found can be taken while it runs. Once it has
    /// stopped, the stream gives what was recorded.
    /// </summary>
    internal sealed class LiveSession
    {
        private readonly object _lock = new();
        private readonly List<OnlineSpike> _spikes = new();
        private readonly Stopwatch _clock = new();
        private long _position;

        public LiveSession(IBrainStream stream, IOnlineSpikeDetector? detector)
        {
            Stream = stream;
            Detector = detector;
        }

        /// <summary>The stream.</summary>
        public IBrainStream Stream { get; }

        /// <summary>The detector, or null for none.</summary>
        public IOnlineSpikeDetector? Detector { get; }

        /// <summary>Samples of each channel read so far.</summary>
        public long Position { get { lock (_lock) { return _position; } } }

        /// <summary>Seconds recorded.</summary>
        public double Seconds => Position / Stream.Format.SamplingRate;

        /// <summary>Wall-clock seconds since it started.</summary>
        public double Elapsed => _clock.Elapsed.TotalSeconds;

        /// <summary>Spikes found so far.</summary>
        public int SpikeCount { get { lock (_lock) { return _spikes.Count; } } }

        /// <summary>Whether the stream has ended by itself (not stopped).</summary>
        public bool Ended { get; private set; }

        /// <summary>The spikes found from the <paramref name="from"/>-th on.</summary>
        public OnlineSpike[] SpikesFrom(int from)
        {
            lock (_lock) { return from >= _spikes.Count ? Array.Empty<OnlineSpike>() : _spikes.GetRange(from, _spikes.Count - from).ToArray(); }
        }

        /// <summary>
        /// Read until the stream ends or <paramref name="cancel"/> stops it; then returns normally.
        /// Call once, on a worker.
        /// </summary>
        public void Run(CancellationToken cancel)
        {
            StreamFormat f = Stream.Format;
            int channels = f.Channels, size = Stream.ChunkSamples;
            var chunk = Enumerable.Range(0, channels).Select(_ => new ushort[size]).ToArray();
            var values = Enumerable.Range(0, channels).Select(_ => new double[size]).ToArray();
            // Every raw value once: a lookup instead of a conversion per sample.
            var uv = new double[Math.Max(f.MaxDigit, f.MinDigit) + 1];
            for (int v = 0; v < uv.Length; ++v) { uv[v] = f.ToAnalog((ushort)v); }
            var found = new List<OnlineSpike>();
            _clock.Start();
            try
            {
                while (true)
                {
                    int n = Stream.Read(chunk, cancel);
                    if (n == 0) { Ended = true; break; }
                    if (Detector != null)
                    {
                        for (int ch = 0; ch < channels; ++ch)
                        {
                            ushort[] c = chunk[ch];
                            double[] x = values[ch];
                            for (int i = 0; i < n; ++i) { x[i] = uv[Math.Min(c[i], uv.Length - 1)]; }
                        }
                        Detector.Process(values, n, found);
                    }
                    lock (_lock)
                    {
                        _spikes.AddRange(found);
                        _position = Stream.Position;
                    }
                    found.Clear();
                }
            }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested)
            {
                // Stopped.
            }
            finally
            {
                _clock.Stop();
            }
        }

        /// <summary>Channels and peaks of the spikes found, those whose peak lies within the recording.</summary>
        public (int[] Channels, long[] Peaks) Found()
        {
            lock (_lock)
            {
                var kept = _spikes.Where(s => s.Peak < _position).ToArray();
                return (kept.Select(s => s.Channel).ToArray(), kept.Select(s => s.Peak).ToArray());
            }
        }
    }
}
