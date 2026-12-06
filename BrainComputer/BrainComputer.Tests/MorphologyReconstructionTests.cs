using DeviceSimulator;
using MorphologyReconstruction;
using Xunit.Abstractions;

namespace BrainComputer.Tests
{
    public class MorphologyReconstructionTests(ITestOutputHelper output)
    {
        private static readonly SimulatorSettings Spread = new()
        {
            Rows = 16, Cols = 16, SamplingRate = 20000, DurationS = 20, Neurons = 10, FiringRateHz = 10,
            SpikeAmplitudeUv = 150, LfpAmplitudeUv = 0,
        };

        /// <summary>Reconstruction from the true spikes, and how far it is from the truth.</summary>
        private (ReconstructionResult Result, Score Score) Run(SimulatorSettings s, ReconstructionSettings? r = null)
        {
            SimulatedRecording rec = SpikeSimulator.Record(s, null, CancellationToken.None);
            r ??= new ReconstructionSettings();
            SpikeInput input = MorphologyReconstructor.InputOf(rec, rec.Truth.Channels, rec.Truth.Peaks, null, r);
            ReconstructionResult result = Reconstructor.Reconstruct(input, r, null, CancellationToken.None);
            Score score = Compare(rec, result);
            output.WriteLine(score.ToString());
            return (result, score);
        }

        private sealed record Score(int True, int Found, int Matched, double SomaError, double NearestError,
            double VelocityError, int WithVelocity, double AxonPrecision, double AxonRecall, string Detail)
        {
            public override string ToString() =>
                $"{Matched}/{True} matched, {Found} found; soma error {SomaError:0.00} el (nearest electrode {NearestError:0.00}); " +
                $"velocity error {VelocityError:P0} on {WithVelocity}; axon electrodes precision {AxonPrecision:P0} recall {AxonRecall:P0}\n{Detail}";
        }

        /// <summary>
        /// Pairs each true neuron with the reconstruction whose soma is nearest (within 1.5
        /// electrodes). Axon electrodes: found ones within 0.75 electrodes of the true axon are
        /// right; true ones are electrodes within 0.3 electrodes of it (beyond the soma's reach).
        /// </summary>
        private static Score Compare(SimulatedRecording rec, ReconstructionResult result)
        {
            int cols = (int)rec.C, rows = (int)rec.R;
            var used = new HashSet<NeuronMorphology>();
            var somaErr = new List<double>();
            var nearErr = new List<double>();
            var velErr = new List<double>();
            int right = 0, foundAxon = 0, hit = 0, trueAxon = 0;
            var detail = new System.Text.StringBuilder();
            foreach (SimulatedNeuron t in rec.Neurons)
            {
                double Dist(double r, double c) => Math.Sqrt((r - t.SomaRow) * (r - t.SomaRow) + (c - t.SomaCol) * (c - t.SomaCol));
                NeuronMorphology? n = result.Morphologies.Where(m => !used.Contains(m)).MinBy(m => Dist(m.SomaRow, m.SomaCol));
                if (n == null || Dist(n.SomaRow, n.SomaCol) > 1.5)
                {
                    detail.AppendLine($"  true {t.Index} at ({t.SomaRow:0.0},{t.SomaCol:0.0}) amp {t.AmplitudeUv:0} not found");
                    continue;
                }
                used.Add(n);
                somaErr.Add(Dist(n.SomaRow, n.SomaCol));
                nearErr.Add(Dist(n.SomaChannel / cols, n.SomaChannel % cols));
                if (double.IsFinite(n.VelocityElectrodesPerMs))
                {
                    velErr.Add(Math.Abs(n.VelocityElectrodesPerMs / t.VelocityElectrodesPerMs - 1));
                }
                double ToAxon(int ch)
                {
                    double r = ch / cols, c = ch % cols, best = double.MaxValue;
                    for (int j = 0; j < t.AxonRows.Length; ++j) { best = Math.Min(best, Math.Pow(t.AxonRows[j] - r, 2) + Math.Pow(t.AxonCols[j] - c, 2)); }
                    return Math.Sqrt(best);
                }
                int ok = n.AxonChannels.Count(ch => ToAxon(ch) <= 0.75);
                right += ok;
                foundAxon += n.AxonChannels.Length;
                var trueSet = Enumerable.Range(0, rows * cols).Where(ch => ToAxon(ch) <= 0.3
                    && Math.Sqrt(Math.Pow(ch / cols - t.SomaRow, 2) + Math.Pow(ch % cols - t.SomaCol, 2)) > 1.5).ToArray();
                trueAxon += trueSet.Length;
                hit += trueSet.Count(ch => n.AxonChannels.Contains(ch));
                detail.AppendLine($"  true {t.Index} at ({t.SomaRow:0.0},{t.SomaCol:0.0}) amp {t.AmplitudeUv:0} axon {t.AxonLength:0.0} el -> " +
                    $"({n.SomaRow:0.0},{n.SomaCol:0.0}) amp {n.AmplitudeUv:0} snr {n.Snr:0} axon {n.AxonChannels.Length} el ({ok} right, " +
                    $"{trueSet.Count(ch => n.AxonChannels.Contains(ch))}/{trueSet.Length} found) length {n.AxonLength:0.0} " +
                    $"v {n.VelocityElectrodesPerMs:0.0} (true {t.VelocityElectrodesPerMs:0.0}) merged {n.MergedHomes.Length}");
                foreach (int ch in n.AxonChannels.Where(ch => ToAxon(ch) > 0.75))
                {
                    detail.AppendLine($"     wrong axon el ({ch / cols},{ch % cols}) dist {ToAxon(ch):0.0} lat {n.Footprint.LatencyMs[ch]:0.00} amp {n.Footprint.Amplitude[ch]:0.0} se {n.Footprint.Noise[ch]:0.00}");
                }
            }
            return new Score(rec.Neurons.Count, result.Morphologies.Count, somaErr.Count,
                somaErr.DefaultIfEmpty(double.NaN).Average(), nearErr.DefaultIfEmpty(double.NaN).Average(),
                velErr.DefaultIfEmpty(double.NaN).Average(), velErr.Count,
                foundAxon == 0 ? double.NaN : (double)right / foundAxon, trueAxon == 0 ? double.NaN : (double)hit / trueAxon,
                detail.ToString());
        }

