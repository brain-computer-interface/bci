using System.Globalization;
using CultureTraining;
using DeviceSimulator;

namespace Experiments
{
    /// <summary>The experiments of the Pong paper: the positive control, stimulus avoidance, Kagan feedback against avoidance.</summary>
    public static class PongExperiments
    {
        /// <summary>Weak STDP: each pair of spikes counts once, no drift.</summary>
        public static CultureSettings WeakStdp(double amplitude) => new() { StdpAmplitude = amplitude, StdpCarryOver = 0, StdpDriftPerSecond = 0 };

        private static int[] Seeds(int first, int count) => Enumerable.Range(first, count).ToArray();

        /// <summary>All of them, by name.</summary>
        public static IEnumerable<Experiment> All => new[]
        {
            new Experiment("pong-control", "Positive control: a pathway planted by hand (+2), and scrambled, against none; fixed weights; 1 and 3 layers; 12 cultures × 10 min.", Control),
            new Experiment("avoidance-weak", "Stimulus avoidance against yoked, STDP 0.03 once, 2 h: spot, pause 1 s, seeds 43–54 and 55–66.",
                r => { foreach (int first in new[] { 43, 55 }) { Avoid(r, $"spot p1s s{first}", AvoidanceTask.Standard(true, 1000), WeakStdp(0.03), Seeds(first, 12), 30, 4); } }),
            new Experiment("avoidance-contrast", "Avoidance contrasts, STDP 0.03, 2 h: spot/one electrode × pause 1/4 s, seeds 91–102 and the replication 103–114.", r =>
            {
                Avoid(r, "spot p1s s91", AvoidanceTask.Standard(true, 1000), WeakStdp(0.03), Seeds(91, 12), 30, 4);
                Avoid(r, "spot p4s s91", AvoidanceTask.Standard(true, 4000), WeakStdp(0.03), Seeds(91, 12), 30, 4);
                Avoid(r, "one  p4s s91", AvoidanceTask.Standard(false, 4000), WeakStdp(0.03), Seeds(91, 12), 30, 4);
                Avoid(r, "one  p4s s103", AvoidanceTask.Standard(false, 4000), WeakStdp(0.03), Seeds(103, 12), 30, 4);
                Avoid(r, "one  p1s s103", AvoidanceTask.Standard(false, 1000), WeakStdp(0.03), Seeds(103, 12), 30, 4);
            }),
            new Experiment("avoidance-6h", "Avoidance against yoked for 6 h, spot, pause 1 s, seeds 67–82: STDP 0.01 and 0.03.", r =>
            {
                Avoid(r, "a0.01 6h", AvoidanceTask.Standard(true, 1000), WeakStdp(0.01), Seeds(67, 16), 60, 6);
                Avoid(r, "a0.03 6h", AvoidanceTask.Standard(true, 1000), WeakStdp(0.03), Seeds(67, 16), 60, 6);
            }),
            new Experiment("pong-ka-pilot", "Pong: Kagan feedback and avoidance, each against its yoked control; STDP 0.01; 8 cultures × 20 min.",
                r => KaganAvoidance(r, "pilot", Seeds(201, 8), 20, 5, 0.01)),
            new Experiment("pong-ka-6h", "Pong: Kagan feedback and avoidance, each against its yoked control; STDP 0.01; 16 cultures × 6 h.",
                r => KaganAvoidance(r, "6h", Seeds(301, 16), 360, 30, 0.01)),
            new Experiment("pong-ka-probe", "Pong: Kagan and avoidance against yoked, with a 5 min open-loop probe before the game and after every 30 min block; STDP 0.01; 16 fresh cultures × 6 h.",
                r => KaganAvoidance(r, "probe", Seeds(401, 16), 360, 30, 0.01, probeMin: 5)),
            new Experiment("crossover-8x8", "For a rented culture: closed-loop avoidance against its own replay on one culture, probes after each session; 8×8 array; 8 cultures; 10 pairs × 10 min and 20 pairs × 5 min.", r =>
            {
                Crossover(r, "x10", 10, 10, Seeds(601, 8), centre: false);
                Crossover(r, "x5", 5, 20, Seeds(601, 8), centre: false);
            }),
            new Experiment("pong-ka-centre-pilot", "As pong-ka-probe with the paddle back in the middle after every return; 8 cultures × 20 min, 2 min probes.",
                r => KaganAvoidance(r, "centre-pilot", Seeds(201, 8), 20, 5, 0.01, probeMin: 2, centre: true)),
            new Experiment("pong-ka-centre", "As pong-ka-probe with the paddle back in the middle after every return, so the right way depends on the ball alone; 16 fresh cultures × 6 h.",
                r => KaganAvoidance(r, "centre", Seeds(501, 16), 360, 30, 0.01, probeMin: 5, centre: true)),
        };

