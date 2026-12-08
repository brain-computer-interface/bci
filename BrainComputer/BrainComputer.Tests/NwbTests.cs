using BrainComputer.BrainRaw;
using NwbFormat;
using DeviceSimulator;
using CultureTraining;
using MorphologyReconstruction;
using NeuroInterfaces;

namespace BrainComputer.Tests
{
    public sealed class NwbTests : IDisposable
    {
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "bci-tests-" + Guid.NewGuid().ToString("N"));

        public NwbTests()
        {
            Directory.CreateDirectory(_dir);
        }

        public void Dispose()
        {
            try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
        }

        private string NewPath(string extension = ".nwb") => Path.Combine(_dir, Guid.NewGuid().ToString("N") + extension);

        /// <summary>The file reads as the recording: grid, rate, ADC range, raw samples and values.</summary>
        private static void AssertSame(IBrainRawData expected, NwbRecording actual)
        {
            Assert.Equal(expected.R, actual.R);
            Assert.Equal(expected.C, actual.C);
            Assert.Equal(expected.SamplesCnt, actual.SamplesCnt);
            Assert.Equal(expected.SamplingRate, actual.SamplingRate);
            Assert.Equal(expected.BitsADC, actual.BitsADC);
            Assert.Equal(expected.MinDigitValue, actual.MinDigitValue);
            Assert.Equal(expected.MaxDigitValue, actual.MaxDigitValue);
            int n = (int)expected.SamplesCnt;
            for (int ch = 0; ch < expected.R * expected.C; ++ch)
            {
                Assert.Equal(expected.GetRaw(ch, 0, n), actual.GetRaw(ch, 0, n));
                double[]? e = expected.GetValue(ch, 0, n), a = actual.GetValue(ch, 0, n);
                Assert.Equal(e == null, a == null);
                for (int i = 0; e != null && i < n; i += 97)
                {
                    Assert.Equal(e[i], a![i], 6);
                }
            }
        }

        [Fact]
        public void Export_SimulatedRecording_ReadsBackTheSame()
        {
            var s = new SimulatorSettings { Rows = 3, Cols = 5, DurationS = 0.5, SamplingRate = 20000 };
            SimulatedRecording rec = SpikeSimulator.Record(s, null, CancellationToken.None);
            string path = NewPath();
            var reported = new List<int>();
            var start = new DateTimeOffset(2026, 12, 7, 10, 30, 0, TimeSpan.FromHours(2));

            NwbExport.Export(rec, path, new NwbInfo { SessionDescription = "test session", SessionStart = start, Identifier = "id-1" },
                new SyncProgress(reported.Add), CancellationToken.None);

            using var nwb = NwbRecording.Open(path);
            AssertSame(rec, nwb);
            Assert.Equal(100, reported[^1]);
            Assert.Equal("NWB " + NwbExport.NwbVersion, nwb.Format);
            Assert.Equal("id-1", nwb.Identifier);
            Assert.Equal("test session", nwb.SessionDescription);
            Assert.Equal(start, nwb.SessionStart);
            Assert.Equal(15, nwb.RecordedChannels);
            Assert.Empty(nwb.Notes);

            double[,] map = nwb.GetHeatMap(123);
            Assert.Equal(rec.GetValue(2, 4, 123, 1)![0], map[2, 4], 6);
        }

        [Fact]
        public void Export_WritesOnlyWhatIsEntered()
        {
            SimulatedRecording rec = SpikeSimulator.Record(new SimulatorSettings { Rows = 2, Cols = 2, DurationS = 0.1 }, null,
                CancellationToken.None);
            string path = NewPath();

            NwbExport.Export(rec, path, new NwbInfo { SessionDescription = "x", Lab = "lab A", Experimenter = "A; B" }, null,
                CancellationToken.None);

            lock (Hdf5.Sync)
            {
                long file = HDF.PInvoke.H5F.open(path, HDF.PInvoke.H5F.ACC_RDONLY, HDF.PInvoke.H5P.DEFAULT);
                try
                {
                    Assert.Equal(new[] { "lab A" }, H5io.TextDataset(file, "/general/lab"));
                    Assert.Equal(new[] { "A", "B" }, H5io.TextDataset(file, "/general/experimenter"));
                    Assert.Null(H5io.TextDataset(file, "/general/institution"));
                    Assert.Null(H5io.TextAttribute(file, "/general/devices/array", "description"));
                    Assert.Null(H5io.NumberDataset(file, NwbExport.ElectrodesPath + "/rel_x"));
                    Assert.Equal(new[] { "r0c0", "r0c1", "r1c0", "r1c1" }, H5io.TextDataset(file, NwbExport.ElectrodesPath + "/label"));
                }
                finally
                {
                    HDF.PInvoke.H5F.close(file);
                }
            }
        }

