using System.Globalization;
using DeviceSimulator;
using NeuroInterfaces;

namespace CultureServer
{
    /// <summary>
    /// A simulated culture served over standard input and output, for a program that talks to
    /// CL1 through Cortical Labs' SDK: its simulator reads frames and spikes from a data source,
    /// and cl1/culture_source.py is one that asks this server. Lines in, ASCII:
    /// <list type="bullet">
    /// <item><c>S frame channel current_uA</c>: a pulse at a frame (25 kHz) on a CL1 channel; no answer.</item>
    /// <item><c>R from count</c>: the spikes of frames [from, from + count); answer one line,
    /// <c>n frame channel frame channel …</c>.</item>
    /// <item><c>Q</c>: quit.</item>
    /// </list>
    /// The culture steps a millisecond (25 frames) at a time, so a pulse lands at the start of
    /// the millisecond it falls in, or of the next one if that one is already stepped (under a
    /// millisecond late); a spike is put at the middle of its millisecond. CL1 numbers its 8 × 8
    /// channels by column (col × 8 + row), the culture by row.
    /// Every pulse is the culture's one pulse, whatever its current.
    /// </summary>
    public static class Program
    {
        private const int FramesPerMs = 25;

        public static int Main(string[] args)
        {
            CultureSettings culture = Parse(args, out int settleMs, out string? load);
            CultureNetwork net = load != null ? CultureNetwork.Load(load) : new CultureNetwork(culture);
            if (net.Rows * net.Cols != 64) { Console.Error.WriteLine("CL1 has 64 channels: the culture must be 8 × 8."); return 2; }
            net.Advance(settleMs);
            long startMs = net.TimeMs;
            var pending = new SortedDictionary<long, List<int>>();
            var early = new List<(long Frame, int Channel)>();
            using var input = new StreamReader(Console.OpenStandardInput());
            using var output = new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = false, NewLine = "\n" };
            output.WriteLine($"READY {net.Rows} {net.Cols} {net.NeuronCount}");
            output.Flush();
            var answer = new System.Text.StringBuilder();
            string? line;
            while ((line = input.ReadLine()) != null)
            {
                string[] p = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (p.Length == 0) { continue; }
                switch (p[0])
                {
                    case "S":
                    {
                        long frame = long.Parse(p[1], CultureInfo.InvariantCulture);
                        int ours = Ours(int.Parse(p[2], CultureInfo.InvariantCulture), net.Cols);
                        long ms = Math.Max(frame / FramesPerMs, net.TimeMs - startMs);
                        if (!pending.TryGetValue(ms, out List<int>? list)) { pending[ms] = list = new List<int>(); }
                        list.Add(ours);
                        break;
                    }
                    case "R":
                    {
                        long from = long.Parse(p[1], CultureInfo.InvariantCulture), to = from + long.Parse(p[2], CultureInfo.InvariantCulture);
                        // Step every millisecond that begins before the end of the read.
                        long untilMs = (to + FramesPerMs - 1) / FramesPerMs;
                        while (net.TimeMs - startMs < untilMs)
                        {
                            long ms = net.TimeMs - startMs;
                            if (pending.Remove(ms, out List<int>? pulses)) { net.Stimulate(pulses); }
                            foreach (ElectrodeSpike s in net.Advance(1)) { early.Add((ms * FramesPerMs + FramesPerMs / 2, Theirs(s.Channel, net.Cols))); }
                        }
                        answer.Clear();
                        int n = 0;
                        var later = new List<(long, int)>();
                        foreach ((long f, int ch) in early)
                        {
                            if (f >= to) { later.Add((f, ch)); continue; }
                            if (f < from) { continue; }
                            answer.Append(' ').Append(f).Append(' ').Append(ch);
                            ++n;
                        }
                        early = later;
                        output.Write(n);
                        output.WriteLine(answer.ToString());
                        output.Flush();
                        break;
                    }
                    case "Q":
                        return 0;
                }
            }
            return 0;
        }

        /// <summary>The culture's channel of a CL1 channel.</summary>
        public static int Ours(int cl1, int cols) => cl1 % 8 * cols + cl1 / 8;

        /// <summary>The CL1 channel of a culture's channel.</summary>
        public static int Theirs(int ours, int cols) => ours % cols * 8 + ours / cols;

        private static CultureSettings Parse(string[] args, out int settleMs, out string? load)
        {
            var s = new CultureSettings { Rows = 8, Cols = 8, StdpAmplitude = 0.01, StdpCarryOver = 0, StdpDriftPerSecond = 0 };
            settleMs = 5000;
            load = null;
            for (int i = 0; i + 1 < args.Length; i += 2)
            {
                string v = args[i + 1];
                double d() => double.Parse(v, CultureInfo.InvariantCulture);
                s = args[i] switch
                {
                    "--seed" => s with { Seed = int.Parse(v, CultureInfo.InvariantCulture) },
                    "--neurons" => s with { Neurons = int.Parse(v, CultureInfo.InvariantCulture) },
                    "--stdp" => s with { StdpAmplitude = d() },
                    "--plasticity" => s with { Plasticity = Enum.Parse<PlasticityRule>(v, ignoreCase: true) },
                    "--layers" => s with { Layers = int.Parse(v, CultureInfo.InvariantCulture) },
                    _ => s,
                };
                if (args[i] == "--settle-ms") { settleMs = int.Parse(v, CultureInfo.InvariantCulture); }
                if (args[i] == "--load") { load = v; }
            }
            s.Validate();
            return s;
        }
    }
}
