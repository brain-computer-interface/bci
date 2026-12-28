using DeviceSimulator;
using MorphologyReconstruction;
using NeuroInterfaces;
using NwbFormat;
using Xunit.Abstractions;

namespace BrainComputer.Tests
{
    /// <summary>The chain culture → raw recording → detection → morphology, checked against the culture.</summary>
    public class CultureRecordingTests(ITestOutputHelper output)
    {
        private static readonly CultureSettings Culture = new() { Rows = 12, Cols = 12, Neurons = 60, SynapsesPerNeuron = 20, BackgroundHz = 5, VelocityElectrodesPerMs = 10, Seed = 5 };

        private static readonly SimulatorSettings Signal = new() { DurationS = 20, SpikeAmplitudeUv = 150, LfpAmplitudeUv = 0 };

        private static SimulatedRecording Record(CultureNetwork culture) => SpikeSimulator.Record(Signal, culture, null, CancellationToken.None);

        [Fact]
        public void Recording_HasTheCulturesNeuronsSpikesAndVelocity()
        {
            var culture = new CultureNetwork(Culture);
            var fired = new List<(int Neuron, long Ms)>();
            culture.NeuronFired = (i, t) => fired.Add((i, t));
            SimulatedRecording rec = Record(culture);

            Assert.Equal(20_000, culture.TimeMs);
            Assert.NotNull(rec.Culture);
            Assert.Equal(Culture.Neurons, rec.Neurons.Count);
            Assert.Equal(Culture.Rows, (int)rec.R);
            Assert.Equal(Culture.VelocityElectrodesPerMs * Signal.PitchUm / 1000, rec.Settings.VelocityMps, 9);
            foreach (SimulatedNeuron n in rec.Neurons)
            {
                int i = rec.Culture!.Neurons[n.Index];
                Assert.Equal(culture.Row[i], n.SomaRow, 1);
                Assert.Equal(culture.Col[i], n.SomaCol, 1);
                Assert.Equal(Culture.VelocityElectrodesPerMs, n.VelocityElectrodesPerMs, 9);
            }

            // Each spike of the culture once in the truth, within its millisecond (bar those at the very ends).
            output.WriteLine($"{fired.Count} spikes in the culture, {rec.Truth.Count} in the recording");
            Assert.InRange(rec.Truth.Count, fired.Count - 20, fired.Count);
            Assert.True(rec.Truth.Count > 100);
            double fs = rec.SamplingRate;
            var byNeuron = fired.ToLookup(f => f.Neuron, f => f.Ms);
            for (int k = 0; k < rec.Truth.Count; ++k)
            {
                int i = rec.Culture!.Neurons[rec.Truth.Units[k]];
                long ms = (long)Math.Floor(rec.Truth.Peaks[k] * 1000 / fs);
                Assert.Contains(ms, byNeuron[i]);
            }
            // The culture is the caller's again.
            Assert.NotNull(culture.NeuronFired);
            Assert.Contains("culture of 60 neurons", rec.TruthDescription);
        }

        [Fact]
        public void SameSavedCulture_SameRecording()
        {
            var culture = new CultureNetwork(Culture);
            culture.Advance(500);
            using var saved = new MemoryStream();
            culture.Save(saved);
            saved.Position = 0;
            SimulatedRecording a = Record(CultureNetwork.Load(saved));
            saved.Position = 0;
            SimulatedRecording b = Record(CultureNetwork.Load(saved));
            Assert.Equal(a.Truth.Peaks, b.Truth.Peaks);
            Assert.Equal(a.GetRaw(5, 0, 2000), b.GetRaw(5, 0, 2000));
            Assert.Contains("from 500 ms", a.TruthDescription);
        }

        [Fact]
        public void UpperLayers_AreNotOnTheArray()
        {
            var culture = new CultureNetwork(Culture with { Neurons = 120, Layers = 2 });
            SimulatedRecording rec = Record(culture);
            Assert.Equal(Enumerable.Range(0, 120).Count(i => culture.LayerOf(i) == 0), rec.Neurons.Count);
            Assert.All(rec.Culture!.Neurons, i => Assert.Equal(0, culture.LayerOf(i)));
        }

