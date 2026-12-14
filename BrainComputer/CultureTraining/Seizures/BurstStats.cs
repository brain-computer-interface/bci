using System.Globalization;
using ControlsUI;
using NeuroInterfaces;

namespace CultureTraining.Seizures
{
    /// <summary>
    /// How a culture bursts over a stretch of its spontaneous activity: network bursts found by
    /// <see cref="Bursts.Detect"/> in the spikes seen, and how long and wide they are. A burst
    /// longer than <see cref="SeizureMs"/> counts as a seizure-like event (SLE).
    /// </summary>
    /// <param name="Minutes">length of the stretch</param>
    /// <param name="Spikes">spikes seen</param>
    /// <param name="List">the bursts, in time order, times in ms from the stretch's start</param>
    /// <param name="Electrodes">electrodes of the array</param>
    public sealed record BurstStats(double Minutes, int Spikes, IReadOnlyList<Burst> List, int Electrodes)
    {
        /// <summary>Share of electrodes that must spike in a 10 ms bin for a burst, %.</summary>
        public const double DefaultMinPercent = 10;

        /// <summary>A burst at least this long is a seizure-like event, ms.</summary>
        public const double SeizureMs = 500;

        /// <summary>
        /// Bursts in spikes seen from <paramref name="fromMs"/> for <paramref name="lengthMs"/>.
        /// </summary>
        public static BurstStats Of(IEnumerable<ElectrodeSpike> spikes, int electrodes, long fromMs, long lengthMs,
            double minPercent = DefaultMinPercent)
        {
            var ch = new List<int>();
            var t = new List<long>();
            foreach (ElectrodeSpike s in spikes)
            {
                if (s.TimeMs < fromMs || s.TimeMs >= fromMs + lengthMs) { continue; }
                ch.Add(s.Channel);
                t.Add(s.TimeMs - fromMs);
            }
            List<Burst> list = Bursts.Detect(ch.ToArray(), t.ToArray(), electrodes, lengthMs, 1000, minPercent);
            return new BurstStats(lengthMs / 60000.0, t.Count, list, electrodes);
        }

        /// <summary>
        /// Run a culture for <paramref name="lengthMs"/> and find its bursts.
        /// </summary>
        public static BurstStats Run(IClosedLoop culture, long lengthMs, double minPercent = DefaultMinPercent)
        {
            long from = culture.TimeMs;
            IReadOnlyList<ElectrodeSpike> seen = culture.Advance((int)lengthMs);
            return Of(seen, culture.Rows * culture.Cols, from, lengthMs, minPercent);
        }

        /// <summary>Bursts a minute.</summary>
        public double PerMinute => Minutes > 0 ? List.Count / Minutes : 0;

        /// <summary>Seizure-like events a minute.</summary>
        public double SeizuresPerMinute => Minutes > 0 ? List.Count(b => b.End - b.Start >= SeizureMs) / Minutes : 0;

        /// <summary>Share of the spikes seen that fall in bursts.</summary>
        public double InBursts => Spikes == 0 ? 0 : List.Sum(b => b.Spikes) / (double)Spikes;

        /// <summary>Durations, ms, shortest first.</summary>
        public double[] Durations => List.Select(b => (double)(b.End - b.Start)).OrderBy(x => x).ToArray();

        /// <summary>Electrodes in each burst, fewest first.</summary>
        public double[] Widths => List.Select(b => (double)b.Channels).OrderBy(x => x).ToArray();

        /// <summary>The <paramref name="q"/> quantile of sorted values; 0 for none.</summary>
        public static double Quantile(double[] sorted, double q) =>
            sorted.Length == 0 ? 0 : sorted[Math.Min(sorted.Length - 1, (int)(q * sorted.Length))];

        /// <summary>One line: rate, bursts, their durations and widths, SLE.</summary>
        public string Describe()
        {
            double[] d = Durations, w = Widths;
            return string.Format(CultureInfo.InvariantCulture,
                "seen {0,5:0.0} spikes/s/el | bursts {1,5:0.0}/min, {2,4:P0} of spikes | duration median {3,4:0} p90 {4,4:0} max {5,5:0} ms"
                + " | electrodes median {6,3:0} max {7,3:0} | SLE (≥{8:0} ms) {9,4:0.0}/min",
                Minutes > 0 ? Spikes / (Minutes * 60) / Electrodes : 0, PerMinute, InBursts,
                Quantile(d, 0.5), Quantile(d, 0.9), d.Length == 0 ? 0 : d[^1],
                Quantile(w, 0.5), w.Length == 0 ? 0 : w[^1], SeizureMs, SeizuresPerMinute);
        }
    }
}
