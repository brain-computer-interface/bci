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
    public sealed record PongArm(string Name, PongCondition Condition, Func<int, CultureSettings> Culture, Action<CultureNetwork, PongSettings>? Prepare = null);

    /// <summary>A stretch of one session.</summary>
    /// <param name="HitShare">hits over hits and misses; NaN without either</param>
    /// <param name="Tracking">
    /// correlation, tick by tick, of the motor signal with the ball's height (positive: up
    /// with the ball up): how much the paddle follows what it is told, hits or not
    /// </param>
    /// <param name="RateHz">mean rate of every neuron, seen or not, Hz</param>
    public readonly record struct PongBlock(double HitShare, double Tracking, double RateHz);

    /// <summary>One culture's session.</summary>
    public sealed record PongSession(string Arm, int Seed, IReadOnlyList<PongBlock> Blocks)
    {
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
    /// to follow learning in time.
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

        /// <summary>Run every arm on every culture; sessions in the order of the arms, then the seeds.</summary>
        public IReadOnlyList<PongSession> Run(CancellationToken cancel = default, IProgress<int>? done = null)
        {
            if (Arms.Count == 0 || Seeds.Count == 0) { throw new ArgumentException("Arms and seeds are needed."); }
            if (SettleMs < 0 || PlayMs <= 0 || BlockMs <= 0) { throw new ArgumentException("Times must be positive."); }
            if (Arms.Select(a => a.Name).Distinct().Count() != Arms.Count) { throw new ArgumentException("Arm names must differ."); }
            var jobs = Arms.SelectMany(a => Seeds.Select(s => (Arm: a, Seed: s))).ToArray();
            var sessions = new PongSession[jobs.Length];
            int finished = 0;
            Parallel.For(0, jobs.Length, new ParallelOptions { CancellationToken = cancel }, k =>
            {
                sessions[k] = Play(jobs[k].Arm, jobs[k].Seed, cancel);
                done?.Report(Interlocked.Increment(ref finished));
            });
            return sessions;
        }

        private PongSession Play(PongArm arm, int seed, CancellationToken cancel)
        {
            var culture = new CultureNetwork(arm.Culture(seed));
            PongSettings game = Game with { Seed = seed };
            arm.Prepare?.Invoke(culture, game);
            culture.Advance((int)SettleMs);
            var pong = new PongGame(culture, game, arm.Condition);
            double sxy = 0, sxx = 0, syy = 0;
            pong.Ticked += (_, y, signal) =>
            {
                double a = 0.5 - y;
                sxy += a * signal;
                sxx += a * a;
                syy += signal * signal;
            };
            var blocks = new List<PongBlock>();
            long start = culture.TimeMs, end = start + PlayMs;
            while (culture.TimeMs < end)
            {
                long from = culture.TimeMs, spikes = culture.TotalSpikes;
                sxy = sxx = syy = 0;
                pong.Play(Math.Min(BlockMs, end - from), cancel);
                long to = culture.TimeMs;
                double tracking = sxx > 0 && syy > 0 ? sxy / Math.Sqrt(sxx * syy) : double.NaN;
                double rate = (culture.TotalSpikes - spikes) / ((to - from) / 1000.0) / culture.NeuronCount;
                blocks.Add(new PongBlock(pong.Result.HitShare(from, to), tracking, rate));
            }
            return new PongSession(arm.Name, seed, blocks);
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