        [Fact]
        public void TooSlowForThePitch_Throws()
        {
            var culture = new CultureNetwork(Culture with { VelocityElectrodesPerMs = 0.05 });
            Assert.Throws<ArgumentException>(() => SpikeSimulator.Record(Signal with { PitchUm = 10 }, culture, null, CancellationToken.None));
        }

        [Fact]
        public void AtPitch_KeepsLengthsInMicronsAndTheDensity()
        {
            var s = new CultureSettings { Rows = 8, Cols = 8, Neurons = 250 };
            CultureSettings wide = s.AtPitch(210);
            Assert.Equal(250 * 25, wide.Neurons);
            Assert.Equal(s.SpreadElectrodes * 42, wide.SpreadElectrodes * 210, 9);
            Assert.Equal(s.InhibitorySpreadElectrodes * 42, wide.InhibitorySpreadElectrodes * 210, 9);
            Assert.Equal(s.StimulusRadiusElectrodes * 42, wide.StimulusRadiusElectrodes * 210, 9);
            Assert.Equal(s.DetectRadiusElectrodes * 42, wide.DetectRadiusElectrodes * 210, 9);
            Assert.Equal(s.VelocityElectrodesPerMs * 42, wide.VelocityElectrodesPerMs * 210, 9);
            Assert.Equal(s, s.AtPitch(CultureSettings.DefaultPitchUm));
            Assert.Throws<ArgumentException>(() => s.AtPitch(0));
        }

        [Fact]
        public void Chain_DetectedSpikesGiveTheCulturesMorphology()
        {
            SimulatedRecording rec = Record(new CultureNetwork(Culture));
            var rms = SpikeDetectorRMS.RmsSettings.FromUserUnits(5, windowMs: 3, blockWindows: 100, prePostRatio: 0.5, rec.SamplingRate, cutoffHz: 100);
            var found = SpikeDetectorRMS.SpikeDetectorRMS.Detect(rec, rms, null, null, CancellationToken.None);
            var r = new ReconstructionSettings();
            SpikeInput input = MorphologyReconstructor.InputOf(rec, found.ChannelIdx, found.PeakTimes, null, r);
            ReconstructionResult result = Reconstructor.Reconstruct(input, r, null, CancellationToken.None);
            MorphologyScore score = MorphologyScore.Compare(rec.Morphology, result.Neurons);
            output.WriteLine($"{rec.Truth.Count} true spikes, {found.PeakTimes.Length} detected; {result.Units} units");
            output.WriteLine(score.ToString());
            // Without spike sorting, neurons nearest the same electrode are one: at most one neuron per electrode.
            int homes = rec.Neurons.Select(n => n.SomaChannel(Culture.Cols)).Distinct().Count();
            output.WriteLine($"{homes} electrodes nearest a soma");

            Assert.True(score.Matched >= homes * 0.6, $"matched {score.Matched} of {homes} electrodes");
            Assert.Equal(0, score.Extra);
            Assert.True(score.SomaError < score.NearestError, $"soma error {score.SomaError:0.00}");
            // The culture's velocity, from the delays along the axons.
            Assert.True(score.WithVelocity >= 5 && score.VelocityError < 0.1, $"velocity error {score.VelocityError:P0} on {score.WithVelocity}");
        }

        [Fact]
        public void Chain_SavedAsNwbWithItsTruth()
        {
            SimulatedRecording rec = SpikeSimulator.Record(Signal with { DurationS = 1 }, new CultureNetwork(Culture), null, CancellationToken.None);
            string path = Path.Combine(Path.GetTempPath(), $"culture-{Guid.NewGuid():N}.nwb");
            try
            {
                NwbExport.Export(rec, path, new NwbInfo(), null, CancellationToken.None);
                using var nwb = NwbRecording.Open(path);
                ISimulationTruth truth = nwb;
                Assert.Equal(rec.Truth.Peaks, truth.TrueSpikes!.Peaks);
                Assert.Equal(rec.Neurons.Count, truth.TrueMorphology!.Neurons.Length);
                Assert.Contains("culture of 60 neurons", truth.TruthDescription);
            }
            finally
            {
                File.Delete(path);
            }
        }
    }
}
