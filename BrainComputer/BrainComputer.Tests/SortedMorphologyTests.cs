using DeviceSimulator;
using MorphologyReconstruction;
using SpikeClustering;
using Xunit.Abstractions;

namespace BrainComputer.Tests
{
    /// <summary>Spikes of each electrode sorted into units before the morphology: neurons that share an electrode.</summary>
    public class SortedMorphologyTests(ITestOutputHelper output)
    {
        private static CultureSettings Culture(int seed) => new()
        {
            Rows = 12, Cols = 12, Neurons = 60, SynapsesPerNeuron = 20, BackgroundHz = 5, VelocityElectrodesPerMs = 10, Seed = seed,
        };

        private static readonly SimulatorSettings Signal = new() { DurationS = 20, SpikeAmplitudeUv = 150, LfpAmplitudeUv = 0 };

        private static readonly SpikeDetectorRMS.RmsSettings Rms =
            SpikeDetectorRMS.RmsSettings.FromUserUnits(5, windowMs: 3, blockWindows: 100, prePostRatio: 0.5, 20000, cutoffHz: 100);

        private (MorphologyScore Score, ReconstructionResult Result) Run(SimulatedRecording rec, int[] channels, long[] peaks, bool sort)
        {
            var r = new ReconstructionSettings();
            SpikeInput input = MorphologyReconstructor.InputOf(rec, channels, peaks, null, r);
            if (sort)
            {
                SortResult sorting = MorphologyReconstructor.Sorted(input, null, null, CancellationToken.None);
                output.WriteLine($"sorted into {sorting.Units} units on {sorting.Electrodes} electrodes");
                input = sorting.Input;
                r = r with { Sorting = sorting.Description };
            }
            ReconstructionResult result = Reconstructor.Reconstruct(input, r, null, CancellationToken.None);
            MorphologyScore score = MorphologyScore.Compare(rec.Morphology, result.Neurons);
            output.WriteLine((sort ? "sorted: " : "one unit per electrode: ") + score.Summary);
            return (score, result);
        }

        private static int Homes(SimulatedRecording rec) => rec.Neurons.Select(n => n.SomaChannel((int)rec.C)).Distinct().Count();

        [Theory]
        [InlineData(5)]
        [InlineData(11)]
        public void Culture_SortingFindsNeuronsThatShareAnElectrode(int seed)
        {
            SimulatedRecording rec = SpikeSimulator.Record(Signal, new CultureNetwork(Culture(seed)), null, CancellationToken.None);
            var found = SpikeDetectorRMS.SpikeDetectorRMS.Detect(rec, Rms, null, null, CancellationToken.None);
            var (plain, _) = Run(rec, found.ChannelIdx, found.PeakTimes, sort: false);
            var (sorted, result) = Run(rec, found.ChannelIdx, found.PeakTimes, sort: true);
            int homes = Homes(rec);
            output.WriteLine($"{homes} electrodes nearest a soma, of {rec.Neurons.Count} neurons");

            // One unit per electrode cannot find more neurons than electrodes nearest a soma; sorted, it does.
            Assert.True(plain.Matched <= homes);
            Assert.True(sorted.Matched >= homes, $"sorted found {sorted.Matched}, electrodes {homes}");
            Assert.True(sorted.Matched >= plain.Matched + 12, $"sorted {sorted.Matched}, one per electrode {plain.Matched}");
            Assert.True(sorted.Extra <= 2, $"{sorted.Extra} extra");
            Assert.True(sorted.AxonPrecision > plain.AxonPrecision, $"axon {sorted.AxonPrecision:P0} against {plain.AxonPrecision:P0}");
            Assert.True(sorted.WithVelocity >= 8 && sorted.VelocityError < 0.05, $"velocity error {sorted.VelocityError:P0} on {sorted.WithVelocity}");
            Assert.Contains("units sorted on each electrode", result.AlgorithmInfo);
        }

        [Fact]
        public void SparseNeurons_SortingDoesNoHarm()
        {
            // Ten neurons on 16×16 electrodes: each electrode sees one, at most.
            var s = new SimulatorSettings { Rows = 16, Cols = 16, DurationS = 20, Neurons = 10, FiringRateHz = 10, SpikeAmplitudeUv = 150, LfpAmplitudeUv = 0 };
            SimulatedRecording rec = SpikeSimulator.Record(s, null, CancellationToken.None);
            var found = SpikeDetectorRMS.SpikeDetectorRMS.Detect(rec, Rms, null, null, CancellationToken.None);
            var (sorted, _) = Run(rec, found.ChannelIdx, found.PeakTimes, sort: true);
            Assert.Equal(10, sorted.Matched);
            Assert.Equal(0, sorted.Extra);
        }

        [Fact]
        public void Live_SortedOnlineSpikesFindNeuronsThatShareAnElectrode()
        {
            using var stream = new CultureStream(Signal, new CultureNetwork(Culture(5)), speed: 0);
            var session = new LiveSession(stream, new SpikeDetectorRMS.OnlineRmsDetector(Rms, stream.Format));
            session.Run(CancellationToken.None);
            SimulatedRecording rec = stream.Recording();
            (int[] channels, long[] peaks) = session.Found();
            var (plain, _) = Run(rec, channels, peaks, sort: false);
            var (sorted, _) = Run(rec, channels, peaks, sort: true);
            Assert.True(sorted.Matched >= plain.Matched + 10, $"sorted {sorted.Matched}, one per electrode {plain.Matched}");
            Assert.True(sorted.Extra <= 3, $"{sorted.Extra} extra");
        }

        [Fact]
        public void Sorted_SpikesOutsideTheRecordingGetNoUnit()
        {
            var s = new SimulatorSettings { Rows = 2, Cols = 2, DurationS = 1 };
            SimulatedRecording rec = SpikeSimulator.Record(s, null, CancellationToken.None);
            var r = new ReconstructionSettings();
            SpikeInput input = MorphologyReconstructor.InputOf(rec, new[] { 0, 0, 1 }, new long[] { 2, 5000, 19_999 }, null, r);
            SortResult sorted = MorphologyReconstructor.Sorted(input, null, null, CancellationToken.None);
            Assert.Equal(new[] { -1, 0, -1 }, sorted.Input.Groups);
        }
    }
}
