using DeviceSimulator;
using NwbFormat;

namespace BrainComputer.Tests
{
    /// <summary>
    /// Files for checking against pynwb, outside this suite: with the environment variable
    /// BCI_NWB_OUT set to a folder, the tests write sample.nwb, minimal.nwb, morph.nwb,
    /// culture.nwb and pong.nwb there for pynwb to validate, and read foreign.nwb written by
    /// pynwb (if it is there). Without it they do nothing.
    /// </summary>
    public class NwbInteropTests
    {
        private static string? Folder => Environment.GetEnvironmentVariable("BCI_NWB_OUT");

        [Fact]
        public void Write_Samples()
        {
            if (Folder is not { } dir) { return; }
            var s = new SimulatorSettings { Rows = 3, Cols = 4, DurationS = 1, SamplingRate = 20000 };
            SimulatedRecording rec = SpikeSimulator.Record(s, null, CancellationToken.None);
            NwbExport.Export(rec, Path.Combine(dir, "sample.nwb"),
                new NwbInfo { SessionDescription = "simulated", Lab = "lab", Experimenter = "A; B", PitchMicrometers = 50,
                    DeviceDescription = "simulated array", Location = "culture" },
                null, CancellationToken.None, new[]
                {
                    new NwbDetections("RMS", "RMS: threshold 5", new[] { 0, 5, 11 }, new long[] { 10, 20, 30 }, new[] { 0, 5, 11 }),
                    new NwbDetections("FIR", "FIR", new[] { 5, 5, 7 }, new long[] { 100, 200, 300 }, new[] { 5, 7 },
                        new[] { 0, 1, 0 }, new[] { "Unit 1", "Unit 2" }),
                });
            NwbExport.Export(rec, Path.Combine(dir, "minimal.nwb"), new NwbInfo(), null, CancellationToken.None);
        }

        [Fact]
        public void Write_Morphology()
        {
            if (Folder is not { } dir) { return; }
            var (rec, result) = NwbTests.Reconstructed();
            NwbExport.Export(rec, Path.Combine(dir, "morph.nwb"), new NwbInfo(), null, CancellationToken.None, null,
                new[] { new NwbMorphology("RMS", result.AlgorithmInfo, result.Neurons) });
        }

        [Fact]
        public void Write_CultureChain()
        {
            if (Folder is not { } dir) { return; }
            var culture = new CultureNetwork(new CultureSettings { Rows = 12, Cols = 12, Neurons = 60, SynapsesPerNeuron = 20, BackgroundHz = 5, VelocityElectrodesPerMs = 10, Seed = 5 });
            SimulatedRecording rec = SpikeSimulator.Record(new SimulatorSettings { DurationS = 5, LfpAmplitudeUv = 0 }, culture, null, CancellationToken.None);
            var r = new MorphologyReconstruction.ReconstructionSettings();
            var input = MorphologyReconstruction.MorphologyReconstructor.InputOf(rec, rec.Truth.Channels, rec.Truth.Peaks, null, r);
            var result = MorphologyReconstruction.Reconstructor.Reconstruct(input, r, null, CancellationToken.None);
            NwbExport.Export(rec, Path.Combine(dir, "culture.nwb"), new NwbInfo(), null, CancellationToken.None, null,
                new[] { new NwbMorphology("truth", result.AlgorithmInfo, result.Neurons) });
        }

        [Fact]
        public void Write_Pong()
        {
            if (Folder is not { } dir) { return; }
            var (session, settings, net) = NwbTests.PlayedPong();
            NwbExport.ExportSession(session.ToNwb(settings, CultureTraining.PongCondition.Feedback, net.Settings),
                Path.Combine(dir, "pong.nwb"), new NwbInfo { SessionDescription = "pong" });
        }

        /// <summary>foreign.nwb as the pynwb script writes it: 3 × 3 electrodes, 8 recorded, a known ramp.</summary>
        [Fact]
        public void Read_Foreign()
        {
            if (Folder is not { } dir || !File.Exists(Path.Combine(dir, "foreign.nwb"))) { return; }
            using var nwb = NwbRecording.Open(Path.Combine(dir, "foreign.nwb"));
            Assert.Equal(3u, nwb.R);
            Assert.Equal(3u, nwb.C);
            Assert.Equal(8, nwb.RecordedChannels);
            Assert.Equal(3000u, nwb.SamplesCnt);
            Assert.Equal(30000, nwb.SamplingRate);
            Assert.Equal("foreign-1", nwb.Identifier);
            for (int j = 0; j < 8; ++j)
            {
                double[] v = nwb.GetValue(j, 0, 3000)!;
                for (int i = 0; i < 3000; i += 13)
                {
                    double d = (i * 7 + j * 1000) % 60000 - 30000;
                    Assert.Equal((d * 0.195e-6 - 0.001) * 1e6, v[i], 6);
                }
            }
            Assert.Null(nwb.GetRaw(8, 0, 1));
        }
    }
}
