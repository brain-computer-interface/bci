using HDF.PInvoke;

namespace NwbFormat
{
    /// <summary>A stimulation pulse.</summary>
    /// <param name="TimeMs">when it was delivered, ms from the start</param>
    /// <param name="Channels">electrodes pulsed together (ch = r·C + c)</param>
    /// <param name="Kind">what it was for, e.g. "sensory", "hit", "miss"</param>
    public sealed record NwbStimulus(long TimeMs, int[] Channels, string Kind);

    /// <summary>A quantity sampled at a fixed rate, e.g. the ball's position.</summary>
    /// <param name="Name">name in the file: letters, digits and '_'</param>
    /// <param name="Description">what it is</param>
    /// <param name="Unit">its unit</param>
    /// <param name="StartS">time of the first sample, s</param>
    /// <param name="RateHz">samples per second</param>
    /// <param name="Data">the samples</param>
    public sealed record NwbSeries(string Name, string Description, string Unit, double StartS, double RateHz, double[] Data);

    /// <summary>An integer column of an <see cref="NwbEvents"/> table.</summary>
    public sealed record NwbColumn(string Name, string Description, int[] Values);

    /// <summary>Events with a start and a stop, e.g. the rallies of a game.</summary>
    /// <param name="Name">name in the file: letters, digits and '_'</param>
    /// <param name="Description">what they are</param>
    /// <param name="StartS">start of each, s</param>
    /// <param name="StopS">stop of each, s (equal to the start for a moment)</param>
    /// <param name="Columns">more about each, or empty</param>
    public sealed record NwbEvents(string Name, string Description, double[] StartS, double[] StopS, IReadOnlyList<NwbColumn> Columns);

    /// <summary>
    /// A closed-loop session of a culture: no raw signal, but the spikes its electrodes saw (to
    /// the millisecond), the pulses it was given, and what the program did with them.
    /// </summary>
    public sealed record NwbClosedLoopSession
    {
        /// <summary>Electrode rows.</summary>
        public required int Rows { get; init; }

        /// <summary>Electrode columns.</summary>
        public required int Cols { get; init; }

        /// <summary>Electrode of each spike seen.</summary>
        public required int[] SpikeChannels { get; init; }

        /// <summary>Time of each spike seen, ms.</summary>
        public required long[] SpikeTimesMs { get; init; }

        /// <summary>What the spikes are, e.g. the culture's settings.</summary>
        public string SpikesDescription { get; init; } = "spikes seen on the electrodes, to the millisecond";

        /// <summary>The pulses given, in order of time.</summary>
        public IReadOnlyList<NwbStimulus> Stimuli { get; init; } = Array.Empty<NwbStimulus>();

        /// <summary>Width of a pulse as the file gives it, ms: the step it was delivered in.</summary>
        public double PulseMs { get; init; } = 1;

        /// <summary>How the culture was stimulated (/general/stimulus), or null.</summary>
        public string? StimulusDescription { get; init; }

        /// <summary>Quantities of the program sampled as it ran (/processing/behavior).</summary>
        public IReadOnlyList<NwbSeries> Behaviour { get; init; } = Array.Empty<NwbSeries>();

        /// <summary>Events of the program (/intervals).</summary>
        public IReadOnlyList<NwbEvents> Events { get; init; } = Array.Empty<NwbEvents>();

        /// <summary>Anything else to keep (/general/notes), e.g. the culture's settings; or null.</summary>
        public string? Notes { get; init; }
    }

    public static partial class NwbExport
    {
        public const string IntervalsPath = "/intervals";
        public const string StimulationPath = IntervalsPath + "/stimulation";
        public const string BehaviorPath = "/processing/behavior";

        /// <summary>Method name of the spikes of a closed-loop session (/processing/ecephys/spikes_culture).</summary>
        public const string SessionSpikes = "culture";

