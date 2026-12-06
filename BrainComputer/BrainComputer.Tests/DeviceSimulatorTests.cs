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
        public void Spread_SomaSpikeOnItsElectrodeAndSmallerAround()
        {
            // One neuron, no noise: its spike at the electrode nearest the soma, falling with distance.
            var s = Small with
            {
                Rows = 8, Cols = 8, Neurons = 1, NoiseRmsUv = 0, LfpAmplitudeUv = 0, FiringRateHz = 5, SpikeAmplitudeUv = 200, AxonAmplitudeUv = 0,
            };
            SimulatedRecording rec = SpikeSimulator.Record(s, null, CancellationToken.None);
            SimulatedNeuron n = Assert.Single(rec.Neurons);
            int home = n.SomaChannel(8);
            Assert.NotEqual(0, rec.Truth.Count);
            Assert.All(rec.Truth.Channels, ch => Assert.Equal(home, ch));
            Assert.All(rec.Truth.Units, u => Assert.Equal(0, u));

            int peak = (int)rec.Truth.Peaks[0];
            double Trough(int ch) => rec.GetValue(ch, peak - 5, 11)!.Min();
            double Expected(int ch)
            {
                double d = Math.Sqrt(Math.Pow(ch / 8 - n.SomaRow, 2) + Math.Pow(ch % 8 - n.SomaCol, 2)) * s.PitchUm;
                return -n.AmplitudeUv / (1 + d * d / (SpikeSimulator.SomaFalloffUm * SpikeSimulator.SomaFalloffUm));
            }
            // Amplitude jitter ±10 %, ADC step 2 µV.
            foreach (int ch in new[] { home, (home + 1) % 64, (home + 8) % 64 })
            {
                Assert.InRange(Trough(ch), Expected(ch) * 1.1 - 3, Expected(ch) * 0.9 + 3);
            }
        }

        [Fact]
        public void Spread_AxonSpikeArrivesLaterFartherAlong()
        {
            // A soma spike too small to hide it: on electrodes right at the axon, the axonal spike's
            // trough comes path / velocity after the soma's.
            var s = Small with
            {
                Rows = 16, Cols = 16, Neurons = 1, NoiseRmsUv = 0, LfpAmplitudeUv = 0, FiringRateHz = 2, SpikeAmplitudeUv = 1,
                AxonAmplitudeUv = 50, AxonLengthUm = 2000,
            };
            SimulatedRecording rec = SpikeSimulator.Record(s, null, CancellationToken.None);
            SimulatedNeuron n = Assert.Single(rec.Neurons);
            Assert.Equal(s.VelocityMps * 1000 / s.PitchUm, n.VelocityElectrodesPerMs, 9);
            Assert.True(n.AxonLength > 3, $"axon {n.AxonLength:0.0} electrodes");

            var path = new double[n.AxonRows.Length];
            for (int j = 1; j < path.Length; ++j)
            {
                path[j] = path[j - 1] + Math.Sqrt(Math.Pow(n.AxonRows[j] - n.AxonRows[j - 1], 2) + Math.Pow(n.AxonCols[j] - n.AxonCols[j - 1], 2));
            }
            int peak = (int)rec.Truth.Peaks[0];
            int checkedElectrodes = 0;
            for (int ch = 0; ch < 256; ++ch)
            {
                int near = Enumerable.Range(0, path.Length).MinBy(j => Math.Pow(n.AxonRows[j] - ch / 16, 2) + Math.Pow(n.AxonCols[j] - ch % 16, 2));
                double d = Math.Sqrt(Math.Pow(n.AxonRows[near] - ch / 16, 2) + Math.Pow(n.AxonCols[near] - ch % 16, 2));
                if (d > 0.1 || path[near] < 2) { continue; }
                double expected = path[near] / n.VelocityElectrodesPerMs / 1000 * s.SamplingRate;
                double[] x = rec.GetValue(ch, peak, (int)expected + 20)!;
                int trough = Array.IndexOf(x, x.Min());
                Assert.InRange(trough, expected - 1.5, expected + 1.5);
                ++checkedElectrodes;
            }
            Assert.True(checkedElectrodes > 0);
        }

        [Fact]
        public void Spread_ValidatesItsSettings()
        {
            Assert.Throws<ArgumentException>(() => (Small with { Neurons = -1 }).Validate());
            Assert.Throws<ArgumentException>(() => (Small with { PitchUm = 0 }).Validate());
            Assert.Throws<ArgumentException>(() => (Small with { VelocityMps = 0 }).Validate());
            (Small with { Neurons = 5 }).Validate();
            Assert.Throws<ArgumentException>(() => (Small with { BranchesPerMm = -1 }).Validate());
            Assert.Throws<ArgumentException>(() => (Small with { VelocitySpread = 1 }).Validate());
            Assert.Throws<ArgumentException>(() => (Small with { BurstRateHz = -1 }).Validate());
            Assert.Throws<ArgumentException>(() => (Small with { BurstMs = 0 }).Validate());
        }

        private static readonly SimulatorSettings Morphology = new()
        {
            Rows = 16, Cols = 16, SamplingRate = 20000, DurationS = 2, Neurons = 8, FiringRateHz = 5, LfpAmplitudeUv = 0,
        };

        [Fact]
        public void Morphology_BranchesAndDendritesWhenAskedFor()
        {
            SimulatedRecording plain = SpikeSimulator.Record(Morphology, null, CancellationToken.None);
            Assert.All(plain.Neurons, n => Assert.Equal(0, n.Axon.BranchPoints));
            Assert.All(plain.Neurons, n => Assert.Equal(0, n.Dendrites.Count));

            var rich = Morphology with { BranchesPerMm = 4, Dendrites = 3, AisLengthUm = 30, VelocitySpread = 0.3 };
            SimulatedRecording rec = SpikeSimulator.Record(rich, null, CancellationToken.None);
            Assert.Contains(rec.Neurons, n => n.Axon.BranchPoints > 0);
            Assert.All(rec.Neurons, n => Assert.True(n.Dendrites.Count > 0));
            Assert.All(rec.Neurons, n => Assert.True(n.Dendrites.Reach <= rich.DendriteLengthUm / rich.PitchUm + 0.2));
            // Every point's path is its parent's plus the step between them.
            Assert.All(rec.Neurons, n =>
            {
                TreePoints a = n.Axon;
                for (int i = 0; i < a.Count; ++i)
                {
                    if (a.Parents[i] < 0) { continue; }
                    double step = Math.Sqrt(Math.Pow(a.Rows[i] - a.Rows[a.Parents[i]], 2) + Math.Pow(a.Cols[i] - a.Cols[a.Parents[i]], 2));
                    Assert.Equal(a.Path[a.Parents[i]] + step, a.Path[i], 6);
                }
            });
            double v0 = Morphology.VelocityMps * 1000 / Morphology.PitchUm;
            Assert.All(rec.Neurons, n => Assert.InRange(n.VelocityElectrodesPerMs, v0 * 0.7 - 1e-9, v0 * 1.3 + 1e-9));
            Assert.True(rec.Neurons.Select(n => n.VelocityElectrodesPerMs).Distinct().Count() > 1);
        }

        [Fact]
        public void Bursts_TheNetworkFiresTogether()
        {
            SimulatedRecording quiet = SpikeSimulator.Record(Morphology, null, CancellationToken.None);
            var s = Morphology with { BurstRateHz = 2, BurstMs = 50, BurstSpikes = 3 };
            SimulatedRecording rec = SpikeSimulator.Record(s, null, CancellationToken.None);
            // The neurons are where they were; their own spikes are kept, burst spikes come on top.
            Assert.Equal(quiet.Neurons.Select(n => (n.SomaRow, n.SomaCol)), rec.Neurons.Select(n => (n.SomaRow, n.SomaCol)));
            Assert.True(rec.Truth.Count > quiet.Truth.Count + s.Neurons);
            // In a burst many neurons fire within its 50 ms: the busiest 50 ms holds far more spikes than the mean.
            long window = (long)(0.05 * s.SamplingRate);
            int busiest = 0;
            for (int i = 0, j = 0; j < rec.Truth.Count; ++j)
            {
                while (rec.Truth.Peaks[j] - rec.Truth.Peaks[i] > window) { ++i; }
                busiest = Math.Max(busiest, j - i + 1);
            }
            double mean = s.Neurons * s.FiringRateHz * 0.05;
            Assert.True(busiest > 5 * mean, $"busiest 50 ms {busiest} spikes, mean {mean}");
        }

        [Fact]
        public void Morphology_SavedAndLoaded()
        {
            SimulatedRecording rec = SpikeSimulator.Record(Morphology with { BranchesPerMm = 4, Dendrites = 2 }, null, CancellationToken.None);
            MorphologyTruth truth = rec.Morphology;
            using var stream = new MemoryStream();
            truth.Save(stream);
            stream.Position = 0;
            MorphologyTruth loaded = MorphologyTruth.Load(stream);
            Assert.Equal(truth.Rows, loaded.Rows);
            Assert.Equal(truth.PitchUm, loaded.PitchUm);
            Assert.Equal(truth.Neurons.Length, loaded.Neurons.Length);
            for (int i = 0; i < truth.Neurons.Length; ++i)
            {
                Assert.Equal(truth.Neurons[i].SomaRow, loaded.Neurons[i].SomaRow);
                Assert.Equal(truth.Neurons[i].Axon.Rows, loaded.Neurons[i].Axon.Rows);
                Assert.Equal(truth.Neurons[i].Axon.Parents, loaded.Neurons[i].Axon.Parents);
                Assert.Equal(truth.Neurons[i].Dendrites.Cols, loaded.Neurons[i].Dendrites.Cols);
            }
            Assert.Throws<InvalidDataException>(() => MorphologyTruth.Load(new MemoryStream("not json"u8.ToArray())));
            Assert.Throws<InvalidDataException>(() => MorphologyTruth.Load(new MemoryStream("{}"u8.ToArray())));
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