        [Fact]
        public void TrueSpikes_SomaAxonAndVelocity()
        {
            var (result, score) = Run(Spread);
            Assert.Equal(Spread.Neurons, score.Matched);
        }

        [Fact]
        public void TrueSpikes_AccurateSomaAxonAndVelocity()
        {
            var (_, score) = Run(Spread);
            // The nearest electrode alone is about half an electrode off.
            Assert.True(score.SomaError < 0.3, $"soma error {score.SomaError:0.00}");
            Assert.True(score.SomaError < score.NearestError);
            Assert.True(score.AxonPrecision > 0.9, $"axon precision {score.AxonPrecision:P0}");
            Assert.True(score.AxonRecall > 0.9, $"axon recall {score.AxonRecall:P0}");
            Assert.True(score.WithVelocity >= 5 && score.VelocityError < 0.1, $"velocity error {score.VelocityError:P0} on {score.WithVelocity}");
        }

        [Fact]
        public void Blocks_NeuronsAreNotFollowedIntoAnotherCulture()
        {
            // Two blocks of 8 columns: a footprint stops at their border.
            var r = new ReconstructionSettings { BlockRows = 16, BlockCols = 8 };
            var (result, score) = Run(Spread, r);
            Assert.Equal(Spread.Neurons, score.Matched);
            foreach (NeuronMorphology n in result.Morphologies)
            {
                int side = n.SomaChannel % 16 / 8;
                Assert.All(n.AxonChannels.Concat(n.SomaChannels), ch => Assert.Equal(side, ch % 16 / 8));
                Assert.All(Enumerable.Range(0, 256).Where(ch => ch % 16 / 8 != side), ch => Assert.True(double.IsNaN(n.Footprint.Amplitude[ch])));
            }
        }

        [Fact]
        public void Velocity_RobustToAStrayElectrode()
        {
            // 2 electrodes per ms, and one electrode far off the line.
            double[] path = { 1, 2, 3, 4, 5, 6 };
            double[] delay = { 0.5, 1, 1.5, 2, 2.5, 0.2 };
            Assert.Equal(2, Reconstructor.Velocity(path, delay), 6);
            // Too short a span, or too few electrodes.
            Assert.True(double.IsNaN(Reconstructor.Velocity(new double[] { 1, 2, 3 }, new double[] { 0.5, 1, 1.5 })));
            Assert.True(double.IsNaN(Reconstructor.Velocity(new double[] { 1, 5 }, new double[] { 0.5, 2.5 })));
        }

