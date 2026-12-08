using System.Diagnostics;
using DeviceSimulator;
using NeuroInterfaces;
using Xunit.Abstractions;

namespace BrainComputer.Tests
{
    /// <summary>An open recording played back as a stream.</summary>
    public class ReplayTests(ITestOutputHelper output)
    {
        private static readonly SimulatorSettings Small = new()
        {
            Rows = 2, Cols = 3, DurationS = 10, UnitsPerChannel = 1, FiringRateHz = 5, SpikeAmplitudeUv = 120,
        };

        private static ushort[][] Chunk(IBrainStream s) => Enumerable.Range(0, s.Format.Channels).Select(_ => new ushort[s.ChunkSamples]).ToArray();

        [Fact]
        public void RecordingStream_GivesTheRecordingFromItsStart()
        {
            SimulatedRecording rec = SpikeSimulator.Record(Small with { DurationS = 1 }, null, CancellationToken.None);
            using var stream = new RecordingStream(rec, speed: 0, chunkMs: 7, from: 1234);
            Assert.Equal(new StreamFormat(2, 3, rec.SamplingRate, rec.BitsADC, rec.MinDigitValue, rec.MaxDigitValue, rec.MinAnalogValue, rec.MaxAnalogValue),
                stream.Format);
            var chunk = Chunk(stream);
            var ch4 = new List<ushort>();
            int n;
            while ((n = stream.Read(chunk, CancellationToken.None)) > 0) { ch4.AddRange(chunk[4].Take(n)); }
            Assert.Equal(rec.SamplesCnt - 1234, stream.Position);
            Assert.Equal(rec.GetRaw(4, 1234, (int)(rec.SamplesCnt - 1234)), ch4);
            Assert.Same(rec, stream.Recorded());
            Assert.Throws<ArgumentOutOfRangeException>(() => new RecordingStream(rec, from: rec.SamplesCnt));
        }

        [Fact]
        public void RecordingStream_AChannelNotRecordedIsZero()
        {
            SimulatedRecording rec = SpikeSimulator.Record(Small with { DurationS = 0.1 }, null, CancellationToken.None);
            using var stream = new RecordingStream(new Missing(rec, 2), speed: 0);
            var chunk = Chunk(stream);
            int n = stream.Read(chunk, CancellationToken.None);
            Assert.All(chunk[2].Take(n), v => Assert.InRange(rec.ToAnalog(v), -rec.MaxAnalogValue / 1000, rec.MaxAnalogValue / 1000));
            Assert.Equal(rec.GetRaw(1, 0, n), chunk[1].Take(n));
        }

        [Fact]
        public void RecordingStream_KeepsToRealTime()
        {
            SimulatedRecording rec = SpikeSimulator.Record(Small with { DurationS = 1 }, null, CancellationToken.None);
            var stream = new RecordingStream(rec, speed: 1);
            var chunk = Chunk(stream);
            var clock = Stopwatch.StartNew();
            while (stream.Position < 6000) { stream.Read(chunk, CancellationToken.None); }
            Assert.True(clock.ElapsedMilliseconds >= 280, $"{clock.ElapsedMilliseconds} ms for 300 ms");
            using var cts = new CancellationTokenSource();
            cts.Cancel();
            Assert.ThrowsAny<OperationCanceledException>(() => stream.Read(chunk, cts.Token));
            stream.Dispose();
            Assert.Throws<ObjectDisposedException>(() => stream.Read(chunk, CancellationToken.None));
        }

        [Fact]
        public void Replay_FindsTheRecordingsSpikes_FromWhereItStarts()
        {
            SimulatedRecording rec = SpikeSimulator.Record(Small, null, CancellationToken.None);
            long from = (long)(3 * rec.SamplingRate);
            using var stream = new RecordingStream(rec, speed: 0, from: from);
            var plugin = new SpikeDetectorRMS.SpikeDetectorRMS { BlockWindows = 100 };
            var session = new LiveSession(stream, ((IOnlineDetection)plugin).CreateOnline(stream.Format));
            session.Run(CancellationToken.None);
            Assert.True(session.Ended);
            (int[] channels, long[] peaks) = session.Found();

            // In the recording's samples: from + the stream's.
            var found = channels.Zip(peaks.Select(p => p + from)).ToHashSet();
            long warm = from + (long)(0.1 * rec.SamplingRate);
            var truth = rec.Truth.Channels.Zip(rec.Truth.Peaks).Where(x => x.Second > warm).ToArray();
            long tolerance = (long)(0.0005 * rec.SamplingRate);
            int matched = truth.Count(t => Enumerable.Range((int)-tolerance, (int)(2 * tolerance + 1)).Any(d => found.Contains((t.First, t.Second + d))));
            output.WriteLine($"{truth.Length} true spikes after the start, {peaks.Length} found: {matched} matched");
            Assert.True(matched > 0.9 * truth.Length);
            Assert.DoesNotContain(found, f => f.Second < from);
        }

        [Fact]
        public void ReplayWindow_Opens()
        {
            SimulatedRecording rec = SpikeSimulator.Record(Small with { DurationS = 0.1 }, null, CancellationToken.None);
            Exception? error = null;
            var thread = new Thread(() =>
            {
                try
                {
                    using var parameters = new ReplayControl(rec, 100);
                    Assert.Equal(100, parameters.FromSample);
                    Assert.Equal(1, parameters.Speed);
                    using var form = new LiveForm("Replay", parameters, () => new RecordingStream(rec, parameters.Speed, from: parameters.FromSample),
                        new IDetectedSpikes[] { new SpikeDetectorRMS.SpikeDetectorRMS(), new SpikeDetectorEmphasizer.SpikeDetectorEmphasizer() }, "note");
                    form.Show();
                    Application.DoEvents();
                    form.Close();
                }
                catch (Exception ex) { error = ex; }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join();
            Assert.Null(error);
        }

        /// <summary>A recording with one channel not recorded.</summary>
        private sealed class Missing(IBrainRawData raw, int missing) : IBrainRawData
        {
            public uint R { get => raw.R; set { } }
            public uint C { get => raw.C; set { } }
            public double SamplingRate { get => raw.SamplingRate; set { } }
            public byte BitsADC { get => raw.BitsADC; set { } }
            public ushort MinDigitValue { get => raw.MinDigitValue; set { } }
            public ushort MaxDigitValue { get => raw.MaxDigitValue; set { } }
            public double MinAnalogValue { get => raw.MinAnalogValue; set { } }
            public double MaxAnalogValue { get => raw.MaxAnalogValue; set { } }
            public uint SamplesCnt { get => raw.SamplesCnt; set { } }
            public string GUIG { get => raw.GUIG; set { } }
            public double[]? GetAverage(int pos, int cnt) => raw.GetAverage(pos, cnt);
            public ushort[]? GetRaw(int r, int c, int pos, int cnt) => GetRaw(r * (int)C + c, pos, cnt);
            public ushort[]? GetRaw(int ch, int pos, int cnt) => ch == missing ? null : raw.GetRaw(ch, pos, cnt);
            public double[]? GetValue(int r, int c, int pos, int cnt) => GetValue(r * (int)C + c, pos, cnt);
            public double[]? GetValue(int ch, int pos, int cnt) => ch == missing ? null : raw.GetValue(ch, pos, cnt);
            public double[,] GetHeatMap(int pos) => raw.GetHeatMap(pos);
        }
    }
}
