using System.Diagnostics;

namespace NeuroInterfaces
{
    /// <summary>
    /// A recording played back as a stream, as a device would give it: chunk by chunk from
    /// <see cref="From"/>, in real time times <see cref="Speed"/> (0: as fast as it reads).
    /// Channels the recording lacks give the value nearest 0 µV. Positions are from
    /// <see cref="From"/>; <see cref="Recorded"/> is the recording itself, so a spike at
    /// position p lies at <see cref="From"/> + p in it.
    /// </summary>
    public sealed class RecordingStream : IBrainStream
    {
        private readonly IBrainRawData _raw;
        private readonly long _end;
        private readonly ushort _zero;
        private readonly Stopwatch _clock = new();
        private long _position;
        private bool _disposed;

        /// <summary>Play a recording back.</summary>
        /// <param name="raw">the recording</param>
        /// <param name="speed">real time times this; 0 for as fast as it reads</param>
        /// <param name="chunkMs">samples of one read, ms</param>
        /// <param name="from">first sample played</param>
        /// <exception cref="ArgumentException">a setting is out of range</exception>
        public RecordingStream(IBrainRawData raw, double speed = 1, int chunkMs = 10, long from = 0)
        {
            if (!(speed >= 0)) { throw new ArgumentOutOfRangeException(nameof(speed), "Speed must not be negative."); }
            if (chunkMs < 1) { throw new ArgumentOutOfRangeException(nameof(chunkMs), "A chunk must be at least 1 ms."); }
            if (!(raw.SamplingRate > 0)) { throw new ArgumentException("The recording's sampling rate is unknown."); }
            if (raw.R * raw.C == 0) { throw new ArgumentException("The recording has no channels."); }
            if (from < 0 || from >= raw.SamplesCnt) { throw new ArgumentOutOfRangeException(nameof(from), "The start lies outside the recording."); }
            _raw = raw;
            Speed = speed;
            From = from;
            _end = raw.SamplesCnt;
            Format = new StreamFormat((int)raw.R, (int)raw.C, raw.SamplingRate, raw.BitsADC, raw.MinDigitValue, raw.MaxDigitValue,
                raw.MinAnalogValue, raw.MaxAnalogValue);
            ChunkSamples = Math.Max(1, (int)Math.Round(chunkMs * raw.SamplingRate / 1000));
            // The raw value nearest 0 µV, for channels not recorded.
            double span = raw.MaxAnalogValue - raw.MinAnalogValue;
            double zero = span == 0 ? raw.MinDigitValue
                : raw.MinDigitValue + (0 - raw.MinAnalogValue) * (raw.MaxDigitValue - raw.MinDigitValue) / span;
            _zero = (ushort)Math.Clamp(Math.Round(zero), Math.Min(raw.MinDigitValue, raw.MaxDigitValue), Math.Max(raw.MinDigitValue, raw.MaxDigitValue));
        }

        /// <summary>Real time times this; 0: as fast as it reads.</summary>
        public double Speed { get; }

        /// <summary>The recording's sample the stream starts at.</summary>
        public long From { get; }

        /// <summary>Samples the stream gives at most.</summary>
        public long Length => _end - From;

        /// <inheritdoc />
        public StreamFormat Format { get; }

        /// <inheritdoc />
        public int ChunkSamples { get; }

        /// <inheritdoc />
        public long Position => _position;

        /// <inheritdoc />
        public int Read(ushort[][] chunk, CancellationToken cancel)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (chunk.Length < Format.Channels) { throw new ArgumentException("An array for every channel is needed.", nameof(chunk)); }
            long at = From + _position;
            if (at >= _end) { return 0; }
            cancel.ThrowIfCancellationRequested();
            if (!_clock.IsRunning) { _clock.Start(); }
            int n = (int)Math.Min(ChunkSamples, _end - at);
            for (int ch = 0; ch < Format.Channels; ++ch)
            {
                ushort[]? samples = _raw.GetRaw(ch, (int)at, n);
                if (samples == null || samples.Length < n) { Array.Fill(chunk[ch], _zero, 0, n); }
                else { Array.Copy(samples, chunk[ch], n); }
            }
            _position += n;

            if (Speed > 0)
            {
                // Not before the moment the last sample was recorded.
                double due = _position / Format.SamplingRate / Speed * 1000 - _clock.Elapsed.TotalMilliseconds;
                if (due > 1) { cancel.WaitHandle.WaitOne(TimeSpan.FromMilliseconds(due)); }
                cancel.ThrowIfCancellationRequested();
            }
            return n;
        }

        /// <inheritdoc />
        public IBrainRawData Recorded() => _raw;

        /// <summary>The recording stays open: it is not the stream's.</summary>
        public void Dispose() => _disposed = true;
    }
}