        /// <summary>
        /// Write a closed-loop session to <paramref name="fileName"/>, replacing the file; a file it
        /// has created is deleted if writing fails. The electrodes table has every electrode;
        /// the spikes go to /processing/ecephys/spikes_culture (peak_sample in ms), the pulses
        /// to /intervals/stimulation, the program's events to /intervals and its quantities to
        /// /processing/behavior.
        /// </summary>
        public static void ExportSession(NwbClosedLoopSession s, string fileName, NwbInfo info)
        {
            if (s.Rows < 1 || s.Cols < 1) { throw new ArgumentException("No electrodes."); }
            if (s.SpikeChannels.Length != s.SpikeTimesMs.Length) { throw new ArgumentException("Spike channels and times differ in length."); }
            if (string.IsNullOrWhiteSpace(info.SessionDescription)) { throw new ArgumentException("NWB needs a session description.", nameof(info)); }
            int[] channels = Enumerable.Range(0, s.Rows * s.Cols).ToArray();
            var rowOf = channels.ToDictionary(ch => ch, ch => ch);
            if (s.Stimuli.SelectMany(p => p.Channels).FirstOrDefault(ch => !rowOf.ContainsKey(ch), -1) is int bad and >= 0)
            {
                throw new ArgumentException($"A pulse on electrode {bad}, outside the array.");
            }

            bool created = false;
            try
            {
                lock (Hdf5.Sync)
                {
                    long file = H5F.create(fileName, H5F.ACC_TRUNC, H5P.DEFAULT, H5P.DEFAULT);
                    if (file < 0) { throw new IOException($"Cannot create {fileName}"); }
                    created = true;
                    try
                    {
                        WriteFile(file, s.Cols, null, channels, info, s.Notes, s.StimulusDescription);
                        NwbSpikes.Write(file, new[] { new NwbDetections(SessionSpikes, s.SpikesDescription, s.SpikeChannels, s.SpikeTimesMs, channels) },
                            rowOf, 1000);
                        H5io.Group(file, IntervalsPath);
                        if (s.Stimuli.Count > 0) { WriteStimulation(file, s.Stimuli, s.PulseMs); }
                        foreach (NwbEvents e in s.Events.Where(e => e.StartS.Length > 0)) { WriteEvents(file, e); }
                        if (s.Behaviour.Count > 0) { WriteBehaviour(file, s.Behaviour); }
                    }
                    finally
                    {
                        H5F.close(file);
                    }
                }
            }
            catch when (created)
            {
                try { File.Delete(fileName); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                throw;
            }
        }

        /// <summary>A TimeIntervals table with its start_time and stop_time columns; returns it open.</summary>
        private static long Intervals(long file, string path, string description, string[] more, double[] start, double[] stop)
        {
            long table = H5io.CreateGroup(file, path);
            H5io.Attribute(table, "colnames", new[] { "start_time", "stop_time" }.Concat(more).ToArray(), true);
            H5io.Attribute(table, "description", description);
            Typed(table, "TimeIntervals");
            Ids(table, start.Length);
            Column(H5io.Numbers(table, "start_time", H5T.NATIVE_DOUBLE, start, keepOpen: true), "Start time of epoch, in seconds");
            Column(H5io.Numbers(table, "stop_time", H5T.NATIVE_DOUBLE, stop, keepOpen: true), "Stop time of epoch, in seconds");
            return table;
        }

        private static void WriteStimulation(long file, IReadOnlyList<NwbStimulus> pulses, double pulseMs)
        {
            double[] start = pulses.Select(p => p.TimeMs / 1000.0).ToArray();
            long table = Intervals(file, StimulationPath,
                $"stimulation pulses: when, on which electrodes together, and what for; a pulse lasts the {pulseMs:0.###} ms step it is delivered in",
                new[] { "electrodes", "kind" }, start, start.Select(t => t + pulseMs / 1000).ToArray());
            try
            {
                Region(file, table, "electrodes", pulses.SelectMany(p => p.Channels).Select(ch => (long)ch).ToArray(), "electrodes pulsed");
                ulong end = 0;
                NwbSpikes.Index(file, table, StimulationPath, "electrodes", pulses.Select(p => end += (ulong)p.Channels.Length).ToArray());
                Column(H5io.Text(table, "kind", pulses.Select(p => p.Kind).ToArray(), true, keepOpen: true), "what the pulse was for");
            }
            finally
            {
                H5G.close(table);
            }
        }

        private static void WriteEvents(long file, NwbEvents e)
        {
            string path = IntervalsPath + "/" + Name(e.Name);
            long table = Intervals(file, path, e.Description, e.Columns.Select(c => Name(c.Name)).ToArray(), e.StartS, e.StopS);
            try
            {
                foreach (NwbColumn c in e.Columns)
                {
                    if (c.Values.Length != e.StartS.Length) { throw new ArgumentException($"{e.Name}.{c.Name}: one value per event."); }
                    Column(H5io.Numbers(table, Name(c.Name), H5T.NATIVE_INT32, c.Values, keepOpen: true), c.Description);
                }
            }
            finally
            {
                H5G.close(table);
            }
        }

        private static void WriteBehaviour(long file, IReadOnlyList<NwbSeries> series)
        {
            long module = H5io.CreateGroup(file, BehaviorPath);
            try
            {
                H5io.Attribute(module, "description", "what the program did as the culture played");
                Typed(module, "ProcessingModule");
                foreach (NwbSeries x in series)
                {
                    long ts = H5io.CreateGroup(module, Name(x.Name));
                    try
                    {
                        H5io.Attribute(ts, "comments", "no comments");
                        H5io.Attribute(ts, "description", x.Description);
                        Typed(ts, "TimeSeries");
                        long data = H5io.Numbers(ts, "data", H5T.NATIVE_DOUBLE, x.Data, keepOpen: true);
                        try
                        {
                            H5io.Attribute(data, "conversion", 1.0);
                            H5io.Attribute(data, "offset", 0.0);
                            H5io.Attribute(data, "resolution", -1.0);
                            H5io.Attribute(data, "unit", x.Unit);
                        }
                        finally
                        {
                            H5D.close(data);
                        }
                        long start = H5io.Numbers(ts, "starting_time", H5T.NATIVE_DOUBLE, new[] { x.StartS }, scalar: true, keepOpen: true);
                        try
                        {
                            H5io.Attribute(start, "rate", x.RateHz);
                            H5io.Attribute(start, "unit", "seconds");
                        }
                        finally
                        {
                            H5D.close(start);
                        }
                    }
                    finally
                    {
                        H5G.close(ts);
                    }
                }
            }
            finally
            {
                H5G.close(module);
            }
        }

        /// <summary>A name for the file: letters, digits and '_'.</summary>
        private static string Name(string name)
        {
            string s = new(name.Trim().Select(c => char.IsAsciiLetterOrDigit(c) ? c : '_').ToArray());
            return s.Length == 0 ? "unnamed" : s;
        }
    }
}
