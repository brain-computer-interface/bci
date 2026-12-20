using System.Globalization;
using DeviceSimulator;

namespace CultureTraining
{
    /// <summary>
    /// One arm of an experiment: what each culture is, what is done to it before it plays,
    /// and how it plays.
    /// </summary>
    /// <param name="Name">name in the results</param>
    /// <param name="Condition">how it plays</param>
    /// <param name="Culture">the culture of a seed</param>
    /// <param name="Prepare">done to the culture before it plays, e.g. a planted pathway; null: nothing</param>
    /// <param name="YokedTo">
    /// with <see cref="PongCondition.Yoked"/>, the arm whose games it is given: the culture of
    /// each seed gets what that arm's culture of the next seed got (the last, the first's), so
    /// it is never given its own twin's games
    /// </param>
    public sealed record PongArm(string Name, PongCondition Condition, Func<int, CultureSettings> Culture, Action<CultureNetwork, PongSettings>? Prepare = null, string? YokedTo = null);

    /// <summary>A stretch of one session.</summary>
    /// <param name="HitShare">hits over hits and misses; NaN without either</param>
    /// <param name="Tracking">
    /// correlation, tick by tick, of the motor signal with the ball's height (positive: up
    /// with the ball up): how much the paddle follows what it is told, hits or not
    /// </param>
    /// <param name="RateHz">mean rate of every neuron, seen or not, Hz</param>
    /// <param name="Pathway">the synapse truth at the block's end: <see cref="PongExperiment.PathwayIndex"/></param>
    /// <param name="CorrectShare">avoidance: share of the responses judged that moved the paddle towards the ball; NaN otherwise</param>
    /// <param name="PulsesPerSecond">pulses given, per second</param>
    public readonly record struct PongBlock(double HitShare, double Tracking, double RateHz, double Pathway = double.NaN, double CorrectShare = double.NaN, double PulsesPerSecond = double.NaN);

    /// <summary>
    /// An open-loop probe: the same recorded ball and its pulses for every culture, whatever it
    /// does, so what a culture shows here it carries in itself, not in its loop.
    /// </summary>
    /// <param name="HitShare">share of the ball's arrivals at the edge the culture's paddle would have hit; NaN without any</param>
    /// <param name="Tracking">correlation of the motor signal with the ball's height, as in <see cref="PongBlock.Tracking"/></param>
    public readonly record struct PongProbe(double HitShare, double Tracking);

    /// <summary>One culture's session.</summary>
    /// <param name="Probes">with <see cref="PongExperiment.ProbeMs"/>, the probe before the game, then after each block; empty otherwise</param>
    public sealed record PongSession(string Arm, int Seed, IReadOnlyList<PongBlock> Blocks, IReadOnlyList<PongProbe> Probes)
    {
        /// <summary>A session without probes.</summary>
        public PongSession(string arm, int seed, IReadOnlyList<PongBlock> blocks) : this(arm, seed, blocks, Array.Empty<PongProbe>()) { }

        /// <summary>Mean hit share of the blocks that had hits or misses.</summary>
        public double HitShare => Mean(b => b.HitShare);

        /// <summary>Mean tracking of the blocks.</summary>
        public double Tracking => Mean(b => b.Tracking);

        private double Mean(Func<PongBlock, double> value)
        {
            double[] v = Blocks.Select(value).Where(x => !double.IsNaN(x)).ToArray();
            return v.Length == 0 ? double.NaN : v.Average();
        }
    }

    /// <summary>
    /// Arms × cultures, played in parallel: each seed is one culture, the same culture in every
    /// arm, so two arms compare pair by pair (<see cref="RankTests.SignedRank"/>). Every
    /// culture first settles without stimulation, then plays; each block is measured on its own,
    /// to follow learning in time. Yoked arms play after the arms they are yoked to.
    /// </summary>
    public sealed class PongExperiment
    {
        /// <summary>Game settings; each session's game gets its culture's seed.</summary>
        public required PongSettings Game { get; init; }

        /// <summary>Arms.</summary>
        public required IReadOnlyList<PongArm> Arms { get; init; }

        /// <summary>Seeds: the cultures.</summary>
        public required IReadOnlyList<int> Seeds { get; init; }

