using DeviceSimulator;
using NeuroInterfaces;
using SignalFilters;
using SpikeDetectorEmphasizer;
using SpikeDetectorFIR;
using Xunit.Abstractions;

namespace BrainComputer.Tests
{
    /// <summary>Emphasizer and FIR detection on a stream.</summary>
    public class OnlineDetectorsTests(ITestOutputHelper output)
    {
        private static readonly SimulatorSettings Small = new()
        {
            Rows = 2, Cols = 2, DurationS = 20, UnitsPerChannel = 1, FiringRateHz = 5, SpikeAmplitudeUv = 120,
        };

        private static StreamFormat FormatOf(IBrainRawData raw) => new((int)raw.R, (int)raw.C, raw.SamplingRate, raw.BitsADC,
            raw.MinDigitValue, raw.MaxDigitValue, raw.MinAnalogValue, raw.MaxAnalogValue);

        private static FilterSpec Causal(double hz) => FilterSpec.HighPass(hz, phase: FilterPhase.Causal);

        /// <summary>A recording fed to an online detector in chunks; the spikes and the stream position at each report.</summary>
        private static List<(OnlineSpike Spike, long ReportedAt)> Online(IBrainRawData raw, IOnlineSpikeDetector detector, int chunk)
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

        private static EmphasizerSettings Emphasizer(EmphasizerOperator op, ThresholdMethod method, double fs, double multiplier = 0) =>
            EmphasizerSettings.FromUserUnits(op, method, multiplier > 0 ? multiplier : SpikeDetectorEmphasizer.SpikeDetectorEmphasizer.DefaultMultiplier(op, method),
                SpikeDetectorEmphasizer.SpikeDetectorEmphasizer.DefaultThresholdMs(method), 0, 3, 1.5, 0.5, fs, Causal(100));

        [Theory]
        [InlineData(EmphasizerOperator.NEO, ThresholdMethod.Mean, 0)]
        [InlineData(EmphasizerOperator.NEO, ThresholdMethod.Median, 40)]
        [InlineData(EmphasizerOperator.ASO, ThresholdMethod.Mean, 0)]
        public void Emphasizer_MovingThresholds_FindWhatTheRecordingFinds(EmphasizerOperator op, ThresholdMethod method, double multiplier)
        {
            // Mean and median read only the samples before a crossing: live finds what the whole recording does (with the same causal filter).
            SimulatedRecording rec = SpikeSimulator.Record(Small with { DurationS = 5 }, null, CancellationToken.None);
            EmphasizerSettings s = Emphasizer(op, method, rec.SamplingRate, multiplier);
            var offline = SpikeDetectorEmphasizer.SpikeDetectorEmphasizer.Detect(rec, s, null, null, CancellationToken.None);
            var online = Online(rec, new OnlineEmphasizerDetector(s, FormatOf(rec)), 200);
            var a = offline.ChannelIdx.Zip(offline.PeakTimes).ToArray();
            var b = online.Select(x => (x.Spike.Channel, x.Spike.Peak)).ToArray();
            double same = Matched(a, b, 0), back = Matched(b, a, 0);
            output.WriteLine($"{op} {method}: {a.Length} offline, {b.Length} online; {same:P1} of offline found online, {back:P1} of online offline");
            Assert.NotEmpty(a);
            Assert.True(same > 0.98 && back > 0.98, $"{same:P1} / {back:P1}");
        }

        [Theory]
        [InlineData(EmphasizerOperator.MTEO, ThresholdMethod.Block)]
        [InlineData(EmphasizerOperator.NEO, ThresholdMethod.Block)]
        [InlineData(EmphasizerOperator.MTEO, ThresholdMethod.Median)]
        public void Emphasizer_FindsTheTrueSpikes_SoonAfterTheirPeaks(EmphasizerOperator op, ThresholdMethod method)
        {
            SimulatedRecording rec = SpikeSimulator.Record(Small, null, CancellationToken.None);
            EmphasizerSettings s = Emphasizer(op, method, rec.SamplingRate);
            var detector = new OnlineEmphasizerDetector(s, FormatOf(rec));
            var found = Online(rec, detector, 200);
            var offline = SpikeDetectorEmphasizer.SpikeDetectorEmphasizer.Detect(rec, s, null, null, CancellationToken.None);
            long tolerance = (long)(0.0005 * rec.SamplingRate);
            long first = OnlineEmphasizerDetector.StartWindows * detector.Settings.WindowSamples;
            var truth = rec.Truth.Channels.Zip(rec.Truth.Peaks).Where(x => x.Second > first).ToArray();
            var online = found.Select(x => (x.Spike.Channel, x.Spike.Peak)).Where(x => x.Peak > first).ToArray();
            var whole = offline.ChannelIdx.Zip(offline.PeakTimes).Where(x => x.Second > first).ToArray();
            double recall = Matched(truth, online, tolerance), precision = Matched(online, truth, tolerance);
            double recallOff = Matched(truth, whole, tolerance), precisionOff = Matched(whole, truth, tolerance);
            output.WriteLine($"{op} {method}: {truth.Length} true, {online.Length} online: recall {recall:P1}, precision {precision:P1}; "
                + $"whole recording {whole.Length}: recall {recallOff:P1}, precision {precisionOff:P1}");
            // As good as on the whole recording, the threshold coming from the last block instead of this one.
            Assert.True(recall > 0.7 && recall > recallOff - 0.03, $"recall {recall:P1}");
            Assert.True(precision > 0.8 && precision > precisionOff - 0.03, $"precision {precision:P1}");
            Assert.All(found, x => Assert.InRange(x.ReportedAt - x.Spike.Peak, 1, 200 + detector.DelaySamples));
        }