        /// <summary>A CL1-sized array: 8 × 8 electrodes.</summary>
        private static void Crossover(Report r, string name, int sessionMin, int pairs, int[] seeds, bool centre)
        {
            r.Line($"--- {name} {DateTime.Now:yyyy-MM-dd HH:mm}: 8×8 array, avoidance, {pairs} pairs × {sessionMin} min, probes 2 min, centre {centre}, seeds {seeds[0]}–{seeds[^1]}");
            var crossover = new PongCrossover
            {
                Game = PongSettings.For(8, 8) with { CentreAfterReturn = centre },
                Culture = seed => WeakStdp(0.01) with { Rows = 8, Cols = 8, Seed = seed },
                Seeds = seeds,
                Pairs = pairs,
                SessionMs = sessionMin * 60000L,
                SessionDone = (seed, s) => r.Line(string.Format(CultureInfo.InvariantCulture,
                    "session {0} seed {1} #{2} {3} hit {4:0.000} track {5:+0.0000;-0.0000} | probe hit {6:0.000} track {7:+0.0000;-0.0000}",
                    name, seed, s.Index, s.Yoked ? "yoked" : "loop ", s.HitShare, s.Tracking, s.Probe.HitShare, s.Probe.Tracking)),
            };
            IReadOnlyList<CrossoverRun> runs = crossover.Run();
            foreach (CrossoverRun run in runs) { r.Line(PongCrossover.Summary(run)); }
            // Across cultures: each culture's mean difference, closed loop − replay.
            foreach ((string what, Func<CrossoverSession, double> m) in new (string, Func<CrossoverSession, double>)[]
                { ("game hit", x => x.HitShare), ("probe hit", x => x.Probe.HitShare), ("probe track", x => x.Probe.Tracking) })
            {
                double[] loop = runs.Select(run => run.Sessions.Where(s => !s.Yoked).Select(m).Where(v => !double.IsNaN(v)).Average()).ToArray();
                double[] yoked = runs.Select(run => run.Sessions.Where(s => s.Yoked).Select(m).Where(v => !double.IsNaN(v)).Average()).ToArray();
                TestResult t = RankTests.SignedRank(loop, yoked);
                r.Line(string.Format(CultureInfo.InvariantCulture, "cultures {0}: {1}: loop {2:0.000} yoked {3:0.000}, {4}/{5} ahead, p {6:0.000}",
                    name, what, loop.Average(), yoked.Average(), loop.Zip(yoked).Count(p => p.First > p.Second), runs.Count, t.Greater));
            }
        }

        private static void Avoid(Report r, string name, AvoidanceTask task, CultureSettings culture, int[] seeds, int blockMin, int blocks)
        {
            r.Line($"--- {name} {DateTime.Now:yyyy-MM-dd HH:mm}: seeds {seeds[0]}–{seeds[^1]}, {blocks} × {blockMin} min, pause {task.PauseMs} ms, STDP {culture.StdpAmplitude}");
            task.Sweep(name, culture, seeds, blockMin * 60000L, blocks, r.Line);
        }

        private static void Control(Report r)
        {
            foreach (int layers in new[] { 1, 3 })
            {
                Func<int, CultureSettings> culture = seed => new CultureSettings { Seed = seed, Plasticity = PlasticityRule.None, Layers = layers };
                var experiment = new PongExperiment
                {
                    Game = PongSettings.For(16, 16),
                    Arms = new[]
                    {
                        new PongArm("none", PongCondition.NoFeedback, culture),
                        new PongArm("planted", PongCondition.NoFeedback, culture, PongExperiment.Plant(2)),
                        new PongArm("scrambled", PongCondition.NoFeedback, culture, PongExperiment.Plant(2, scrambled: true)),
                    },
                    Seeds = Seeds(1, 12),
                    PlayMs = 10 * 60000,
                };
                IReadOnlyList<PongSession> sessions = experiment.Run();
                r.Line($"--- control, {layers} layer(s) {DateTime.Now:yyyy-MM-dd HH:mm}");
                r.Line(PongExperiment.Summary(sessions));
                foreach (string arm in new[] { "planted", "scrambled" })
                {
                    foreach ((string what, Func<PongSession, double> m) in new (string, Func<PongSession, double>)[] { ("tracking", s => s.Tracking), ("hit share", s => s.HitShare) })
                    {
                        var (median, test) = PongExperiment.Compare(sessions, arm, "none", m);
                        r.Line(string.Format(CultureInfo.InvariantCulture, "{0} − none, {1}: median {2:+0.000;-0.000}, p {3:0.000}", arm, what, median, test.Greater));
                    }
                }
            }
        }

