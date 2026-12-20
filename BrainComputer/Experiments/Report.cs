namespace Experiments
{
    /// <summary>
    /// Where an experiment writes: each line to the console and appended at once to its file,
    /// so a run cut short (a power cut) keeps everything it had found. Safe from many threads.
    /// </summary>
    public sealed class Report
    {
        private readonly object _gate = new();

        /// <summary>A report to <paramref name="file"/>, whose folder is made if need be.</summary>
        public Report(string file)
        {
            File = file;
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(file))!);
        }

        /// <summary>The file appended to.</summary>
        public string File { get; }

        /// <summary>Write a line.</summary>
        public void Line(string line)
        {
            lock (_gate)
            {
                System.IO.File.AppendAllText(File, line + Environment.NewLine);
                Console.WriteLine(line);
            }
        }
    }
}