        [Fact]
        public void Export_WithPitch_WritesPositions()
        {
            SimulatedRecording rec = SpikeSimulator.Record(new SimulatorSettings { Rows = 2, Cols = 3, DurationS = 0.1 }, null,
                CancellationToken.None);
            string path = NewPath();

            NwbExport.Export(rec, path, new NwbInfo { PitchMicrometers = 50 }, null, CancellationToken.None);

            lock (Hdf5.Sync)
            {
                long file = HDF.PInvoke.H5F.open(path, HDF.PInvoke.H5F.ACC_RDONLY, HDF.PInvoke.H5P.DEFAULT);
                try
                {
                    Assert.Equal(new[] { 0.0, 50, 100, 0, 50, 100 }, H5io.NumberDataset(file, NwbExport.ElectrodesPath + "/rel_x"));
                    Assert.Equal(new[] { 0.0, 0, 0, 50, 50, 50 }, H5io.NumberDataset(file, NwbExport.ElectrodesPath + "/rel_y"));
                }
                finally
                {
                    HDF.PInvoke.H5F.close(file);
                }
            }
        }

        [Fact]
        public void Export_LargerThanOneBlockAndChunk_ReadsBackTheSame()
        {
            // 4 channels × 300 000 frames: more than one write of 2^20 samples, many chunks.
            var s = new SimulatorSettings { Rows = 2, Cols = 2, DurationS = 15, SamplingRate = 20000, UnitsPerChannel = 1 };
            SimulatedRecording rec = SpikeSimulator.Record(s, null, CancellationToken.None);
            string path = NewPath();

            NwbExport.Export(rec, path, new NwbInfo(), null, CancellationToken.None);

            using var nwb = NwbRecording.Open(path);
            AssertSame(rec, nwb);
        }

        [Fact]
        public void Export_BrwWithChannelSubsetAndInversion_ReadsBackTheSame()
        {
            string source = NewPath(".brw");
            SyntheticBrw.Write(source, 4, 8, 1001, bitDepth: 12, chs: new (short, short)[] { (1, 2), (3, 5), (4, 8) }, signalInversion: -1.0);
            using var original = new BrainRawImportBRW();
            original.Open(source);
            string path = NewPath();

            NwbExport.Export(original, path, new NwbInfo(), null, CancellationToken.None);

            using var copy = NwbRecording.Open(path);
            AssertSame(original, copy);
            Assert.Equal(3, copy.RecordedChannels);
            Assert.Null(copy.GetRaw(0, 0, 0, 10));
            Assert.True(double.IsNaN(copy.GetHeatMap(0)[0, 0]));
        }

        [Fact]
        public void Export_Cancelled_LeavesNoFile()
        {
            SimulatedRecording rec = SpikeSimulator.Record(new SimulatorSettings { DurationS = 1 }, null, CancellationToken.None);
            string path = NewPath();
            using var cts = new CancellationTokenSource();
            cts.Cancel();

            Assert.ThrowsAny<OperationCanceledException>(() => NwbExport.Export(rec, path, new NwbInfo(), null, cts.Token));
            Assert.False(File.Exists(path));
        }

        [Fact]
        public void Open_OtherHdf5File_Throws()
        {
            string brw = NewPath(".brw");
            SyntheticBrw.Write(brw, 2, 2, 100);

            Assert.Throws<InvalidDataException>(() => NwbRecording.Open(brw));
        }

        [Fact]
        public void Open_ClosedRecording_ReadsNothing()
        {
            SimulatedRecording rec = SpikeSimulator.Record(new SimulatorSettings { Rows = 2, Cols = 2, DurationS = 0.1 }, null,
                CancellationToken.None);
            string path = NewPath();
            NwbExport.Export(rec, path, new NwbInfo(), null, CancellationToken.None);
            var nwb = NwbRecording.Open(path);

            nwb.Dispose();

            Assert.Null(nwb.GetRaw(0, 0, 10));
        }

