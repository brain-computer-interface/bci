namespace Experiments
{
    /// <summary>An experiment: its name on the command line, what it does, and the run.</summary>
    public sealed record Experiment(string Name, string Description, Action<Report> Run);

    /// <summary>
    /// The long experiments behind the results, each by name, so any of them can be run again:
    /// <c>dotnet run -c Release --project Experiments -- NAME [--out FOLDER]</c>. Each writes
    /// to FOLDER/NAME.txt (default: bci-experiments in the temp folder), appending as it goes.
    /// </summary>
    public static class Program
    {
        /// <summary>Every experiment.</summary>
        public static IReadOnlyList<Experiment> All { get; } =
            PongExperiments.All.Concat(EpilepsyExperiments.All).Concat(AxonExperiments.All).Concat(FigureExperiments.All).ToArray();

        public static int Main(string[] args)
        {
            string folder = Path.Combine(Path.GetTempPath(), "bci-experiments");
            var names = new List<string>();
            for (int i = 0; i < args.Length; ++i)
            {
                if (args[i] == "--out" && i + 1 < args.Length) { folder = args[++i]; }
                else { names.Add(args[i]); }
            }
            if (names.Count == 0 || names.Contains("list"))
            {
                Console.WriteLine("Usage: Experiments NAME... [--out FOLDER]");
                foreach (Experiment e in All) { Console.WriteLine($"  {e.Name,-28} {e.Description}"); }
                return names.Count == 0 ? 1 : 0;
            }
            Experiment[] chosen = names.Select(n => All.FirstOrDefault(e => e.Name == n)).OfType<Experiment>().ToArray();
            string[] unknown = names.Where(n => All.All(e => e.Name != n)).ToArray();
            if (unknown.Length > 0)
            {
                Console.Error.WriteLine($"No experiment {string.Join(", ", unknown)}; see 'list'.");
                return 1;
            }
            foreach (Experiment e in chosen)
            {
                var report = new Report(Path.Combine(folder, e.Name + ".txt"));
                report.Line($"# {e.Name} {DateTime.Now:yyyy-MM-dd HH:mm}: {e.Description}");
                var clock = System.Diagnostics.Stopwatch.StartNew();
                e.Run(report);
                report.Line($"# {e.Name} done in {clock.Elapsed.TotalMinutes:0.0} min");
            }
            return 0;
        }
    }
}
