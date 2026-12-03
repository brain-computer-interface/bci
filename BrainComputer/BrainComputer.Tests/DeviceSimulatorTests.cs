using BrainComputer.Collections;
using ControlsUI;
using DeviceSimulator;
using NeuroInterfaces;
using SpikeDetectorRMS;

namespace BrainComputer.Tests
{
    public class DeviceSimulatorTests
    {
        private static readonly SimulatorSettings Small = new()
        {
            Rows = 2, Cols = 3, SamplingRate = 20000, DurationS = 2, UnitsPerChannel = 2, FiringRateHz = 10,
        };

        [Fact]
        public void Record_HasTheGridAndAdcOfTheSettings()
        {
            SimulatedRecording rec = SpikeSimulator.Record(Small, null, CancellationToken.None);

            Assert.Equal(2u, rec.R);
            Assert.Equal(3u, rec.C);
            Assert.Equal(40000u, rec.SamplesCnt);
            Assert.Equal(20000, rec.SamplingRate);
            Assert.Equal(4095, rec.MaxDigitValue);
            Assert.Equal(-4125, rec.MinAnalogValue);
            Assert.Equal(4125, rec.MaxAnalogValue);
            Assert.Equal(40000, rec.GetValue(5, 0, 40000)!.Length);
            Assert.Equal(rec.GetRaw(1, 2, 100, 50), rec.GetRaw(5, 100, 50));
        }

        [Fact]
        public void Record_SameSettings_SameRecording()
        {
            SimulatedRecording a = SpikeSimulator.Record(Small, null, CancellationToken.None);
            SimulatedRecording b = SpikeSimulator.Record(Small, null, CancellationToken.None);
            SimulatedRecording c = SpikeSimulator.Record(Small with { Seed = 2 }, null, CancellationToken.None);

            Assert.Equal(a.GetRaw(4, 0, 40000), b.GetRaw(4, 0, 40000));
            Assert.Equal(a.Truth.Peaks, b.Truth.Peaks);
            Assert.NotEqual(a.GetRaw(4, 0, 40000), c.GetRaw(4, 0, 40000));
        }

        [Fact]
        public void Record_OutOfRange_IsNull()
        {
            SimulatedRecording rec = SpikeSimulator.Record(Small, null, CancellationToken.None);

            Assert.Null(rec.GetRaw(6, 0, 10));
            Assert.Null(rec.GetRaw(-1, 0, 10));
            Assert.Null(rec.GetRaw(0, 39995, 10));
            Assert.Null(rec.GetRaw(0, -1, 10));
            Assert.Null(rec.GetRaw(0, 0, 0));
            Assert.Null(rec.GetRaw(2, 0, 0, 10));
            Assert.Null(rec.GetValue(0, 3, 0, 10));
            Assert.All(rec.GetHeatMap(40000).Cast<double>(), v => Assert.True(double.IsNaN(v)));
        }

        [Fact]
        public void Truth_FiringRateAndRefractoryPeriod()
        {
            SimulatedRecording rec = SpikeSimulator.Record(Small with { DurationS = 20 }, null, CancellationToken.None);
            GroundTruth t = rec.Truth;

            // 6 electrodes × 2 neurons × 10 Hz × 20 s.
            Assert.InRange(t.Count, 2400 * 0.85, 2400 * 1.15);
            Assert.Equal(t.Peaks.OrderBy(p => p), t.Peaks);
            int refractory = (int)(SpikeSimulator.RefractoryS * 20000);
            foreach (var unit in Enumerable.Range(0, t.Count).GroupBy(i => (t.Channels[i], t.Units[i])))
            {
                long[] peaks = unit.Select(i => t.Peaks[i]).ToArray();
                Assert.All(peaks.Zip(peaks.Skip(1)), p => Assert.True(p.Second - p.First >= refractory));
            }
        }

        [Fact]
        public void Truth_PeaksAreTroughsOfTheSignal()
        {
            // Without noise and LFP a spike's peak is its minimum, down to the neuron's amplitude.
            var s = Small with { NoiseRmsUv = 0, LfpAmplitudeUv = 0, UnitsPerChannel = 1, FiringRateHz = 2, SpikeAmplitudeUv = 200 };
            SimulatedRecording rec = SpikeSimulator.Record(s, null, CancellationToken.None);

            Assert.NotEqual(0, rec.Truth.Count);
            for (int i = 0; i < rec.Truth.Count; ++i)
            {
                int peak = (int)rec.Truth.Peaks[i];
                double[] x = rec.GetValue(rec.Truth.Channels[i], peak - 10, 21)!;
                Assert.Equal(x.Min(), x[10]);
                Assert.InRange(x[10], -200 * (1 + SpikeSimulator.AmplitudeJitter) - 3, -200 * (1 - SpikeSimulator.AmplitudeJitter) + 3);
            }
        }

