using CultureTraining;
using DeviceSimulator;
using NeuroInterfaces;

namespace BrainComputer.Tests
{
    public class CultureTrainingTests
    {
        private static readonly CultureSettings Small = new() { Rows = 8, Cols = 8, Neurons = 300, SynapsesPerNeuron = 40 };

        [Fact]
        public void SignedRank_AllPairsOneWay_IsTheSmallestExactP()
        {
            double[] a = { 2, 3, 4, 5, 6, 7 }, b = { 1, 1, 1, 1, 1, 1 };

            TestResult r = RankTests.SignedRank(a, b);

            Assert.True(r.Exact);
            Assert.Equal(1 / 64.0, r.Greater, 12);
            Assert.Equal(2 / 64.0, r.TwoSided, 12);
            Assert.Equal(1.0, RankTests.SignedRank(b, a).Greater, 12);
        }

        [Fact]
        public void SignedRank_LeavesOutEqualPairs()
        {
            TestResult r = RankTests.SignedRank(new double[] { 1, 5, 6, 7 }, new double[] { 1, 1, 1, 1 });

            Assert.Equal(1 / 8.0, r.Greater, 12);
        }

        [Fact]
        public void SignedRank_ManyPairs_UsesTheNormalApproximation()
        {
            double[] a = Enumerable.Range(1, 30).Select(i => (double)i).ToArray(), b = new double[30];

            TestResult r = RankTests.SignedRank(a, b);

            Assert.False(r.Exact);
            Assert.True(r.Greater < 1e-5);
        }

        [Fact]
        public void RankSum_SeparatedSamples_IsOneOfTheArrangements()
        {
            TestResult r = RankTests.RankSum(new double[] { 4, 5, 6 }, new double[] { 1, 2, 3 });

            Assert.True(r.Exact);
            Assert.Equal(1 / 20.0, r.Greater, 12);
            Assert.Equal(2 / 20.0, r.TwoSided, 12);
        }

        [Fact]
        public void Ranks_TiesShareTheirMeanRank()
        {
            Assert.Equal(new[] { 1, 2.5, 2.5, 4 }, RankTests.Ranks(new double[] { 1, 2, 2, 3 }));
        }

        [Fact]
        public void Culture_SameSeed_SameSpikes()
        {
            var a = new CultureNetwork(Small);
            var b = new CultureNetwork(Small);
            var c = new CultureNetwork(Small with { Seed = 2 });

            IReadOnlyList<ElectrodeSpike> sa = a.Advance(2000), sb = b.Advance(2000), sc = c.Advance(2000);

            Assert.NotEmpty(sa);
            Assert.Equal(sa, sb);
            Assert.NotEqual(sa, sc);
        }

        [Fact]
        public void Culture_Defaults_FireAtAFewHertz()
        {
            var culture = new CultureNetwork(new CultureSettings());

            culture.Advance(10000);

            double rate = culture.TotalSpikes / 10.0 / culture.NeuronCount;
            Assert.InRange(rate, 0.5, 5);
        }

        [Fact]
        public void Culture_Pulse_IsFollowedByNothingSeenWhileBlanked_ThenByMoreSpikes()
        {
            var culture = new CultureNetwork(Small with { Plasticity = PlasticityRule.None });
            culture.Advance(2000);
            int quiet = 0, evoked = 0;
            for (int k = 0; k < 50; ++k)
            {
                quiet += culture.Advance(30).Count;
                culture.Advance(70);
                culture.Stimulate(new[] { 3 * 8 + 3, 4 * 8 + 4 });
                Assert.Empty(culture.Advance(Small.BlankMs));
                evoked += culture.Advance(30 - Small.BlankMs).Count;
                culture.Advance(70);
            }

            Assert.True(evoked > 2 * quiet, $"evoked {evoked}, quiet {quiet}");
        }

        [Fact]
        public void Culture_Strengthen_RaisesThePathwayUpToTheCap()
        {
            var culture = new CultureNetwork(Small with { Plasticity = PlasticityRule.None });
            int[] from = { 0, 1, 8, 9 }, to = { 2, 3, 10, 11 };
            double before = culture.MeanWeight(new HashSet<int>(from), new HashSet<int>(to));

            int changed = culture.Strengthen(from, to, 100, 12);

            Assert.True(changed > 0);
            Assert.True(culture.MeanWeight(new HashSet<int>(from), new HashSet<int>(to)) > before);
            Assert.True(culture.MeanExcitatoryWeight <= Small.MaxWeight);
            Assert.Equal(0, culture.Strengthen(from, Array.Empty<int>(), 1, 12));
        }