        [Fact]
        public void Quantiles_MatchTheTables()
        {
            Assert.Equal(1.959964, Reconstructor.NormalQuantile(0.975), 5);
            Assert.Equal(-2.326348, Reconstructor.NormalQuantile(0.01), 5);
            Assert.Equal(5.199338, Reconstructor.NormalQuantile(1 - 1e-7), 4);
            Assert.Equal(2.228139, Reconstructor.StudentQuantile(0.975, 10), 2);
            Assert.Equal(2.749996, Reconstructor.StudentQuantile(0.995, 30), 3);
            Assert.Equal(3.850, Reconstructor.StudentQuantile(0.9995, 20), 2);
        }

        [Fact]
        public void AxonThreshold_RisesWithTheElectrodesSearched()
        {
            var s = new ReconstructionSettings();
            double small = Reconstructor.AxonThreshold(s, 4 * 50, 100);
            double large = Reconstructor.AxonThreshold(s, 4096 * 50, 60);
            Assert.Equal(s.ThresholdSigma, small);
            Assert.InRange(large, 5.5, 7);
            Assert.Equal(s.ThresholdSigma, Reconstructor.AxonThreshold(s with { FalseAxonElectrodes = 0 }, 4096 * 50, 60));
        }

        [Fact]
        public void Coincident_CountsSpikesAtTheCommonDelay()
        {
            long[] a = { 100, 1000, 2000, 3000, 4000 };
            long[] b = { 130, 1031, 2029, 3500, 4030 };
            Assert.Equal(4, Reconstructor.Coincident(a, b, maxLag: 100, tolerance: 1));
            Assert.Equal(0, Reconstructor.Coincident(a, b, maxLag: 20, tolerance: 1));
        }

        [Fact]
        public void Window_OpensWithTheDetectors()
        {
            Exception? error = null;
            var thread = new Thread(() => { try { RunWindow(); } catch (Exception ex) { error = ex; } });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join();
            Assert.Null(error);

            static void RunWindow()
            {
                var plugin = new MorphologyReconstructor { Detectors = new[] { new SpikeDetectorRMS.SpikeDetectorRMS() } };
                using var form = new Form();
                form.Controls.Add(plugin.Control);
                form.Show();
                Application.DoEvents();
                Assert.True(plugin.Control.IsHandleCreated);
                form.Close();
            }
        }

        [Fact]
        public void PluginLoader_FindsTheReconstructor()
        {
            var plugins = BrainComputer.Collections.PluginLoader.Load<NeuroInterfaces.IMorphologyReconstructor>(AppContext.BaseDirectory);
            Assert.Contains(plugins, p => p.Name == "Spike-triggered footprints");
        }

        [Fact]
        public void DetectedSpikes_EachNeuronOnce()
        {
            SimulatedRecording rec = SpikeSimulator.Record(Spread, null, CancellationToken.None);
            var rms = SpikeDetectorRMS.RmsSettings.FromUserUnits(5, windowMs: 3, blockWindows: 100, prePostRatio: 0.5, rec.SamplingRate, cutoffHz: 100);
            var found = SpikeDetectorRMS.SpikeDetectorRMS.Detect(rec, rms, null, null, CancellationToken.None);
            var r = new ReconstructionSettings();
            SpikeInput input = MorphologyReconstructor.InputOf(rec, found.ChannelIdx, found.PeakTimes, null, r);
            ReconstructionResult result = Reconstructor.Reconstruct(input, r, null, CancellationToken.None);
            Score score = Compare(rec, result);
            output.WriteLine($"{found.PeakTimes.Length} spikes detected on {found.ChannelIdx.Distinct().Count()} electrodes; {result.Units} units, {result.Silent} silent");
            output.WriteLine(score.ToString());
            foreach (NeuronMorphology n in result.Morphologies)
            {
                output.WriteLine($"  found ({n.SomaRow:0.0},{n.SomaCol:0.0}) home {n.HomeChannel / 16},{n.HomeChannel % 16} spikes {n.Spikes} amp {n.AmplitudeUv:0} merged {n.MergedHomes.Length}");
            }
            Assert.Equal(Spread.Neurons, score.Matched);
        }
    }
}
