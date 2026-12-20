using DeviceSimulator;
using MorphologyReconstruction;

namespace Experiments
{
    /// <summary>
    /// How well morphology is reconstructed from a simulated culture's recording, with ideal
    /// sorting (each neuron's own true spikes): the check behind the culture's axon velocity.
    /// </summary>
    public static class AxonExperiments
    {
        /// <summary>All of them, by name.</summary>
        public static IEnumerable<Experiment> All => new[]
        {
            new Experiment("culture-axons", "Morphology from a culture's recording with ideal sorting: axon velocity 1 and 10 electrodes/ms, 1000 and 500 neurons, coupled and not.", Compare),
        };

        private static void Ideal(Report r, string name, SimulatedRecording rec)
        {
            var settings = new ReconstructionSettings();
            int cols = (int)rec.C;
            int[] channels = rec.Truth.Units.Select(u => rec.Neurons[u].SomaChannel(cols)).ToArray();
            SpikeInput input = MorphologyReconstructor.InputOf(rec, channels, rec.Truth.Peaks.ToArray(), rec.Truth.Units.ToArray(), settings);
            ReconstructionResult result = Reconstructor.Reconstruct(input, settings, null, CancellationToken.None);
            MorphologyScore score = MorphologyScore.Compare(rec.Morphology, result.Neurons);
            int withAxon = result.Neurons.Count(n => n.AxonChannels.Length > 0);
            double spikes = rec.Truth.Count / (double)rec.Neurons.Count;
            r.Line($"{name}: {rec.Neurons.Count} neurons, {spikes:0} spikes each; ideal units: axon in {withAxon} of {result.Neurons.Count}");
            r.Line("   " + score.Summary);
        }

        private static void Compare(Report r)
        {
            var signal = new SimulatorSettings { DurationS = 30 };
            r.Line($"signal: {signal.SpikeAmplitudeUv} µV spikes, axon {signal.AxonAmplitudeUv} µV, noise {signal.NoiseRmsUv} µV, LFP {signal.LfpAmplitudeUv} µV, {signal.DurationS} s");
            var pong = new CultureSettings { Rows = 16, Cols = 16, Neurons = 1000, Seed = 1 };
            foreach (double v in new[] { 1.0, 10.0 })
            {
                var net = new CultureNetwork(pong with { VelocityElectrodesPerMs = v });
                net.Advance(5000);
                Ideal(r, $"culture 1000, {v} el/ms", SpikeSimulator.Record(signal, net, null, CancellationToken.None));
            }
            var half = new CultureNetwork(pong with { Neurons = 500 });
            half.Advance(5000);
            Ideal(r, "culture 500, 10 el/ms", SpikeSimulator.Record(signal, half, null, CancellationToken.None));
            var off = new CultureNetwork(pong with { Neurons = 500, InitialWeight = 0.001, InhibitoryWeight = -0.001, Plasticity = PlasticityRule.None, BackgroundHz = 1.5 });
            off.Advance(5000);
            Ideal(r, "culture 500, 10 el/ms, synapses ~0 (independent)", SpikeSimulator.Record(signal, off, null, CancellationToken.None));
            var own = signal with { Rows = 16, Cols = 16, Neurons = 500, VelocityMps = 0.42, FiringRateHz = 1.5 };
            Ideal(r, "own 500, independent, 10 el/ms", SpikeSimulator.Record(own, null, CancellationToken.None));
        }
    }
}