        [Fact]
        public void Culture_Reward_ChangesWeightsOnlyWithRewardedStdp()
        {
            var plain = new CultureNetwork(Small with { Plasticity = PlasticityRule.None });
            var rewarded = new CultureNetwork(Small with { Plasticity = PlasticityRule.RewardedStdp });
            plain.Advance(2000);
            rewarded.Advance(2000);
            double p = plain.MeanExcitatoryWeight, r = rewarded.MeanExcitatoryWeight;

            plain.Reward(1);
            rewarded.Reward(1);

            Assert.Equal(p, plain.MeanExcitatoryWeight);
            Assert.Equal(Small.InitialWeight, r, 9);
            Assert.NotEqual(r, rewarded.MeanExcitatoryWeight);
        }

        [Fact]
        public void Culture_Layers_OnlyTheLowestIsSeen()
        {
            var culture = new CultureNetwork(Small with { Neurons = 900, Layers = 3 });

            int[] perLayer = Enumerable.Range(0, 3).Select(l => Enumerable.Range(0, culture.NeuronCount).Count(i => culture.LayerOf(i) == l)).ToArray();
            int[] seen = Enumerable.Range(0, culture.NeuronCount).Where(i => culture.ChannelOf(i) >= 0).ToArray();

            Assert.All(perLayer, n => Assert.InRange(n, 240, 360));
            Assert.NotEmpty(seen);
            Assert.All(seen, i => Assert.Equal(0, culture.LayerOf(i)));
            Assert.Equal(2 * Small.LayerSpacingElectrodes, culture.Height.Max());
            culture.Advance(3000);
            Assert.True(culture.TotalSpikes > 0);
        }

        [Fact]
        public void Culture_SavedAndLoaded_KeepsItsState()
        {
            var culture = new CultureNetwork(Small with { Plasticity = PlasticityRule.Stdp, Layers = 2, Neurons = 400 });
            culture.Strengthen(new[] { 0, 1 }, new[] { 2, 3 }, 3, 12);
            culture.Advance(3000);
            using var stream = new MemoryStream();

            culture.Save(stream);
            stream.Position = 0;
            CultureNetwork loaded = CultureNetwork.Load(stream);

            Assert.Equal(culture.Settings, loaded.Settings);
            Assert.Equal(culture.TimeMs, loaded.TimeMs);
            Assert.Equal(culture.TotalSpikes, loaded.TotalSpikes);
            Assert.Equal(culture.MeanExcitatoryWeight, loaded.MeanExcitatoryWeight);
            Assert.Equal(culture.MeanWeight(i => true, j => j % 7 == 0), loaded.MeanWeight(i => true, j => j % 7 == 0));
            // It goes on living, at about the same rate.
            long a0 = culture.TotalSpikes, b0 = loaded.TotalSpikes;
            culture.Advance(5000);
            loaded.Advance(5000);
            double ra = culture.TotalSpikes - a0, rb = loaded.TotalSpikes - b0;
            Assert.True(rb > 0.5 * ra && rb < 2 * ra, $"{ra} against {rb}");
        }

        [Fact]
        public void Culture_Load_RefusesOtherFiles()
        {
            using var stream = new MemoryStream(new byte[] { 3, 65, 66, 67, 0, 0, 0, 0 });

            Assert.Throws<InvalidDataException>(() => CultureNetwork.Load(stream));
        }

        [Fact]
        public void CultureSettings_OutOfRange_Throws()
        {
            Assert.Throws<ArgumentException>(() => new CultureNetwork(Small with { DepressionUse = 1 }));
            Assert.Throws<ArgumentException>(() => new CultureNetwork(Small with { SynapsesPerNeuron = 300 }));
            Assert.Throws<ArgumentException>(() => new CultureNetwork(Small with { InhibitoryWeight = 1 }));
            Assert.Throws<ArgumentException>(() => new CultureNetwork(Small with { Layers = 0 }));
            Assert.Throws<ArgumentException>(() => new CultureNetwork(Small with { StdpCarryOver = 1 }));
        }