        /// <summary>Time to settle before the game, ms.</summary>
        public long SettleMs { get; init; } = 5000;

        /// <summary>Time played, ms.</summary>
        public long PlayMs { get; init; } = 10 * 60000;

        /// <summary>Length of a block, ms.</summary>
        public long BlockMs { get; init; } = 60000;

        /// <summary>
        /// Called as each block ends, from the thread that played it: the arm, the seed, the
        /// block's index and the block. For a long run, to keep each block as it comes.
        /// </summary>
        public Action<string, int, int, PongBlock>? BlockDone { get; init; }

        /// <summary>
        /// Length of an open-loop probe, ms; 0: none. With probes, every culture is probed before
        /// the game and after each block, its game held meanwhile: given the same recorded ball
        /// (one that always bounces back, so no paddle changes it) and only its pulses, the ball's
        /// place and distance as in <see cref="PongCondition.NoFeedback"/>. Its paddle is scored
        /// against that ball. A closed loop can make a culture play better with nothing learnt
        /// (pulses that stop when the paddle happens to move right steer it), and a yoked control
        /// cannot tell that from learning; a probe can.
        /// </summary>
        public long ProbeMs { get; init; }

        /// <summary>Seed of the probe's ball.</summary>
        public int ProbeSeed { get; init; } = 1;

        /// <summary>Called as each probe ends: the arm, the seed, the probe's index (0 before the game) and the probe.</summary>
        public Action<string, int, int, PongProbe>? ProbeDone { get; init; }

        /// <summary>
        /// The probe's recording: a game whose paddle fills the edge, so the ball always comes
        /// back and its course and pulses do not depend on the culture that played it.
        /// </summary>
        public PongRecording MakeProbe(CultureSettings culture)
        {
            var net = new CultureNetwork(culture with { Plasticity = PlasticityRule.None });
            var game = new PongGame(net, Game with { PaddleHeight = 1, Seed = ProbeSeed }, PongCondition.NoFeedback, record: true);
            game.Play(ProbeMs);
            return game.Recording!;
        }

        /// <summary>Run every arm on every culture; sessions in the order of the arms, then the seeds.</summary>
        public IReadOnlyList<PongSession> Run(CancellationToken cancel = default, IProgress<int>? done = null)
        {
            if (Arms.Count == 0 || Seeds.Count == 0) { throw new ArgumentException("Arms and seeds are needed."); }
            if (SettleMs < 0 || PlayMs <= 0 || BlockMs <= 0) { throw new ArgumentException("Times must be positive."); }
            if (Arms.Select(a => a.Name).Distinct().Count() != Arms.Count) { throw new ArgumentException("Arm names must differ."); }
            var byName = Arms.ToDictionary(a => a.Name);
            foreach (PongArm arm in Arms)
            {
                bool yoked = arm.Condition == PongCondition.Yoked;
                if (yoked != (arm.YokedTo != null)) { throw new ArgumentException($"Arm {arm.Name}: a yoked arm, and only one, names the arm it is yoked to."); }
                if (yoked && !(byName.TryGetValue(arm.YokedTo!, out PongArm? to) && to.Condition != PongCondition.Yoked)) { throw new ArgumentException($"Arm {arm.Name}: no arm {arm.YokedTo} that is not yoked itself."); }
            }
            if (Arms.Any(a => a.YokedTo != null) && Seeds.Distinct().Count() < 2) { throw new ArgumentException("A yoked arm needs two cultures or more."); }
            if (ProbeMs < 0) { throw new ArgumentException("Probe length must not be negative."); }
            PongRecording? probe = ProbeMs > 0 ? MakeProbe(Arms[0].Culture(Seeds[0])) : null;

            var recorded = new HashSet<string>(Arms.Where(a => a.YokedTo != null).Select(a => a.YokedTo!));
            var recordings = new System.Collections.Concurrent.ConcurrentDictionary<(string, int), PongRecording>();
            var sessions = new Dictionary<(string, int), PongSession>();
            int finished = 0;
            foreach (bool yokedPass in new[] { false, true })
            {
                var jobs = Arms.Where(a => (a.Condition == PongCondition.Yoked) == yokedPass)
                    .SelectMany(a => Seeds.Select((s, i) => (Arm: a, Seed: s, Partner: Seeds[(i + 1) % Seeds.Count]))).ToArray();
                var played = new PongSession[jobs.Length];
                Parallel.For(0, jobs.Length, new ParallelOptions { CancellationToken = cancel }, k =>
                {
                    (PongArm arm, int seed, int partner) = jobs[k];
                    PongRecording? replay = arm.YokedTo != null ? recordings[(arm.YokedTo, partner)] : null;
                    played[k] = Play(arm, seed, replay, recorded.Contains(arm.Name) ? r => recordings[(arm.Name, seed)] = r : null, probe, cancel);
                    done?.Report(Interlocked.Increment(ref finished));
                });
                for (int k = 0; k < jobs.Length; ++k) { sessions[(jobs[k].Arm.Name, jobs[k].Seed)] = played[k]; }
            }
            return Arms.SelectMany(a => Seeds.Select(s => sessions[(a.Name, s)])).ToArray();
        }

