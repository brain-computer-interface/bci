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
        public void Pong_Avoidance_JudgesEveryBallPulse_AndGivesNoFeedback()
        {
            PongSettings s = PongSettings.For(8, 8);
            var game = new PongGame(new CultureNetwork(Small), s, PongCondition.Avoidance);
            var kinds = new HashSet<string>();
            game.Pulsed += (_, _, kind) => kinds.Add(kind);

            game.Play(20000);

            PongResult r = game.Result;
            Assert.Equal(new[] { "sensory" }, kinds);
            // Each pulse is judged when its read window ends; the last one may not be yet.
            Assert.InRange(r.Judged, r.Pulses - 1, r.Pulses);
            Assert.InRange(r.Correct, 0, r.Judged);
            // At least one pulse a second (a pause after each), at most one per retry.
            Assert.InRange(r.Pulses, 15, 20000 / s.AvoidRetryMs + 1);
        }

        [Fact]
        public void Pong_Yoked_OnTheSameCulture_ReplaysTheGameExactly()
        {
            PongSettings s = PongSettings.For(8, 8) with { PaddleHeight = 0.5 };
            var original = new PongGame(new CultureNetwork(Small), s, PongCondition.Feedback, record: true);
            original.Play(30000);

            var twin = new PongGame(new CultureNetwork(Small), s, original.Recording!);
            twin.Play(30000);

            PongResult a = original.Result, b = twin.Result;
            Assert.Equal(PongCondition.Yoked, b.Condition);
            Assert.True(a.HitTimes.Count > 0 && a.Rallies.Count > 0);
            Assert.Equal(a.Pulses, b.Pulses);
            Assert.Equal(a.UpSpikes, b.UpSpikes);
            Assert.Equal(a.DownSpikes, b.DownSpikes);
            Assert.Equal(a.HitTimes, b.HitTimes);
            Assert.Equal(a.Rallies, b.Rallies);
        }

        [Fact]
        public void PathwayIndex_SeesThePlantedPathway()
        {
            PongSettings game = PongSettings.For(16, 16);
            var none = new CultureNetwork(new CultureSettings { Plasticity = PlasticityRule.None });
            var planted = new CultureNetwork(new CultureSettings { Plasticity = PlasticityRule.None });
            var scrambled = new CultureNetwork(new CultureSettings { Plasticity = PlasticityRule.None });
            PongExperiment.Plant(4)(planted, game);
            PongExperiment.Plant(4, scrambled: true)(scrambled, game);

            double i0 = PongExperiment.PathwayIndex(none, game);
            Assert.InRange(PongExperiment.PathwayIndex(planted, game) - i0, 4, 16);
            Assert.InRange(PongExperiment.PathwayIndex(scrambled, game) - i0, -16, -4);
        }

        [Fact]
        public void Experiment_YokedArm_PlaysAfterItsArm_WithAnotherCulturesGames()
        {
            Func<int, CultureSettings> culture = seed => Small with { Seed = seed };
            var blocks = new System.Collections.Concurrent.ConcurrentBag<(string, int, int)>();
            var experiment = new PongExperiment
            {
                Game = PongSettings.For(8, 8),
                Arms = new[]
                {
                    new PongArm("yoked", PongCondition.Yoked, culture, YokedTo: "avoid"),
                    new PongArm("avoid", PongCondition.Avoidance, culture),
                },
                Seeds = new[] { 1, 2 },
                PlayMs = 20000,
                BlockMs = 10000,
                // Probes between the blocks must not put a yoked game out of step with its partner's.
                ProbeMs = 5000,
                BlockDone = (arm, seed, k, _) => blocks.Add((arm, seed, k)),
            };

            IReadOnlyList<PongSession> sessions = experiment.Run();

            Assert.Equal(new[] { "yoked", "yoked", "avoid", "avoid" }, sessions.Select(x => x.Arm));
            Assert.Equal(8, blocks.Count);
            Assert.All(sessions, x => Assert.All(x.Blocks, b => Assert.False(double.IsNaN(b.Pathway))));
            Assert.All(sessions.Where(x => x.Arm == "avoid"), x => Assert.All(x.Blocks, b => Assert.InRange(b.CorrectShare, 0, 1)));
            // Each yoked culture is given the other culture's pulses.
            Assert.Equal(sessions[3].Blocks.Select(b => b.PulsesPerSecond), sessions[0].Blocks.Select(b => b.PulsesPerSecond));
            Assert.Equal(sessions[2].Blocks.Select(b => b.PulsesPerSecond), sessions[1].Blocks.Select(b => b.PulsesPerSecond));
            var unnamed = new PongExperiment { Game = experiment.Game, Seeds = experiment.Seeds, Arms = new[] { new PongArm("y", PongCondition.Yoked, culture) } };
            Assert.Throws<ArgumentException>(() => unnamed.Run());
        }

        [Fact]
        public void Pong_CentreAfterReturn_PaddleStartsEveryApproachInTheMiddle()
        {
            PongSettings s = PongSettings.For(8, 8) with { CentreAfterReturn = true, PaddleHeight = 0.2 };
            var played = new PongGame(new CultureNetwork(Small), s, PongCondition.Feedback, record: true);
            // The tick after the ball reached the edge starts with the paddle in the middle.
            var afterReach = new List<double>();
            int seen = 0;
            played.Ticked += (_, _, _) =>
            {
                if (played.Recording!.Reached.Count > seen) { afterReach.Add(played.Paddle); seen = played.Recording.Reached.Count; }
            };
            played.Play(30000);
            var yoked = new PongGame(new CultureNetwork(Small with { Seed = 2 }), s, played.Recording!);
            var reached = new HashSet<int>(played.Recording!.Reached.Select(r => r.Tick + 1));
            var yokedAfterReach = new List<double>();
            int tick = 0;
            yoked.Ticked += (_, _, _) => { if (reached.Contains(tick++)) { yokedAfterReach.Add(yoked.Paddle); } };
            yoked.Play(30000);

            Assert.True(afterReach.Count > 3);
            Assert.All(afterReach, p => Assert.Equal(0.5, p));
            Assert.True(yokedAfterReach.Count > 3);
            Assert.All(yokedAfterReach, p => Assert.Equal(0.5, p));
        }

        [Fact]
        public void Crossover_AlternatesLoopAndItsReplay_ProbesAfterEach()
        {
            var crossover = new PongCrossover
            {
                Game = PongSettings.For(8, 8),
                Culture = seed => Small with { Seed = seed },
                Seeds = new[] { 1 },
                Pairs = 3,
                SessionMs = 20000,
                ProbeMs = 10000,
            };

            CrossoverRun run = crossover.Run().Single();

            Assert.Equal(new[] { false, true, false, true, false, true }, run.Sessions.Select(s => s.Yoked));
            Assert.All(run.Sessions, s => Assert.InRange(s.Probe.HitShare, 0, 1));
            // Neighbours both ways: 5 pairs from 6 sessions.
            Assert.Equal(5, PongCrossover.Compare(run, s => s.HitShare).Pairs);
        }

        [Fact]
        public void Probe_IsTheSameWhateverCulturePlaysIt()
        {
            var experiment = new PongExperiment { Game = PongSettings.For(8, 8), Arms = Array.Empty<PongArm>(), Seeds = new[] { 1 }, ProbeMs = 30000 };

            PongRecording a = experiment.MakeProbe(Small with { Seed = 1 }), b = experiment.MakeProbe(Small with { Seed = 2 });

            Assert.True(a.Reached.Count > 5);
            Assert.Equal(a.BallY, b.BallY);
            Assert.Equal(a.Reached, b.Reached);
            Assert.Equal(a.Pulses.Select(p => (p.T, p.Channels.Single(), p.Kind)), b.Pulses.Select(p => (p.T, p.Channels.Single(), p.Kind)));
            Assert.All(a.Pulses, p => Assert.Equal("sensory", p.Kind));
        }

        /// <summary>The positive control seen in the probes: a planted pathway shows in them, culture by culture.</summary>
        [Fact]
        public void Experiment_Probes_SeeThePlantedPathway()
        {
            Func<int, CultureSettings> culture = seed => new CultureSettings { Seed = seed, Plasticity = PlasticityRule.None };
            var probes = new System.Collections.Concurrent.ConcurrentBag<(string, int, int)>();
            var experiment = new PongExperiment
            {
                Game = PongSettings.For(16, 16),
                Arms = new[]
                {
                    new PongArm("none", PongCondition.Feedback, culture),
                    new PongArm("planted", PongCondition.Feedback, culture, PongExperiment.Plant(8)),
                },
                Seeds = Enumerable.Range(1, 6).ToArray(),
                PlayMs = 60000,
                BlockMs = 30000,
                ProbeMs = 90000,
                ProbeDone = (arm, seed, k, _) => probes.Add((arm, seed, k)),
            };

            IReadOnlyList<PongSession> sessions = experiment.Run();

            Assert.All(sessions, s => Assert.Equal(3, s.Probes.Count));
            Assert.Equal(36, probes.Count);
            var planted = PongExperiment.Compare(sessions, "planted", "none", s => s.Probes.Average(p => p.Tracking));
            Assert.True(planted.Test.Greater < 0.05, $"p {planted.Test.Greater}");
        }

        [Fact]
        public void Avoidance_PausesAfterAnUpResponse_YokedGetsTheSameTimes()
        {
            AvoidanceTask task = AvoidanceTask.Standard(spot: true, pauseMs: 1000);
            CultureSettings culture = new() { StdpAmplitude = 0.03, StdpCarryOver = 0, StdpDriftPerSecond = 0, Seed = 3 };

            AvoidanceRun run = task.Run(culture, 20000, 2);
            AvoidanceRun yoked = task.Run(culture with { Seed = 4 }, 20000, 2, run.Schedule);

            Assert.Equal(run.Schedule, yoked.Schedule);
            Assert.All(run.Schedule.Zip(run.Schedule.Skip(1)), p => Assert.True(p.Second - p.First >= task.PeriodMs));
            // Pulses every 10 ms with no answer: far fewer than that means pauses were taken.
            Assert.InRange(run.Schedule.Count, 1, 40000 / task.PeriodMs - 1);
            Assert.Contains(run.Schedule.Zip(run.Schedule.Skip(1)), p => p.Second - p.First > task.PauseMs);
            Assert.All(run.Index, x => Assert.InRange(x, -1, 1));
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