        [Fact]
        public void PongSettings_For_PutsTheSensoryRowBetweenTheMotorRegions()
        {
            PongSettings s = PongSettings.For(16, 16);

            Assert.Equal(8, s.SensoryChannels.Length);
            Assert.All(s.SensoryChannels, ch => Assert.Equal(8, ch / 16));
            Assert.All(s.UpChannels, ch => Assert.True(ch / 16 <= 6));
            Assert.All(s.DownChannels, ch => Assert.True(ch / 16 >= 10));
            Assert.Equal(s.UpChannels.Length, s.DownChannels.Length);
            Assert.Throws<ArgumentException>(() => (s with { DownChannels = s.UpChannels }).Validate(256));
            Assert.Throws<ArgumentException>(() => PongSettings.For(6, 16));
        }

        [Fact]
        public void Pong_Silent_GivesNoPulses_NoFeedback_OnlyTheBall()
        {
            PongSettings s = PongSettings.For(8, 8);
            var silent = new PongGame(new CultureNetwork(Small), s, PongCondition.Silent);
            var told = new PongGame(new CultureNetwork(Small), s, PongCondition.NoFeedback);

            silent.Play(20000);
            told.Play(20000);

            Assert.Equal(0, silent.Result.Pulses);
            // The ball's electrode at 1..4 Hz, nothing else.
            Assert.InRange(told.Result.Pulses, 15, 85);
            Assert.True(silent.Result.HitTimes.Count + silent.Result.Rallies.Count > 0);
        }

        [Fact]
        public void Pong_Feedback_PulsesAfterAMiss_AndWaits()
        {
            PongSettings s = PongSettings.For(8, 8) with { PaddleHeight = 0.05, MissMs = 3000 };
            var game = new PongGame(new CultureNetwork(Small), s, PongCondition.Feedback);
            bool waited = false;
            game.Ticked += (_, _, _) => waited |= game.Waiting;

            game.Play(20000);

            Assert.True(game.Result.Rallies.Count > 0);
            Assert.True(waited);
        }

        [Fact]
        public void PluginLoader_FindsThePongProgram()
        {
            var plugins = BrainComputer.Collections.PluginLoader.Load<IBrainProgram>(AppContext.BaseDirectory);
            Assert.Contains(plugins, p => p.Name == "Pong (simulated culture)");
        }

        [Fact]
        public void Window_PlaysAndDraws()
        {
            Exception? error = null;
            var thread = new Thread(() => { try { RunWindow(); } catch (Exception ex) { error = ex; } });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join();
            Assert.Null(error);

            static void RunWindow()
            {
                var program = new PongProgram();
                using var form = new Form { Size = new Size(1200, 800) };
                form.Controls.Add(program.Control);
                form.Show();
                Application.DoEvents();
                IEnumerable<Control> All(Control c) => c.Controls.Cast<Control>().SelectMany(x => All(x).Prepend(x));
                Control[] controls = All(form).ToArray();
                controls.OfType<ComboBox>().Single(c => c.Items.Contains("Max")).SelectedItem = "Max";
                controls.OfType<Button>().Single(b => b.Text == "Start").PerformClick();
                Label stats = controls.OfType<Label>().Single(l => l.Font.FontFamily.Name == FontFamily.GenericMonospace.Name);
                var clock = System.Diagnostics.Stopwatch.StartNew();
                while (clock.ElapsedMilliseconds < 30000 && !(stats.Text.StartsWith("played") && stats.Text.Contains("hits") && !stats.Text.StartsWith("played 0.0")))
                {
                    Application.DoEvents();
                    Thread.Sleep(20);
                }
                Assert.StartsWith("played", stats.Text);
                using var bitmap = new Bitmap(form.Width, form.Height);
                form.DrawToBitmap(bitmap, new Rectangle(Point.Empty, form.Size));
                bitmap.Save(Path.Combine(Path.GetTempPath(), "bci-pong-window.png"));
                form.Close();
            }
        }