        /// <summary>Correlation of the motor signal with the ball's height, tick by tick.</summary>
        private sealed class Tracker
        {
            private double _sxy, _sxx, _syy;

            public Tracker(PongGame game) => game.Ticked += (_, y, signal) =>
            {
                double a = 0.5 - y;
                _sxy += a * signal;
                _sxx += a * a;
                _syy += signal * signal;
            };

            public void Reset() => _sxy = _sxx = _syy = 0;

            public double Value => _sxx > 0 && _syy > 0 ? _sxy / Math.Sqrt(_sxx * _syy) : double.NaN;
        }

        private PongSession Play(PongArm arm, int seed, PongRecording? replay, Action<PongRecording>? keep, PongRecording? probe, CancellationToken cancel)
        {
            var culture = new CultureNetwork(arm.Culture(seed));
            PongSettings game = Game with { Seed = seed };
            arm.Prepare?.Invoke(culture, game);
            culture.Advance((int)SettleMs);
            var probes = new List<PongProbe>();
            void Probe()
            {
                if (probe == null) { return; }
                long from = culture.TimeMs;
                var test = new PongGame(culture, game, probe);
                var tracker = new Tracker(test);
                test.Play(ProbeMs, cancel);
                var p = new PongProbe(test.Result.HitShare(from, culture.TimeMs), tracker.Value);
                ProbeDone?.Invoke(arm.Name, seed, probes.Count, p);
                probes.Add(p);
            }
            Probe();
            // The game starts after the first probe, so yoked games keep in step with the ones they replay.
            var pong = replay != null ? new PongGame(culture, game, replay) : new PongGame(culture, game, arm.Condition, record: keep != null);
            var track = new Tracker(pong);
            var blocks = new List<PongBlock>();
            long played = 0;
            while (played < PlayMs)
            {
                long from = culture.TimeMs, spikes = culture.TotalSpikes;
                PongResult before = pong.Result;
                track.Reset();
                pong.Play(Math.Min(BlockMs, PlayMs - played), cancel);
                long to = culture.TimeMs;
                played += to - from;
                PongResult after = pong.Result;
                double seconds = (to - from) / 1000.0;
                double tracking = track.Value;
                double rate = (culture.TotalSpikes - spikes) / seconds / culture.NeuronCount;
                long judged = after.Judged - before.Judged;
                var block = new PongBlock(after.HitShare(from, to), tracking, rate, PathwayIndex(culture, game),
                    judged == 0 ? double.NaN : (double)(after.Correct - before.Correct) / judged, (after.Pulses - before.Pulses) / seconds);
                BlockDone?.Invoke(arm.Name, seed, blocks.Count, block);
                blocks.Add(block);
                Probe();
            }
            if (pong.Recording != null) { keep?.Invoke(pong.Recording); }
            return new PongSession(arm.Name, seed, blocks, probes);
        }

