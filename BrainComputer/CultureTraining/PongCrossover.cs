using System.Globalization;
using DeviceSimulator;

namespace CultureTraining
{
    /// <summary>One session of a crossover: who played it and how.</summary>
    /// <param name="Index">place in the culture's sequence, from 0</param>
    /// <param name="Yoked">a replay of the closed-loop session before it, not the culture's own game</param>
    /// <param name="HitShare">hits over hits and misses; NaN without either</param>
    /// <param name="Tracking">correlation of the motor signal with the ball's height</param>
    /// <param name="Probe">the open-loop probe right after the session</param>
    public readonly record struct CrossoverSession(int Index, bool Yoked, double HitShare, double Tracking, PongProbe Probe);

    /// <summary>One culture's crossover: the probe before anything, then its sessions in order.</summary>
    public sealed record CrossoverRun(int Seed, PongProbe First, IReadOnlyList<CrossoverSession> Sessions);

    /// <summary>
    /// Closed loop against yoked on one culture, for when cultures are few (a rented one): the
    /// culture plays closed-loop sessions, each followed by a yoked session that replays that
    /// session's pulses and ball to the same culture, now unconnected to what it does, and every
    /// session by an open-loop probe. An effect of the loop alone shows at once and does not
    /// build up, so the culture can be its own control; learning would show in the probes.
    /// Pairs are taken both ways (closed loop then its replay, and a replay then the next closed
    /// loop), so a drift over the run does not favour either.
    /// </summary>
    public sealed class PongCrossover
    {
        /// <summary>Game settings; each session's game gets its own seed.</summary>
        public required PongSettings Game { get; init; }

        /// <summary>How the closed-loop sessions are played.</summary>
        public PongCondition Condition { get; init; } = PongCondition.Avoidance;

        /// <summary>The culture of a seed.</summary>
        public required Func<int, CultureSettings> Culture { get; init; }

        /// <summary>Seeds: the cultures, each run on its own.</summary>
        public required IReadOnlyList<int> Seeds { get; init; }

        /// <summary>Closed-loop sessions per culture, each followed by its replay.</summary>
        public int Pairs { get; init; } = 10;

        /// <summary>Length of a session, ms.</summary>
        public long SessionMs { get; init; } = 10 * 60000;

        /// <summary>Length of a probe, ms.</summary>
        public long ProbeMs { get; init; } = 2 * 60000;

        /// <summary>Time to settle before anything, ms.</summary>
        public long SettleMs { get; init; } = 5000;

        /// <summary>Called as each session ends, with its culture's seed.</summary>
        public Action<int, CrossoverSession>? SessionDone { get; init; }

        /// <summary>Run every culture, in parallel.</summary>
        public IReadOnlyList<CrossoverRun> Run(CancellationToken cancel = default)
        {
            if (Seeds.Count == 0 || Pairs < 1 || SessionMs <= 0 || ProbeMs <= 0) { throw new ArgumentException("Seeds, pairs, session and probe lengths are needed."); }
            if (Condition is PongCondition.Yoked or PongCondition.Silent) { throw new ArgumentException("The closed-loop sessions must give the culture something."); }
            var probeMaker = new PongExperiment { Game = Game, Arms = Array.Empty<PongArm>(), Seeds = Seeds, ProbeMs = ProbeMs };
            PongRecording probe = probeMaker.MakeProbe(Culture(Seeds[0]));
            var runs = new CrossoverRun[Seeds.Count];
            Parallel.For(0, Seeds.Count, new ParallelOptions { CancellationToken = cancel }, i => runs[i] = RunOne(Seeds[i], probe, cancel));
            return runs;
        }

        private CrossoverRun RunOne(int seed, PongRecording probe, CancellationToken cancel)
        {
            var culture = new CultureNetwork(Culture(seed));
            culture.Advance((int)SettleMs);
            PongProbe Probe()
            {
                long from = culture.TimeMs;
                var test = new PongGame(culture, Game with { Seed = seed }, probe);
                double tracking = Track(test, () => test.Play(ProbeMs, cancel));
                return new PongProbe(test.Result.HitShare(from, culture.TimeMs), tracking);
            }
            PongProbe first = Probe();
            var sessions = new List<CrossoverSession>();
            void Add(PongGame game, bool yoked, long from, double tracking)
            {
                var s = new CrossoverSession(sessions.Count, yoked, game.Result.HitShare(from, culture.TimeMs), tracking, Probe());
                SessionDone?.Invoke(seed, s);
                sessions.Add(s);
            }
            for (int k = 0; k < Pairs; ++k)
            {
                // Each session its own ball, the same for every culture.
                PongSettings game = Game with { Seed = seed * 1000 + k };
                long from = culture.TimeMs;
                var loop = new PongGame(culture, game, Condition, record: true);
                double tracking = Track(loop, () => loop.Play(SessionMs, cancel));
                Add(loop, false, from, tracking);
                from = culture.TimeMs;
                var replay = new PongGame(culture, game, loop.Recording!);
                tracking = Track(replay, () => replay.Play(SessionMs, cancel));
                Add(replay, true, from, tracking);
            }
            return new CrossoverRun(seed, first, sessions);
        }

        private static double Track(PongGame game, Action play)
        {
            double sxy = 0, sxx = 0, syy = 0;
            game.Ticked += (_, y, signal) =>
            {
                double a = 0.5 - y;
                sxy += a * signal;
                sxx += a * a;
                syy += signal * signal;
            };
            play();
            return sxx > 0 && syy > 0 ? sxy / Math.Sqrt(sxx * syy) : double.NaN;
        }

        /// <summary>
        /// Closed loop against replay within one culture, over neighbouring pairs both ways: the
        /// median difference and the signed-rank test that the closed loop is ahead.
        /// </summary>
        public static (double MedianDifference, TestResult Test, int Pairs) Compare(CrossoverRun run, Func<CrossoverSession, double> measure)
        {
            var loop = new List<double>();
            var yoked = new List<double>();
            IReadOnlyList<CrossoverSession> s = run.Sessions;
            for (int k = 0; k + 1 < s.Count; ++k)
            {
                // Neighbours of either order: (loop, its replay) and (replay, the next loop).
                CrossoverSession a = s[k], b = s[k + 1];
                if (a.Yoked == b.Yoked) { continue; }
                double x = measure(a.Yoked ? b : a), y = measure(a.Yoked ? a : b);
                if (double.IsNaN(x) || double.IsNaN(y)) { continue; }
                loop.Add(x);
                yoked.Add(y);
            }
            double[] diff = loop.Zip(yoked, (p, q) => p - q).OrderBy(d => d).ToArray();
            double median = diff.Length == 0 ? double.NaN : diff.Length % 2 == 1 ? diff[diff.Length / 2] : (diff[diff.Length / 2 - 1] + diff[diff.Length / 2]) / 2;
            return (median, RankTests.SignedRank(loop.ToArray(), yoked.ToArray()), diff.Length);
        }

        /// <summary>A line per culture: closed loop against replay, in the game and in the probes after.</summary>
        public static string Summary(CrossoverRun run)
        {
            string One(string what, Func<CrossoverSession, double> m)
            {
                var (median, test, n) = Compare(run, m);
                return string.Format(CultureInfo.InvariantCulture, "{0} {1:+0.000;-0.000} p {2:0.000}", what, median, test.Greater);
            }
            return $"seed {run.Seed}: game {One("hit", x => x.HitShare)}, {One("track", x => x.Tracking)} | probe after {One("hit", x => x.Probe.HitShare)}, {One("track", x => x.Probe.Tracking)}";
        }
    }
}