        [Fact]
        public void Window_ThroughTheSignal_StaysResponsive()
        {
            // Through the signal the culture plays slower than asked: the simulation must still let the window in.
            Exception? error = null;
            var thread = new Thread(() => { try { RunWindow(); } catch (Exception ex) { error = ex; } });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join();
            Assert.Null(error);

            static void RunWindow()
            {
                var program = new PongProgram();
                using var form = new Form { Size = new Size(1200, 800) };
                form.Controls.Add(program.Control);
                form.Show();
                Application.DoEvents();
                IEnumerable<Control> All(Control c) => c.Controls.Cast<Control>().SelectMany(x => All(x).Prepend(x));
                Control[] controls = All(form).ToArray();
                controls.OfType<ComboBox>().Single(c => c.Items.Contains("Max")).SelectedItem = "Max";
                // Every choice fits its box.
                foreach (ComboBox box in controls.OfType<ComboBox>())
                {
                    foreach (object item in box.Items) { Assert.True(TextRenderer.MeasureText(item.ToString(), box.Font).Width < box.Width, $"{item} does not fit"); }
                }
                controls.OfType<CheckBox>().Single(c => c.Text == "through the signal").Checked = true;
                controls.OfType<Button>().Single(b => b.Text == "Start").PerformClick();
                Label stats = controls.OfType<Label>().Single(l => l.Font.FontFamily.Name == FontFamily.GenericMonospace.Name);

                var clock = System.Diagnostics.Stopwatch.StartNew();
                while (clock.ElapsedMilliseconds < 60000 && !stats.Text.Contains("through the signal"))
                {
                    Application.DoEvents();
                    Thread.Sleep(20);
                }
                Assert.Contains("through the signal", stats.Text);

                // Playing now: the window's frames keep coming, each refresh quick.
                // The stats span the window and keep their size as the text changes.
                string first = stats.Text;
                long slowest = 0;
                var widths = new HashSet<int>();
                var playing = System.Diagnostics.Stopwatch.StartNew();
                while (playing.ElapsedMilliseconds < 3000)
                {
                    var step = System.Diagnostics.Stopwatch.StartNew();
                    Application.DoEvents();
                    slowest = Math.Max(slowest, step.ElapsedMilliseconds);
                    widths.Add(stats.Width);
                    Thread.Sleep(10);
                }
                Assert.NotEqual(first, stats.Text);
                Assert.InRange(slowest, 0, 500);
                Assert.Single(widths);
                Assert.InRange(stats.Width, form.ClientSize.Width - 30, form.ClientSize.Width);

                var closing = System.Diagnostics.Stopwatch.StartNew();
                form.Close();
                Assert.InRange(closing.ElapsedMilliseconds, 0, 3000);
            }
        }

        [Fact]
        public void PongResult_SharesAndRallies()
        {
            var r = new PongResult
            {
                Condition = PongCondition.NoFeedback, DurationMs = 1000, HitTimes = new long[] { 100, 200, 700 },
                Rallies = new[] { new Rally(300, 2), new Rally(500, 0), new Rally(900, 1) },
                UpSpikes = 0, DownSpikes = 0, Pulses = 0,
            };

            Assert.Equal(0.5, r.HitShare(0, 1000));
            Assert.Equal(1.0, r.MeanRally(0, 1000));
            Assert.Equal(1 / 3.0, r.AceShare(0, 1000), 12);
            Assert.True(double.IsNaN(r.HitShare(950, 1000)));
        }

        /// <summary>
        /// The positive control: a pathway planted from the ball's sensory electrodes to the
        /// region that moves the paddle towards it is seen, culture by culture, in how the
        /// paddle tracks the ball; the same change the wrong way round is not.
        /// </summary>
        [Fact]
        public void Experiment_PlantedPathway_IsDetected_ScrambledIsNot()
        {
            Func<int, CultureSettings> culture = seed => new CultureSettings { Seed = seed, Plasticity = PlasticityRule.None };
            var experiment = new PongExperiment
            {
                Game = PongSettings.For(16, 16),
                Arms = new[]
                {
                    new PongArm("none", PongCondition.NoFeedback, culture),
                    new PongArm("planted", PongCondition.NoFeedback, culture, PongExperiment.Plant(8)),
                    new PongArm("scrambled", PongCondition.NoFeedback, culture, PongExperiment.Plant(8, scrambled: true)),
                },
                Seeds = Enumerable.Range(1, 6).ToArray(),
                PlayMs = 3 * 60000,
            };

            IReadOnlyList<PongSession> sessions = experiment.Run();

            var planted = PongExperiment.Compare(sessions, "planted", "none", s => s.Tracking);
            var scrambled = PongExperiment.Compare(sessions, "scrambled", "none", s => s.Tracking);
            string summary = PongExperiment.Summary(sessions);
            Assert.True(planted.Test.Greater < 0.05, summary);
            Assert.True(planted.MedianDifference > 0, summary);
            Assert.True(scrambled.Test.Greater > 0.5, summary);
            Assert.All(sessions, s => Assert.Equal(3, s.Blocks.Count));
        }
    }
}
