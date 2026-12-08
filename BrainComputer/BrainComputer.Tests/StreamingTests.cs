using System.Diagnostics;
using DeviceSimulator;
using MorphologyReconstruction;
using NeuroInterfaces;
using SpikeDetectorRMS;
using Xunit.Abstractions;

namespace BrainComputer.Tests
{
    /// <summary>Live recording: the culture's stream, online detection, and the chain to morphology.</summary>
    public class StreamingTests(ITestOutputHelper output)
    {
        private static readonly CultureSettings Culture = new()
        {
            Rows = 12, Cols = 12, Neurons = 60, SynapsesPerNeuron = 20, BackgroundHz = 5, VelocityElectrodesPerMs = 10, Seed = 5,
        };

        private static readonly SimulatorSettings Signal = new() { DurationS = 20, SpikeAmplitudeUv = 150, LfpAmplitudeUv = 0 };

        private static StreamFormat FormatOf(IBrainRawData raw) => new((int)raw.R, (int)raw.C, raw.SamplingRate, raw.BitsADC,
            raw.MinDigitValue, raw.MaxDigitValue, raw.MinAnalogValue, raw.MaxAnalogValue);

        private static RmsSettings Rms(double fs) => RmsSettings.FromUserUnits(5, windowMs: 3, blockWindows: 100, prePostRatio: 0.5, fs,
            filter: SignalFilters.FilterSpec.HighPass(100));

        /// <summary>A recording fed to an online detector in chunks; the spikes and the stream position at each report.</summary>
        private static List<(OnlineSpike Spike, long ReportedAt)> Online(IBrainRawData raw, OnlineRmsDetector detector, int chunk)
        {
            int channels = (int)(raw.R * raw.C);
            var values = Enumerable.Range(0, channels).Select(_ => new double[chunk]).ToArray();
            var found = new List<OnlineSpike>();
            var all = new List<(OnlineSpike, long)>();
            for (long start = 0; start < raw.SamplesCnt; start += chunk)
            {
                int n = (int)Math.Min(chunk, raw.SamplesCnt - start);
                for (int ch = 0; ch < channels; ++ch) { raw.GetValue(ch, (int)start, n)!.CopyTo(values[ch], 0); }
                detector.Process(values, n, found);
                all.AddRange(found.Select(s => (s, start + n)));
                found.Clear();
            }
            return all;
        }

        /// <summary>Share of <paramref name="a"/> with a spike of <paramref name="b"/> on its channel within <paramref name="tolerance"/> samples.</summary>
        private static double Matched(IEnumerable<(int Ch, long Peak)> a, IEnumerable<(int Ch, long Peak)> b, long tolerance)
        {
            var byCh = b.GroupBy(x => x.Ch).ToDictionary(g => g.Key, g => g.Select(x => x.Peak).Order().ToArray());
            int total = 0, hit = 0;
            foreach ((int ch, long p) in a)
            {
                ++total;
                if (!byCh.TryGetValue(ch, out long[]? peaks)) { continue; }
                int i = Array.BinarySearch(peaks, p);
                if (i < 0) { i = ~i; }
                if ((i < peaks.Length && peaks[i] - p <= tolerance) || (i > 0 && p - peaks[i - 1] <= tolerance)) { ++hit; }
            }
            return total == 0 ? double.NaN : (double)hit / total;
        }

        [Fact]
        public void OnlineRms_FindsTheTrueSpikes_SoonAfterTheirPeaks()
        {
            var s = new SimulatorSettings { Rows = 4, Cols = 4, DurationS = 20, UnitsPerChannel = 1, FiringRateHz = 5, SpikeAmplitudeUv = 120 };
            SimulatedRecording rec = SpikeSimulator.Record(s, null, CancellationToken.None);
            var detector = new OnlineRmsDetector(Rms(rec.SamplingRate), FormatOf(rec));
            var found = Online(rec, detector, 200);

            long tolerance = (long)(0.0005 * rec.SamplingRate);
            // Spikes in the first windows come before any threshold.
            long first = OnlineRmsDetector.StartWindows * detector.Settings.WindowSamples;
            var truth = rec.Truth.Channels.Zip(rec.Truth.Peaks).Where(x => x.Second > first).ToArray();
            var online = found.Select(x => (x.Spike.Channel, x.Spike.Peak)).ToArray();
            double recall = Matched(truth, online, tolerance), precision = Matched(online, truth, tolerance);
            output.WriteLine($"{truth.Length} true, {online.Length} online: recall {recall:P1}, precision {precision:P1}");
            Assert.True(recall > 0.9, $"recall {recall:P1}");
            Assert.True(precision > 0.9, $"precision {precision:P1}");
            // Reported within the delay after the chunk its peak lies in.
            Assert.All(found, x => Assert.InRange(x.ReportedAt - x.Spike.Peak, 1, 200 + detector.DelaySamples));
        }