        [Fact]
        public void Noise_HasTheRmsOfTheSettings()
        {
            var s = Small with { UnitsPerChannel = 0, LfpAmplitudeUv = 0, NoiseRmsUv = 20 };
            SimulatedRecording rec = SpikeSimulator.Record(s, null, CancellationToken.None);

            double[] x = rec.GetValue(0, 0, 40000)!;
            double mean = x.Average();
            double rms = Math.Sqrt(x.Average(v => (v - mean) * (v - mean)));
            Assert.InRange(rms, 19, 21);
            Assert.Equal(0, rec.Truth.Count);
        }

        [Fact]
        public void Record_ReportsProgressAndCanBeCancelled()
        {
            var reported = new List<int>();
            SpikeSimulator.Record(Small, new SyncProgress(reported.Add), CancellationToken.None);
            Assert.Equal(100, reported[^1]);
            Assert.Equal(reported.OrderBy(p => p), reported);

            using var cts = new CancellationTokenSource();
            cts.Cancel();
            Assert.ThrowsAny<OperationCanceledException>(() => SpikeSimulator.Record(Small, null, cts.Token));
        }

        [Fact]
        public void Validate_RejectsTooLargeRecordings()
        {
            var s = Small with { Rows = 64, Cols = 64, DurationS = 100 };
            Assert.Throws<ArgumentException>(() => SpikeSimulator.Record(s, null, CancellationToken.None));
            Assert.Throws<ArgumentException>(() => (Small with { Rows = 0 }).Validate());
        }

        [Fact]
        public void RmsDetector_FindsTheSimulatedSpikes()
        {
            // No LFP: the RMS detector has no high-pass, so a slow LFP raises its threshold.
            var s = Small with { UnitsPerChannel = 1, SpikeAmplitudeUv = 150, FiringRateHz = 5, DurationS = 10, LfpAmplitudeUv = 0 };
            SimulatedRecording rec = SpikeSimulator.Record(s, null, CancellationToken.None);
            var settings = RmsSettings.FromUserUnits(6, windowMs: 3, blockWindows: 100, prePostRatio: 0.5, s.SamplingRate);

            RmsResult found = SpikeDetectorRMS.SpikeDetectorRMS.Detect(rec, settings, null, null, CancellationToken.None);

            // Each true spike has a detection on its channel within 0.5 ms.
            int tolerance = 10;
            int hits = Enumerable.Range(0, rec.Truth.Count).Count(i => Enumerable.Range(0, found.PeakTimes.Length)
                .Any(j => found.ChannelIdx[j] == rec.Truth.Channels[i] && Math.Abs(found.PeakTimes[j] - rec.Truth.Peaks[i]) <= tolerance));
            Assert.True(hits >= 0.95 * rec.Truth.Count, $"{hits} of {rec.Truth.Count} found");
            Assert.True(found.PeakTimes.Length <= 1.05 * rec.Truth.Count, $"{found.PeakTimes.Length} found for {rec.Truth.Count}");
        }

        [Fact]
        public void GroundTruth_RoundTripsThroughSpikeCsv()
        {
            SimulatedRecording rec = SpikeSimulator.Record(Small, null, CancellationToken.None);
            var writer = new StringWriter();
            SpikeCsv.Write(writer, SimulatorControl.Comment(Small), (int)rec.C, rec.SamplingRate, rec.Truth.Channels, rec.Truth.Peaks);

            var (channels, peaks) = SpikeCsv.Read(new StringReader(writer.ToString()));
            Assert.Equal(rec.Truth.Channels, channels);
            Assert.Equal(rec.Truth.Peaks, peaks);
        }

        [Fact]
        public void Device_PrepareRecording_RecordsWhatThePanelShows()
        {
            var device = new SimulatedDevice();
            var job = device.PrepareRecording();
            IBrainRawData raw = job(new Progress<int>(), CancellationToken.None);

            var rec = Assert.IsType<SimulatedRecording>(raw);
            Assert.Equal(new SimulatorSettings(), rec.Settings);
            device.Recorded(raw);
        }

        [Fact]
        public void PluginLoader_FindsTheSimulator()
        {
            // The test output holds the plugin DLLs, as the application's folder does.
            var devices = PluginLoader.Load<IBrainDevice>(AppContext.BaseDirectory);
            Assert.Contains(devices, d => d.Name == "Simulator");
        }

        private sealed class SyncProgress(Action<int> report) : IProgress<int>
        {
            public void Report(int value) => report(value);
        }
    }
}
