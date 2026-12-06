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
        private (ReconstructionResult Result, MorphologyScore Score) Run(SimulatorSettings s, ReconstructionSettings? r = null)
        {
            SimulatedRecording rec = SpikeSimulator.Record(s, null, CancellationToken.None);
            r ??= new ReconstructionSettings();
            SpikeInput input = MorphologyReconstructor.InputOf(rec, rec.Truth.Channels, rec.Truth.Peaks, null, r);
            ReconstructionResult result = Reconstructor.Reconstruct(input, r, null, CancellationToken.None);
            MorphologyScore score = MorphologyScore.Compare(rec.Morphology, result.Neurons);
            output.WriteLine(score.ToString());
            return (result, score);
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
        public void Search_FollowsAnAxonLargeEnoughOnEachSpike()
        {
            // An axon spike of 100 µV is 10 noise levels: seen on single spikes.
            var r = new ReconstructionSettings { Method = ReconstructionMethod.Propagation, ThresholdSigma = 3 };
            var (result, score) = Run(Spread with { AxonAmplitudeUv = 100 }, r);
            Assert.Equal(Spread.Neurons, score.Matched);
            Assert.Equal(0, score.Extra);
            Assert.True(score.SomaError < score.NearestError);
            Assert.True(score.AxonPrecision > 0.9, $"axon precision {score.AxonPrecision:P0}");
            Assert.True(score.AxonRecall > 0.5, $"axon recall {score.AxonRecall:P0}");
            Assert.All(result.Morphologies, n => Assert.Equal(1, n.Reached![n.HomeChannel]));
        }

        [Fact]
        public void Search_MissesAnAxonBelowTheNoiseOfOneSpike()
        {
            // 20 µV against 10 µV of noise: only the average brings it out.
            var search = new ReconstructionSettings { Method = ReconstructionMethod.Propagation };
            var (_, score) = Run(Spread, search);
            Assert.Equal(Spread.Neurons, score.Matched);
            Assert.True(score.AxonRecall < 0.1, $"axon recall {score.AxonRecall:P0}");
        }

        [Fact]
        public void Footprint_ReportsTheAxonThresholdItUsed()
        {
            var (result, _) = Run(Spread);
            Assert.All(result.Morphologies, n => Assert.True(n.AxonThresholdSigma >= result.Settings.ThresholdSigma));
            Assert.All(result.Morphologies, n => Assert.Null(n.Reached));
        }

        [Fact]
        public void Score_TruthAgainstItself()
        {
            SimulatedRecording rec = SpikeSimulator.Record(Spread with { DurationS = 1 }, null, CancellationToken.None);
            var truth = rec.Morphology;
            var perfect = truth.Neurons.Select(t =>
            {
                int[] axon = Enumerable.Range(0, truth.Rows * truth.Cols)
                    .Where(ch => t.Axon.DistanceTo(ch / truth.Cols, ch % truth.Cols) <= MorphologyScore.AxonOn
                        && Math.Sqrt(Math.Pow(ch / truth.Cols - t.SomaRow, 2) + Math.Pow(ch % truth.Cols - t.SomaCol, 2)) > MorphologyScore.SomaReach).ToArray();
                int soma = (int)Math.Round(t.SomaRow) * truth.Cols + (int)Math.Round(t.SomaCol);
                return new NeuroInterfaces.ReconstructedNeuron(soma, t.SomaRow, t.SomaCol, t.AmplitudeUv, 1, axon, axon.Select(_ => soma).ToArray(),
                    t.VelocityElectrodesPerMs, t.Axon.Reach);
            }).ToList();
            MorphologyScore score = MorphologyScore.Compare(truth, perfect);
            Assert.Equal(truth.Neurons.Length, score.Matched);
            Assert.Equal(0, score.Extra);
            Assert.Equal(0, score.SomaError, 9);
            Assert.Equal(1, score.AxonPrecision);
            Assert.Equal(1, score.AxonRecall);
            Assert.Equal(0, score.VelocityError, 9);
            Assert.Equal(0, MorphologyScore.Compare(truth, Array.Empty<NeuroInterfaces.ReconstructedNeuron>()).Matched);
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
            MorphologyScore score = MorphologyScore.Compare(rec.Morphology, result.Neurons);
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