        [Fact]
        public void Export_DetectionsAndUnits_ReadBackTheSame()
        {
            // Channels 10, 29 and 31 of a 4×8 grid: the electrodes table has 3 rows.
            string source = NewPath(".brw");
            SyntheticBrw.Write(source, 4, 8, 1001, chs: new (short, short)[] { (2, 3), (4, 6), (4, 8) });
            using var original = new BrainRawImportBRW();
            original.Open(source);
            var plain = new NwbDetections("RMS", "RMS spike detection: threshold 5", new[] { 10, 31, 10 }, new long[] { 5, 7, 900 },
                new[] { 10, 29, 31 });
            var classified = new NwbDetections("FIR", "FIR", new[] { 29, 29, 29, 31, 29 }, new long[] { 100, 50, 300, 10, 20 },
                new[] { 29, 31 }, new[] { 1, 0, 1, 0, -1 }, new[] { "Unit 1", "Unit 2" });
            string path = NewPath();

            NwbExport.Export(original, path, new NwbInfo(), null, CancellationToken.None, new[] { plain, classified });

            using var nwb = NwbRecording.Open(path);
            Assert.Equal(2, nwb.Detections.Count);
            NwbDetections rms = nwb.Detections.Single(d => d.Method == "RMS");
            Assert.Equal(plain.Channels, rms.Channels);
            Assert.Equal(plain.Peaks, rms.Peaks);
            Assert.Equal(plain.Processed, rms.Processed);
            Assert.Equal(plain.Description, rms.Description);
            Assert.Null(rms.Clusters);
            NwbDetections fir = nwb.Detections.Single(d => d.Method == "FIR");
            Assert.Equal(classified.Channels, fir.Channels);
            Assert.Equal(classified.Peaks, fir.Peaks);
            Assert.Equal(classified.Clusters, fir.Clusters);

            // Units: cluster 0 and 1 on channel 29, cluster 0 on channel 31; the unclassified spike is left out.
            Assert.Equal(3, nwb.Units.Count);
            double rate = original.SamplingRate;
            Assert.Equal(new NwbUnit("FIR", 0, "Unit 1", 29, new[] { 50 / rate }), nwb.Units[0], UnitComparer.Instance);
            Assert.Equal(new NwbUnit("FIR", 1, "Unit 2", 29, new[] { 100 / rate, 300 / rate }), nwb.Units[1], UnitComparer.Instance);
            Assert.Equal(new NwbUnit("FIR", 0, "Unit 1", 31, new[] { 10 / rate }), nwb.Units[2], UnitComparer.Instance);
        }

        [Fact]
        public void Export_SpikeOnAChannelNotRecorded_Throws()
        {
            string source = NewPath(".brw");
            SyntheticBrw.Write(source, 2, 2, 100, chs: new (short, short)[] { (1, 1) });
            using var original = new BrainRawImportBRW();
            original.Open(source);
            string path = NewPath();

            Assert.Throws<InvalidDataException>(() => NwbExport.Export(original, path, new NwbInfo(), null, CancellationToken.None,
                new[] { new NwbDetections("RMS", "", new[] { 3 }, new long[] { 5 }, Array.Empty<int>()) }));
            Assert.False(File.Exists(path));
        }

        [Fact]
        public void Export_NoDetections_WritesNoProcessingOrUnits()
        {
            SimulatedRecording rec = SpikeSimulator.Record(new SimulatorSettings { Rows = 2, Cols = 2, DurationS = 0.1 }, null,
                CancellationToken.None);
            string path = NewPath();

            NwbExport.Export(rec, path, new NwbInfo(), null, CancellationToken.None,
                new[] { new NwbDetections("RMS", "", Array.Empty<int>(), Array.Empty<long>(), Array.Empty<int>()) });

            using var nwb = NwbRecording.Open(path);
            Assert.Empty(nwb.Detections);
            Assert.Empty(nwb.Units);
        }

        /// <summary>A simulated culture of neurons over the array, with its truth, and neurons reconstructed from it.</summary>
        internal static (SimulatedRecording Recording, ReconstructionResult Result) Reconstructed()
        {
            var s = new SimulatorSettings
            {
                Rows = 12, Cols = 12, SamplingRate = 20000, DurationS = 5, Neurons = 4, FiringRateHz = 10,
                SpikeAmplitudeUv = 150, LfpAmplitudeUv = 0, Dendrites = 2,
            };
            SimulatedRecording rec = SpikeSimulator.Record(s, null, CancellationToken.None);
            var settings = new ReconstructionSettings();
            SpikeInput input = MorphologyReconstructor.InputOf(rec, rec.Truth.Channels, rec.Truth.Peaks, null, settings);
            return (rec, Reconstructor.Reconstruct(input, settings, null, CancellationToken.None));
        }