        [Fact]
        public void OnlineRms_TheChunksDoNotMatter()
        {
            var s = new SimulatorSettings { Rows = 2, Cols = 3, DurationS = 5, UnitsPerChannel = 2 };
            SimulatedRecording rec = SpikeSimulator.Record(s, null, CancellationToken.None);
            var a = Online(rec, new OnlineRmsDetector(Rms(rec.SamplingRate), FormatOf(rec)), 7).Select(x => x.Spike).OrderBy(x => x.Channel).ThenBy(x => x.Peak);
            var b = Online(rec, new OnlineRmsDetector(Rms(rec.SamplingRate), FormatOf(rec)), 1000).Select(x => x.Spike).OrderBy(x => x.Channel).ThenBy(x => x.Peak);
            Assert.NotEmpty(a);
            Assert.Equal(a, b);
        }

        [Fact]
        public void OnlineRms_ThePluginMakesOneWithItsParameters()
        {
            var plugin = new SpikeDetectorRMS.SpikeDetectorRMS { Threshold = 4.5 };
            var format = new StreamFormat(2, 2, 20000, 12, 0, 4095, -4125, 4125);
            var online = Assert.IsType<OnlineRmsDetector>(((IOnlineDetection)plugin).CreateOnline(format));
            Assert.Equal(4.5, online.Settings.Threshold);
            Assert.Equal(SignalFilters.FilterPhase.Causal, online.Settings.Filter!.Phase);
            Assert.Equal("RMS", online.MethodName);
        }

        [Fact]
        public void CultureStream_ChunksAreTheRecordingWithItsTruth()
        {
            var culture = new CultureNetwork(Culture);
            var fired = new List<(int, long)>();
            culture.NeuronFired = (i, t) => fired.Add((i, t));
            using var stream = new CultureStream(Signal with { DurationS = 2 }, culture, speed: 0);
            var chunk = Enumerable.Range(0, stream.Format.Channels).Select(_ => new ushort[stream.ChunkSamples]).ToArray();
            var ch5 = new List<ushort>();
            int n;
            while ((n = stream.Read(chunk, CancellationToken.None)) > 0) { ch5.AddRange(chunk[5].Take(n)); }

            Assert.Equal(40_000, stream.Position);
            SimulatedRecording rec = stream.Recording();
            Assert.Equal(40_000u, rec.SamplesCnt);
            Assert.Equal(ch5, rec.GetRaw(5, 0, 40_000));
            Assert.Equal(Culture.Neurons, rec.Neurons.Count);
            Assert.NotNull(rec.Culture);
            // Every spike of the culture within the recording is in the truth, within its millisecond.
            int within = fired.Count(f => f.Item2 < 1998);
            output.WriteLine($"{fired.Count} fired, {rec.Truth.Count} in the truth");
            Assert.InRange(rec.Truth.Count, within - 10, fired.Count);
            for (int k = 0; k < rec.Truth.Count; ++k)
            {
                long ms = (long)Math.Floor(rec.Truth.Peaks[k] * 1000 / rec.SamplingRate);
                Assert.Contains((rec.Culture!.Neurons[rec.Truth.Units[k]], ms), fired);
            }
            Assert.Equal(0, stream.Read(chunk, CancellationToken.None));
        }