        [Fact]
        public void Emphasizer_TheChunksDoNotMatter()
        {
            SimulatedRecording rec = SpikeSimulator.Record(Small with { DurationS = 5, UnitsPerChannel = 2 }, null, CancellationToken.None);
            EmphasizerSettings s = Emphasizer(EmphasizerOperator.MTEO, ThresholdMethod.Block, rec.SamplingRate);
            var a = Online(rec, new OnlineEmphasizerDetector(s, FormatOf(rec)), 7).Select(x => x.Spike).OrderBy(x => x.Channel).ThenBy(x => x.Peak);
            var b = Online(rec, new OnlineEmphasizerDetector(s, FormatOf(rec)), 1000).Select(x => x.Spike).OrderBy(x => x.Channel).ThenBy(x => x.Peak);
            Assert.NotEmpty(a);
            Assert.Equal(a, b);
        }

        private static FirSettings Fir(double fs) => FirSettings.FromUserUnits(1.5, 5, 2, 8, 0.65, 0, 0, 3, 1.5, 0.5, fs, Causal(300));

        [Fact]
        public void Fir_LearnsThenFindsTheTrueSpikes_SoonAfterTheirPeaks()
        {
            SimulatedRecording rec = SpikeSimulator.Record(Small, null, CancellationToken.None);
            var detector = new OnlineFirDetector(Fir(rec.SamplingRate), FormatOf(rec));
            var found = Online(rec, detector, 200);
            long training = detector.Settings.TrainingSamples;
            Assert.All(detector.Models, m => Assert.NotNull(m));
            output.WriteLine(string.Join("; ", detector.Models.Select(m => $"SNR {m!.Snr:0.00} threshold {m.Threshold:0.00} {m.Reason}")));
            Assert.All(found, x => Assert.True(x.Spike.Peak >= training - detector.Settings.TemplateSamples));

            long tolerance = (long)(0.0005 * rec.SamplingRate);
            var truth = rec.Truth.Channels.Zip(rec.Truth.Peaks).Where(x => x.Second > training + 100).ToArray();
            var online = found.Select(x => (x.Spike.Channel, x.Spike.Peak)).Where(x => x.Peak > training + 100).ToArray();
            double recall = Matched(truth, online, tolerance), precision = Matched(online, truth, tolerance);
            output.WriteLine($"{truth.Length} true after training, {online.Length} online: recall {recall:P1}, precision {precision:P1}");
            Assert.True(recall > 0.8, $"recall {recall:P1}");
            Assert.True(precision > 0.9, $"precision {precision:P1}");
            Assert.All(found, x => Assert.InRange(x.ReportedAt - x.Spike.Peak, 1, 200 + detector.DelaySamples));
        }

        [Fact]
        public void Fir_TheChunksDoNotMatter()
        {
            SimulatedRecording rec = SpikeSimulator.Record(Small with { DurationS = 8 }, null, CancellationToken.None);
            var a = Online(rec, new OnlineFirDetector(Fir(rec.SamplingRate), FormatOf(rec)), 7).Select(x => x.Spike).OrderBy(x => x.Channel).ThenBy(x => x.Peak);
            var b = Online(rec, new OnlineFirDetector(Fir(rec.SamplingRate), FormatOf(rec)), 1000).Select(x => x.Spike).OrderBy(x => x.Channel).ThenBy(x => x.Peak);
            Assert.NotEmpty(a);
            Assert.Equal(a, b);
        }

        [Fact]
        public void Plugins_MakeOnlineDetectors_FirOnFewChannelsOnly()
        {
            var four = new StreamFormat(2, 2, 20000, 12, 0, 4095, -4125, 4125);
            var many = four with { Rows = 3, Cols = 3 };

            var emphasizer = new SpikeDetectorEmphasizer.SpikeDetectorEmphasizer { Multiplier = 9 };
            var e = Assert.IsType<OnlineEmphasizerDetector>(((IOnlineDetection)emphasizer).CreateOnline(many));
            Assert.Equal(9, e.Settings.Multiplier);
            Assert.Equal(FilterPhase.Causal, e.Settings.Filter!.Phase);
            Assert.Equal("Emphasizer", e.MethodName);

            var fir = new SpikeDetectorFIR.SpikeDetectorFIR { TrainingS = 3 };
            var f = Assert.IsType<OnlineFirDetector>(((IOnlineDetection)fir).CreateOnline(four with { Rows = 2, Cols = 4 }));
            Assert.Equal(60_000, f.Settings.TrainingSamples);
            Assert.Equal(FilterPhase.Causal, f.Settings.Filter!.Phase);
            var error = Assert.Throws<ArgumentException>(() => ((IOnlineDetection)fir).CreateOnline(many));
            Assert.Contains(OnlineFirDetector.MaxChannels.ToString(), error.Message);
        }
    }
}