        /// <summary>Kagan feedback and stimulus avoidance in Pong, each against a yoked control; every block reported as it ends.</summary>
        private static void KaganAvoidance(Report r, string name, int[] seeds, int playMin, int blockMin, double amplitude, int probeMin = 0, bool centre = false)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            r.Line($"=== {name} {DateTime.Now:yyyy-MM-dd HH:mm} seeds {seeds[0]}–{seeds[^1]} play {playMin} min block {blockMin} min probe {probeMin} min amplitude {amplitude.ToString(CultureInfo.InvariantCulture)} centre {centre}");
            Func<int, CultureSettings> culture = seed => WeakStdp(amplitude) with { Seed = seed };
            var experiment = new PongExperiment
            {
                Game = PongSettings.For(16, 16) with { CentreAfterReturn = centre },
                Arms = new[]
                {
                    new PongArm("kagan", PongCondition.Feedback, culture),
                    new PongArm("avoid", PongCondition.Avoidance, culture),
                    new PongArm("kagan-yoked", PongCondition.Yoked, culture, YokedTo: "kagan"),
                    new PongArm("avoid-yoked", PongCondition.Yoked, culture, YokedTo: "avoid"),
                },
                Seeds = seeds,
                PlayMs = playMin * 60000L,
                BlockMs = blockMin * 60000L,
                BlockDone = (arm, seed, k, b) => r.Line(string.Format(CultureInfo.InvariantCulture,
                    "block {0} {1} {2} {3} hit {4:0.000} track {5:+0.0000;-0.0000} path {6:+0.000;-0.000} correct {7:0.000} pulses/s {8:0.00} rate {9:0.00} t {10:0}s",
                    name, arm, seed, (k + 1) * blockMin, b.HitShare, b.Tracking, b.Pathway, b.CorrectShare, b.PulsesPerSecond, b.RateHz, clock.Elapsed.TotalSeconds)),
                ProbeMs = probeMin * 60000L,
                ProbeDone = (arm, seed, k, p) => r.Line(string.Format(CultureInfo.InvariantCulture,
                    "probe {0} {1} {2} {3} hit {4:0.000} track {5:+0.0000;-0.0000} t {6:0}s", name, arm, seed, k * blockMin, p.HitShare, p.Tracking, clock.Elapsed.TotalSeconds)),
            };
            IReadOnlyList<PongSession> sessions = experiment.Run();
            for (int k = 0; k < sessions[0].Probes.Count; ++k)
            {
                int kk = k;
                foreach ((string a, string b) in new[] { ("kagan", "kagan-yoked"), ("avoid", "avoid-yoked"), ("avoid", "kagan") })
                {
                    string Cmp(string what, Func<PongProbe, double> m)
                    {
                        // The probe itself and its change since the probe before the game.
                        var (median, test) = PongExperiment.Compare(sessions, a, b, s => m(s.Probes[kk]));
                        var (dm, dt) = PongExperiment.Compare(sessions, a, b, s => m(s.Probes[kk]) - m(s.Probes[0]));
                        return string.Format(CultureInfo.InvariantCulture, "{0} {1:+0.000;-0.000} p {2:0.000}, change {3:+0.000;-0.000} p {4:0.000}", what, median, test.Greater, dm, dt.Greater);
                    }
                    r.Line($"probe-stats {name} {k * blockMin} min {a}−{b}: {Cmp("track", x => x.Tracking)} | {Cmp("hit", x => x.HitShare)}");
                }
            }
            for (int k = 0; k < sessions[0].Blocks.Count; ++k)
            {
                int kk = k;
                foreach ((string a, string b) in new[] { ("kagan", "kagan-yoked"), ("avoid", "avoid-yoked"), ("avoid", "kagan") })
                {
                    string Cmp(string what, Func<PongBlock, double> m)
                    {
                        var (median, test) = PongExperiment.Compare(sessions, a, b, s => m(s.Blocks[kk]));
                        int plus = seeds.Count(seed => m(sessions.Single(s => s.Arm == a && s.Seed == seed).Blocks[kk]) > m(sessions.Single(s => s.Arm == b && s.Seed == seed).Blocks[kk]));
                        return string.Format(CultureInfo.InvariantCulture, "{0} {1:+0.000;-0.000} {2}/{3} p {4:0.000}", what, median, plus, seeds.Length, test.Greater);
                    }
                    r.Line($"stats {name} {(k + 1) * blockMin} min {a}−{b}: {Cmp("track", x => x.Tracking)} | {Cmp("hit", x => x.HitShare)} | {Cmp("path", x => x.Pathway)}");
                }
            }
            r.Line($"=== {name} done in {clock.Elapsed.TotalMinutes:0} min");
        }
    }
}