        [Fact]
        public void CultureStream_ChunkSizeDoesNotChangeTheSignal()
        {
            SimulatedRecording Run(int chunkMs)
            {
                using var stream = new CultureStream(Signal with { DurationS = 0.5 }, new CultureNetwork(Culture), speed: 0, chunkMs: chunkMs);
                var chunk = Enumerable.Range(0, stream.Format.Channels).Select(_ => new ushort[stream.ChunkSamples]).ToArray();
                while (stream.Read(chunk, CancellationToken.None) > 0) { }
                return stream.Recording();
            }
            SimulatedRecording a = Run(3), b = Run(25);
            Assert.Equal(a.Truth.Peaks, b.Truth.Peaks);
            for (int ch = 0; ch < 144; ch += 13) { Assert.Equal(a.GetRaw(ch, 0, 10_000), b.GetRaw(ch, 0, 10_000)); }
        }

        [Fact]
        public void CultureStream_KeepsToRealTime_AndGivesTheCultureBack()
        {
            var culture = new CultureNetwork(Culture);
            Action<int, long> mine = (i, t) => { };
            culture.NeuronFired = mine;
            var stream = new CultureStream(Signal, culture, speed: 1);
            var chunk = Enumerable.Range(0, stream.Format.Channels).Select(_ => new ushort[stream.ChunkSamples]).ToArray();
            var clock = Stopwatch.StartNew();
            while (stream.Position < 6000) { stream.Read(chunk, CancellationToken.None); }
            Assert.True(clock.ElapsedMilliseconds >= 280, $"{clock.ElapsedMilliseconds} ms for 300 ms");
            using var cts = new CancellationTokenSource();
            cts.Cancel();
            Assert.ThrowsAny<OperationCanceledException>(() => stream.Read(chunk, cts.Token));
            stream.Dispose();
            Assert.Same(mine, culture.NeuronFired);
            Assert.Throws<ObjectDisposedException>(() => stream.Read(chunk, CancellationToken.None));
        }

        [Fact]
        public void SimulatorDevice_StreamsOnlyACulture()
        {
            IStreamingDevice device = new SimulatedDevice();
            Assert.Throws<InvalidOperationException>(() => device.OpenStream());
        }

        [Fact]
        public void Live_CultureToMorphology()
        {
            // The culture streamed as fast as it goes, spikes found online, then the morphology.
            using var stream = new CultureStream(Signal, new CultureNetwork(Culture), speed: 0);
            var plugin = new SpikeDetectorRMS.SpikeDetectorRMS { BlockWindows = 100 };
            var session = new LiveSession(stream, ((IOnlineDetection)plugin).CreateOnline(stream.Format));
            session.Run(CancellationToken.None);
            Assert.True(session.Ended);
            output.WriteLine($"{session.Seconds:0.0} s in {session.Elapsed:0.0} s");

            SimulatedRecording rec = stream.Recording();
            (int[] channels, long[] peaks) = session.Found();
            var r = new ReconstructionSettings();
            SpikeInput input = MorphologyReconstructor.InputOf(rec, channels, peaks, null, r);
            ReconstructionResult result = Reconstructor.Reconstruct(input, r, null, CancellationToken.None);
            MorphologyScore score = MorphologyScore.Compare(rec.Morphology, result.Neurons);
            int homes = rec.Neurons.Select(n => n.SomaChannel(Culture.Cols)).Distinct().Count();
            output.WriteLine($"{rec.Truth.Count} true spikes, {peaks.Length} found online; {homes} electrodes nearest a soma");
            output.WriteLine(score.Summary);

            Assert.True(score.Matched >= homes * 0.6, $"matched {score.Matched} of {homes} electrodes");
            Assert.Equal(0, score.Extra);
            Assert.True(score.WithVelocity >= 4 && score.VelocityError < 0.1, $"velocity error {score.VelocityError:P0} on {score.WithVelocity}");
        }

        [Fact]
        public void LiveWindow_Opens()
        {
            Exception? error = null;
            var thread = new Thread(() =>
            {
                try
                {
                    using var form = new LiveForm(new SimulatedDevice(), new IDetectedSpikes[] { new SpikeDetectorRMS.SpikeDetectorRMS() });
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
    }
}