        /// <summary>
        /// The synapse truth of a learnt game: how much more strongly the neurons within
        /// <paramref name="radius"/> electrodes of the sensory electrodes of the upper half of the
        /// field reach the up region than the down one, plus the same for the lower half and the
        /// down region; mean weights of the excitatory synapses, targets by their nearest
        /// electrode. 0 for no preference; what <see cref="Plant"/> raises.
        /// </summary>
        public static double PathwayIndex(CultureNetwork culture, PongSettings game, double radius = 1.5)
        {
            int half = game.SensoryChannels.Length / 2;
            int cols = culture.Cols, rows = culture.Rows;
            Func<int, bool> Near(IEnumerable<int> channels)
            {
                int[] chs = channels.ToArray();
                return i => chs.Any(ch =>
                {
                    double dr = culture.Row[i] - ch / cols, dc = culture.Col[i] - ch % cols, dh = culture.Height[i];
                    return dr * dr + dc * dc + dh * dh <= radius * radius;
                });
            }
            Func<int, bool> In(int[] channels)
            {
                var set = new HashSet<int>(channels);
                return j => set.Contains(Math.Clamp((int)Math.Round(culture.Row[j]), 0, rows - 1) * cols + Math.Clamp((int)Math.Round(culture.Col[j]), 0, cols - 1));
            }
            Func<int, bool> upper = Near(game.SensoryChannels.Take(half)), lower = Near(game.SensoryChannels.Skip(half));
            Func<int, bool> up = In(game.UpChannels), down = In(game.DownChannels);
            return culture.MeanWeight(upper, up) - culture.MeanWeight(upper, down) + culture.MeanWeight(lower, down) - culture.MeanWeight(lower, up);
        }

        /// <summary>
        /// A positive control: learning planted by hand before the game. The synapses from the
        /// sensory electrodes of the upper half of the field (the first half of
        /// <see cref="PongSettings.SensoryChannels"/>) to the up region, and from the lower half
        /// to the down region, get <paramref name="delta"/> stronger (up to the culture's largest
        /// weight), so the paddle tends to follow the ball. Scrambled: the other way round, the
        /// same change without the right sense.
        /// </summary>
        public static Action<CultureNetwork, PongSettings> Plant(double delta, bool scrambled = false, double radius = 1.5) => (culture, game) =>
        {
            int half = game.SensoryChannels.Length / 2;
            int[] upper = game.SensoryChannels.Take(half).ToArray(), lower = game.SensoryChannels.Skip(half).ToArray();
            double cap = culture.Settings.MaxWeight;
            culture.Strengthen(upper, scrambled ? game.DownChannels : game.UpChannels, delta, cap, radius);
            culture.Strengthen(lower, scrambled ? game.UpChannels : game.DownChannels, delta, cap, radius);
        };

        /// <summary>
        /// Compare two arms culture by culture on a measure: the median difference and the
        /// signed-rank test that the first is larger.
        /// </summary>
        public static (double MedianDifference, TestResult Test) Compare(IReadOnlyList<PongSession> sessions, string first, string second, Func<PongSession, double> measure)
        {
            var a = sessions.Where(s => s.Arm == first).ToDictionary(s => s.Seed);
            var b = sessions.Where(s => s.Arm == second).ToDictionary(s => s.Seed);
            int[] seeds = a.Keys.Intersect(b.Keys).OrderBy(s => s).ToArray();
            if (seeds.Length == 0) { throw new ArgumentException("The arms share no culture."); }
            double[] x = seeds.Select(s => measure(a[s])).ToArray(), y = seeds.Select(s => measure(b[s])).ToArray();
            double[] diff = x.Zip(y, (p, q) => p - q).Where(d => !double.IsNaN(d)).OrderBy(d => d).ToArray();
            double median = diff.Length == 0 ? double.NaN
                : diff.Length % 2 == 1 ? diff[diff.Length / 2] : (diff[diff.Length / 2 - 1] + diff[diff.Length / 2]) / 2;
            return (median, RankTests.SignedRank(x, y));
        }

        /// <summary>A line per arm: hit share and tracking of each culture.</summary>
        public static string Summary(IReadOnlyList<PongSession> sessions) => string.Join(Environment.NewLine,
            sessions.GroupBy(s => s.Arm).Select(g => string.Format(CultureInfo.InvariantCulture,
                "{0}: hit share {1:0.00} ({2}), tracking {3:0.000} ({4})", g.Key,
                g.Average(s => s.HitShare), string.Join(" ", g.Select(s => s.HitShare.ToString("0.00", CultureInfo.InvariantCulture))),
                g.Average(s => s.Tracking), string.Join(" ", g.Select(s => s.Tracking.ToString("0.000", CultureInfo.InvariantCulture))))));
    }
}