        [Fact]
        public void Export_MorphologyAndTruth_ReadBackTheSame()
        {
            var (rec, result) = Reconstructed();
            Assert.NotEmpty(result.Neurons);
            Assert.Contains(result.Neurons, n => n.AxonChannels.Length > 0);
            string path = NewPath();

            NwbExport.Export(rec, path, new NwbInfo(), null, CancellationToken.None, null,
                new[] { new NwbMorphology("RMS", result.AlgorithmInfo, result.Neurons) });

            using var nwb = NwbRecording.Open(path);
            NwbMorphology m = Assert.Single(nwb.Morphologies);
            Assert.Equal("RMS", m.Detector);
            Assert.Equal(result.AlgorithmInfo, m.Description);
            Assert.Equal(result.Neurons.Count, m.Neurons.Count);
            for (int i = 0; i < m.Neurons.Count; ++i)
            {
                ReconstructedNeuron e = result.Neurons[i], a = m.Neurons[i];
                Assert.Equal(e with { AxonChannels = a.AxonChannels, AxonParents = a.AxonParents }, a);
                Assert.Equal(e.AxonChannels, a.AxonChannels);
                Assert.Equal(e.AxonParents, a.AxonParents);
            }

            ISimulationTruth truth = rec;
            Assert.Equal(truth.TruthDescription, nwb.TruthDescription.Substring(nwb.TruthDescription.Length - truth.TruthDescription.Length));
            Assert.Equal(truth.TrueSpikes!.Channels, nwb.TrueSpikes!.Channels);
            Assert.Equal(truth.TrueSpikes.Peaks, nwb.TrueSpikes.Peaks);
            Assert.Equal(truth.TrueSpikes.Units, nwb.TrueSpikes.Units);
            Assert.Equal(truth.TrueSpikes.Types, nwb.TrueSpikes.Types);
            MorphologyTruth e2 = truth.TrueMorphology!, a2 = nwb.TrueMorphology!;
            Assert.Equal((e2.Rows, e2.Cols, e2.PitchUm), (a2.Rows, a2.Cols, a2.PitchUm));
            Assert.Equal(e2.Neurons.Length, a2.Neurons.Length);
            for (int i = 0; i < e2.Neurons.Length; ++i)
            {
                TrueNeuron x = e2.Neurons[i], y = a2.Neurons[i];
                Assert.Equal((x.Index, x.Type, x.SomaRow, x.SomaCol, x.AmplitudeUv, x.VelocityElectrodesPerMs),
                    (y.Index, y.Type, y.SomaRow, y.SomaCol, y.AmplitudeUv, y.VelocityElectrodesPerMs));
                foreach (var (tx, ty) in new[] { (x.Axon, y.Axon), (x.Dendrites, y.Dendrites) })
                {
                    Assert.Equal(tx.Rows, ty.Rows);
                    Assert.Equal(tx.Cols, ty.Cols);
                    Assert.Equal(tx.Parents, ty.Parents);
                    Assert.Equal(tx.Path, ty.Path);
                }
            }

            // Scored against the saved truth as against the simulator's.
            Assert.Equal(MorphologyScore.Compare(e2, result.Neurons).ToString(), MorphologyScore.Compare(a2, m.Neurons).ToString());
        }

        [Fact]
        public void Export_RecordingWithoutTruth_HasNone()
        {
            string source = NewPath(".brw");
            SyntheticBrw.Write(source, 2, 2, 100);
            using var brw = new BrainRawImportBRW();
            brw.Open(source);
            string path = NewPath();

            NwbExport.Export(brw, path, new NwbInfo(), null, CancellationToken.None);

            using var nwb = NwbRecording.Open(path);
            Assert.Null(nwb.TrueSpikes);
            Assert.Null(nwb.TrueMorphology);
            Assert.Empty(nwb.Morphologies);
        }

        /// <summary>A short Pong session of a small simulated culture, kept whole.</summary>
        internal static (PongLog Session, PongSettings Settings, CultureNetwork Net) PlayedPong(int seconds = 20)
        {
            var net = new CultureNetwork(new CultureSettings { Rows = 8, Cols = 8, Neurons = 300, SynapsesPerNeuron = 40, Seed = 3 });
            net.Advance(1000);
            PongSettings settings = PongSettings.For(8, 8) with { MissMs = 500 };
            var session = new PongLog(net);
            var game = new PongGame(session, settings, PongCondition.Feedback);
            session.Attach(game);
            game.Play(seconds * 1000);
            return (session, settings, net);
        }

        [Fact]
        public void ExportSession_PongWritesSpikesPulsesGameAndEvents()
        {
            var (session, settings, net) = PlayedPong();
            NwbClosedLoopSession content = session.ToNwb(settings, PongCondition.Feedback, net.Settings);
            Assert.NotEmpty(content.SpikeTimesMs);
            Assert.Contains(content.Stimuli, p => p.Kind == "sensory");
            Assert.Contains(content.Stimuli, p => p.Kind == "miss");
            string path = NewPath();

            NwbExport.ExportSession(content, path, new NwbInfo { SessionDescription = "pong" });

            lock (Hdf5.Sync)
            {
                long file = HDF.PInvoke.H5F.open(path, HDF.PInvoke.H5F.ACC_RDONLY, HDF.PInvoke.H5P.DEFAULT);
                try
                {
                    string spikes = "/processing/ecephys/spikes_culture";
                    Assert.Equal(content.SpikeTimesMs, H5io.IntegerDataset(file, spikes + "/peak_sample"));
                    Assert.Equal(content.SpikeChannels.Select(c => (long)c), H5io.IntegerDataset(file, spikes + "/electrodes"));
                    Assert.Equal(64, H5io.IntegerDataset(file, NwbExport.ElectrodesPath + "/id")!.Length);

                    string stim = NwbExport.StimulationPath;
                    Assert.Equal(content.Stimuli.Select(p => p.TimeMs / 1000.0), H5io.NumberDataset(file, stim + "/start_time"));
                    Assert.Equal(content.Stimuli.Select(p => p.Kind), H5io.TextDataset(file, stim + "/kind"));
                    Assert.Equal(content.Stimuli.SelectMany(p => p.Channels).Select(c => (long)c), H5io.IntegerDataset(file, stim + "/electrodes"));
                    Assert.Equal((long)content.Stimuli.Sum(p => p.Channels.Length), H5io.IntegerDataset(file, stim + "/electrodes_index")![^1]);

                    double[] ballY = H5io.NumberDataset(file, NwbExport.BehaviorPath + "/ball_y/data")!;
                    Assert.Equal(20 * 1000 / settings.TickMs, ballY.Length);
                    Assert.Equal(1000.0 / settings.TickMs, H5io.NumberAttribute(file, NwbExport.BehaviorPath + "/ball_y/starting_time", "rate"));

                    NwbEvents rallies = content.Events.Single(e => e.Name == "pong_rallies");
                    Assert.Equal(rallies.StopS, H5io.NumberDataset(file, "/intervals/pong_rallies/stop_time"));
                    Assert.Equal(rallies.Columns[0].Values.Select(v => (double)v), H5io.NumberDataset(file, "/intervals/pong_rallies/hits"));
                    Assert.Contains("Pong, condition Feedback", H5io.TextDataset(file, "/general/stimulus")![0]);
                    Assert.Contains("\"Neurons\":300", H5io.TextDataset(file, "/general/notes")![0]);
                }
                finally
                {
                    HDF.PInvoke.H5F.close(file);
                }
            }
        }

        [Fact]
        public void InfoDialog_ShowsButtonsWithinTheWindow()
        {
            Exception? error = null;
            var thread = new Thread(() =>
            {
                try
                {
                    using Form form = NwbInfoDialog.Create(new NwbInfo());
                    form.StartPosition = FormStartPosition.Manual;
                    form.Show();
                    Application.DoEvents();
                    Assert.Equal(FormBorderStyle.FixedDialog, form.FormBorderStyle);
                    Assert.NotNull(form.Icon);
                    foreach (string name in new[] { "Save", "Cancel" })
                    {
                        Control button = form.Controls.Find(name, true).Single();
                        Rectangle r = form.RectangleToClient(button.RectangleToScreen(button.ClientRectangle));
                        Assert.True(form.ClientRectangle.Contains(r), $"{name} at {r} is outside {form.ClientRectangle}");
                    }
                    using var bitmap = new Bitmap(form.Width, form.Height);
                    form.DrawToBitmap(bitmap, new Rectangle(Point.Empty, form.Size));
                    bitmap.Save(Path.Combine(Path.GetTempPath(), "bci-nwb-dialog.png"));
                    form.Close();
                }
                catch (Exception ex)
                {
                    error = ex;
                }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join();
            if (error != null) { throw error; }
        }

        private sealed class UnitComparer : IEqualityComparer<NwbUnit>
        {
            public static readonly UnitComparer Instance = new();

            public bool Equals(NwbUnit? a, NwbUnit? b) => a != null && b != null && a.Detector == b.Detector && a.Cluster == b.Cluster
                && a.ClusterName == b.ClusterName && a.Channel == b.Channel && a.SpikeTimes.SequenceEqual(b.SpikeTimes);

            public int GetHashCode(NwbUnit u) => u.Channel;
        }

        private sealed class SyncProgress(Action<int> report) : IProgress<int>
        {
            public void Report(int value) => report(value);
        }
    }
}
