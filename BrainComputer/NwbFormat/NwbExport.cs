using System.Globalization;
using System.Runtime.InteropServices;
using HDF.PInvoke;
using NeuroInterfaces;

namespace NwbFormat
{
    /// <summary>
    /// Writes a recording as NWB 2.x (HDF5), readable by pynwb and MatNWB:
    /// <list type="bullet">
    /// <item><c>/acquisition/ElectricalSeries</c>: the raw samples, uint16, time × channels, unchanged;
    /// volts = data·conversion + offset give the recording's own values.</item>
    /// <item><c>/general/devices</c>, an electrode group and the electrodes table, with the row
    /// and column of each channel on the grid (and positions when the pitch is given).</item>
    /// <item>Session metadata: only what <see cref="NwbInfo"/> holds.</item>
    /// <item>Spikes of detectors and units of their clusters, when given (<see cref="NwbSpikes"/>).</item>
    /// <item>Reconstructed neurons, and a simulated recording's true spikes and neurons (<see cref="NwbAnalysis"/>).</item>
    /// </list>
    /// </summary>
    public static partial class NwbExport
    {
        public const string NwbVersion = "2.7.0";
        public const string SeriesPath = "/acquisition/ElectricalSeries";
        public const string ElectrodesPath = "/general/extracellular_ephys/electrodes";

        /// <summary>Samples written per HDF5 call (frames × channels).</summary>
        private const int BlockSamples = 1 << 20;

        /// <summary>Chunk: frames × channels. Reading one channel touches few chunks.</summary>
        internal const int ChunkFrames = 4096, ChunkChannels = 64;

        /// <summary>
        /// Write <paramref name="data"/> to <paramref name="fileName"/>, replacing the file.
        /// A file it has created is deleted if writing fails or is cancelled.
        /// </summary>
        /// <exception cref="InvalidDataException">the recording is empty or its samples cannot be read</exception>
        /// <param name="detections">spikes of detectors, with their clusters; null or empty for none</param>
        /// <param name="morphologies">neurons reconstructed from them; null or empty for none</param>
        /// <remarks>A recording that knows its true spikes and neurons (<see cref="ISimulationTruth"/>) saves them too.</remarks>
        public static void Export(IBrainRawData data, string fileName, NwbInfo info, IProgress<int>? progress, CancellationToken cancel,
            IReadOnlyList<NwbDetections>? detections = null, IReadOnlyList<NwbMorphology>? morphologies = null)
        {
            if (data.R == 0 || data.C == 0 || data.SamplesCnt == 0)
            {
                throw new InvalidDataException("The recording is empty.");
            }
            if (string.IsNullOrWhiteSpace(info.SessionDescription))
            {
                throw new ArgumentException("NWB needs a session description.", nameof(info));
            }

            int[] channels = Enumerable.Range(0, (int)(data.R * data.C))
                .Where(ch => data.GetRaw(ch, 0, 1) != null).ToArray();
            if (channels.Length == 0)
            {
                throw new InvalidDataException("The recording has no readable channels.");
            }

            bool created = false;
            try
            {
                Write(data, channels, fileName, info, detections ?? Array.Empty<NwbDetections>(),
                    morphologies ?? Array.Empty<NwbMorphology>(), progress, cancel, ref created);
            }
            catch when (created)
            {
                try { File.Delete(fileName); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                throw;
            }
        }

        internal static string IsoTime(DateTimeOffset t) => t.ToString("yyyy-MM-dd'T'HH:mm:ss.ffffffzzz", CultureInfo.InvariantCulture);

        /// <summary>A name usable as an HDF5 link: no '/', not empty.</summary>
        internal static string LinkName(string name, string fallback)
        {
            string s = (name ?? "").Trim().Replace('/', '_');
            return s.Length == 0 || s == "." ? fallback : s;
        }

        /// <summary>Marks a group or dataset as an NWB (or hdmf-common) type.</summary>
        internal static void Typed(long obj, string type, string ns = "core")
        {
            H5io.Attribute(obj, "namespace", ns);
            H5io.Attribute(obj, "neurodata_type", type);
            H5io.Attribute(obj, "object_id", Guid.NewGuid().ToString());
        }

        private static void Write(IBrainRawData data, int[] channels, string fileName, NwbInfo info,
            IReadOnlyList<NwbDetections> detections, IReadOnlyList<NwbMorphology> morphologies, IProgress<int>? progress,
            CancellationToken cancel, ref bool created)
        {
            int w = channels.Length;
            long frames = data.SamplesCnt;
            int blockFrames = Math.Max(1, BlockSamples / w);
            double offset = data.ToAnalog(0);
            double lsb = data.ToAnalog(1) - offset;
            if (lsb == 0 || double.IsNaN(lsb) || double.IsInfinity(lsb))
            {
                throw new InvalidDataException("The recording has no ADC scale.");
            }

            long file, raw = -1;
            lock (Hdf5.Sync)
            {
                file = H5F.create(fileName, H5F.ACC_TRUNC, H5P.DEFAULT, H5P.DEFAULT);
                if (file < 0) { throw new IOException($"Cannot create {fileName}"); }
                created = true;
                try
                {
                    WriteFile(file, (int)data.C, data.GUIG, channels, info);
                    var rowOf = channels.Select((ch, row) => (ch, row)).ToDictionary(x => x.ch, x => x.row);
                    NwbSpikes.Write(file, detections, rowOf, data.SamplingRate);
                    NwbAnalysis.Write(file, morphologies, data as ISimulationTruth, rowOf, data.SamplingRate);
                    raw = CreateSeries(file, data, w, frames, offset, lsb);
                }
                catch
                {
                    if (raw >= 0) { H5D.close(raw); }
                    H5F.close(file);
                    throw;
                }
            }

            try
            {
                var buffer = new ushort[(long)blockFrames * w];
                for (long t0 = 0; t0 < frames; t0 += blockFrames)
                {
                    cancel.ThrowIfCancellationRequested();
                    int n = (int)Math.Min(blockFrames, frames - t0);

                    // Read outside the HDF5 lock: a BRW source takes it for each of its reads.
                    Parallel.For(0, w, new ParallelOptions { CancellationToken = cancel }, s =>
                    {
                        ushort[] x = data.GetRaw(channels[s], (int)t0, n)
                            ?? throw new InvalidDataException($"Channel {channels[s]}: samples {t0}..{t0 + n} cannot be read.");
                        for (int i = 0; i < n; ++i)
                        {
                            buffer[(long)i * w + s] = x[i];
                        }
                    });

                    lock (Hdf5.Sync)
                    {
                        WriteBlock(raw, buffer, (ulong)t0, (ulong)n, (ulong)w);
                    }
                    progress?.Report((int)((t0 + n) * 100 / frames));
                }
            }
            finally
            {
                lock (Hdf5.Sync)
                {
                    H5D.close(raw);
                    H5F.close(file);
                }
            }
        }

        /// <summary>Everything but the samples: root, metadata, device, electrodes.</summary>
        /// <param name="cols">electrode columns: channel ch is at row ch / cols, column ch % cols</param>
        /// <param name="fallbackId">identifier when the user gave none, or null for a new one</param>
        /// <param name="notes">text for /general/notes, or null</param>
        /// <param name="stimulus">text for /general/stimulus (what was stimulated and how), or null</param>
        private static void WriteFile(long file, int cols, string? fallbackId, int[] channels, NwbInfo info,
            string? notes = null, string? stimulus = null)
        {
            string start = IsoTime(info.SessionStart);
            H5io.Attribute(file, "nwb_version", NwbVersion);
            Typed(file, "NWBFile");
            H5io.Text(file, "file_create_date", new[] { IsoTime(DateTimeOffset.Now) }, true);
            string identifier = !string.IsNullOrWhiteSpace(info.Identifier) ? info.Identifier.Trim()
                : !string.IsNullOrWhiteSpace(fallbackId) ? fallbackId : Guid.NewGuid().ToString();
            H5io.Text(file, "identifier", identifier);
            H5io.Text(file, "session_description", info.SessionDescription.Trim());
            H5io.Text(file, "session_start_time", start);
            H5io.Text(file, "timestamps_reference_time", start);

            foreach (string g in new[] { "acquisition", "analysis", "processing", "stimulus", "stimulus/presentation",
                "stimulus/templates", "general", "general/devices", "general/extracellular_ephys" })
            {
                H5io.Group(file, "/" + g);
            }

            long general = H5G.open(file, "/general", H5P.DEFAULT);
            try
            {
                string[] experimenters = info.Experimenter.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                if (experimenters.Length > 0) { H5io.Text(general, "experimenter", experimenters, true); }
                void Optional(string name, string value)
                {
                    if (!string.IsNullOrWhiteSpace(value)) { H5io.Text(general, name, value.Trim()); }
                }
                Optional("experiment_description", info.ExperimentDescription);
                Optional("institution", info.Institution);
                Optional("lab", info.Lab);
                Optional("session_id", info.SessionId);
                Optional("notes", notes ?? "");
                Optional("stimulus", stimulus ?? "");
            }
            finally
            {
                H5G.close(general);
            }

            string deviceName = LinkName(info.DeviceName, "array");
            string devicePath = "/general/devices/" + deviceName;
            long device = H5io.CreateGroup(file, devicePath);
            try
            {
                if (!string.IsNullOrWhiteSpace(info.DeviceDescription)) { H5io.Attribute(device, "description", info.DeviceDescription.Trim()); }
                if (!string.IsNullOrWhiteSpace(info.DeviceManufacturer)) { H5io.Attribute(device, "manufacturer", info.DeviceManufacturer.Trim()); }
                Typed(device, "Device");
            }
            finally
            {
                H5G.close(device);
            }

            // The group is named after the device, which it links to.
            string groupPath = "/general/extracellular_ephys/" + deviceName;
            string location = string.IsNullOrWhiteSpace(info.Location) ? "unknown" : info.Location.Trim();
            long group = H5io.CreateGroup(file, groupPath);
            try
            {
                H5io.Attribute(group, "description", string.IsNullOrWhiteSpace(info.GroupDescription) ? "electrodes" : info.GroupDescription.Trim());
                H5io.Attribute(group, "location", location);
                Typed(group, "ElectrodeGroup");
                H5io.Check(H5L.create_soft(devicePath, group, "device", H5P.DEFAULT, H5P.DEFAULT), "device link");
            }
            finally
            {
                H5G.close(group);
            }

            WriteElectrodes(file, cols, channels, groupPath, deviceName, location, info.PitchMicrometers);
        }

        private static void WriteElectrodes(long file, int c, int[] channels, string groupPath, string groupName,
            string location, double pitch)
        {
            int w = channels.Length;
            int[] rows = channels.Select(ch => ch / c).ToArray();
            int[] cols = channels.Select(ch => ch % c).ToArray();
            bool positions = pitch > 0 && double.IsFinite(pitch);
            var columns = new List<string> { "location", "group", "group_name", "label", "row", "col" };
            if (positions) { columns.InsertRange(3, new[] { "rel_x", "rel_y" }); }

            long table = H5io.CreateGroup(file, ElectrodesPath);
            try
            {
                H5io.Attribute(table, "colnames", columns.ToArray(), true);
                H5io.Attribute(table, "description", "metadata about extracellular electrodes");
                Typed(table, "DynamicTable", "hdmf-common");

                Ids(table, w);
                Column(H5io.Text(table, "location", Enumerable.Repeat(location, w).ToArray(), true, keepOpen: true),
                    "the location of channel within the subject e.g. brain region");
                Column(H5io.References(file, table, "group", Enumerable.Repeat(groupPath, w).ToArray()),
                    "a reference to the ElectrodeGroup this electrode is a part of");
                Column(H5io.Text(table, "group_name", Enumerable.Repeat(groupName, w).ToArray(), true, keepOpen: true),
                    "the name of the ElectrodeGroup this electrode is a part of");
                if (positions)
                {
                    Column(H5io.Numbers(table, "rel_x", H5T.NATIVE_DOUBLE, cols.Select(c => c * pitch).ToArray(), keepOpen: true),
                        "x position in the electrode group, µm: column × pitch");
                    Column(H5io.Numbers(table, "rel_y", H5T.NATIVE_DOUBLE, rows.Select(r => r * pitch).ToArray(), keepOpen: true),
                        "y position in the electrode group, µm: row × pitch");
                }
                Column(H5io.Text(table, "label", channels.Select((_, i) => $"r{rows[i]}c{cols[i]}").ToArray(), true, keepOpen: true),
                    "name of the electrode: row and column on the grid, from 0");
                Column(H5io.Numbers(table, "row", H5T.NATIVE_INT32, rows, keepOpen: true), "row on the grid, from 0");
                Column(H5io.Numbers(table, "col", H5T.NATIVE_INT32, cols, keepOpen: true), "column on the grid, from 0");
            }
            finally
            {
                H5G.close(table);
            }
        }

        /// <summary>The <c>id</c> column of a table: 0..n-1.</summary>
        internal static void Ids(long table, int n)
        {
            long id = H5io.Numbers(table, "id", H5T.NATIVE_INT64, Enumerable.Range(0, n).Select(i => (long)i).ToArray(), keepOpen: true);
            try { Typed(id, "ElementIdentifiers", "hdmf-common"); } finally { H5D.close(id); }
        }

        /// <summary>Makes an open dataset a VectorData column, and closes it.</summary>
        internal static void Column(long dset, string description)
        {
            try
            {
                H5io.Attribute(dset, "description", description);
                Typed(dset, "VectorData", "hdmf-common");
            }
            finally
            {
                H5D.close(dset);
            }
        }

        /// <summary>A DynamicTableRegion column: rows of the electrodes table.</summary>
        internal static void Region(long file, long loc, string name, long[] rows, string description)
        {
            long region = H5io.Numbers(loc, name, H5T.NATIVE_INT64, rows, keepOpen: true);
            try
            {
                H5io.Attribute(region, "description", description);
                Typed(region, "DynamicTableRegion", "hdmf-common");
                H5io.ReferenceAttribute(file, region, "table", ElectrodesPath);
            }
            finally
            {
                H5D.close(region);
            }
        }

        /// <summary>The ElectricalSeries with its (still empty) data; returns the data, open.</summary>
        private static long CreateSeries(long file, IBrainRawData data, int w, long frames, double offset, double lsb)
        {
            long series = H5io.CreateGroup(file, SeriesPath);
            try
            {
                H5io.Attribute(series, "comments", "no comments");
                H5io.Attribute(series, "description", "raw samples of the recording");
                Typed(series, "ElectricalSeries");

                long start = H5io.Numbers(series, "starting_time", H5T.NATIVE_DOUBLE, new[] { 0.0 }, scalar: true, keepOpen: true);
                try
                {
                    H5io.Attribute(start, "rate", data.SamplingRate);
                    H5io.Attribute(start, "unit", "seconds");
                }
                finally
                {
                    H5D.close(start);
                }

                Region(file, series, "electrodes", Enumerable.Range(0, w).Select(i => (long)i).ToArray(),
                    "the electrodes of the columns of data");

                long space = H5S.create_simple(2, new[] { (ulong)frames, (ulong)w }, null);
                long dcpl = H5P.create(H5P.DATASET_CREATE);
                long raw = -1;
                try
                {
                    H5io.Check(H5P.set_chunk(dcpl, 2, new[] { (ulong)Math.Min(frames, ChunkFrames), (ulong)Math.Min(w, ChunkChannels) }), "chunk");
                    raw = H5D.create(series, "data", H5T.NATIVE_USHORT, space, H5P.DEFAULT, dcpl, H5P.DEFAULT);
                    H5io.Check(raw, SeriesPath + "/data");
                    // volts = raw·conversion + offset
                    H5io.Attribute(raw, "conversion", lsb * 1e-6);
                    H5io.Attribute(raw, "offset", offset * 1e-6);
                    H5io.Attribute(raw, "resolution", Math.Abs(lsb) * 1e-6);
                    H5io.Attribute(raw, "unit", "volts");
                    // Not in NWB: the ADC range, for samples at its rails (clipped).
                    H5io.Attribute(raw, "bci_digital_min", (int)data.MinDigitValue);
                    H5io.Attribute(raw, "bci_digital_max", (int)data.MaxDigitValue);
                    H5io.Attribute(raw, "bci_adc_bits", (int)data.BitsADC);
                    return raw;
                }
                catch
                {
                    if (raw >= 0) { H5D.close(raw); }
                    throw;
                }
                finally
                {
                    H5P.close(dcpl);
                    H5S.close(space);
                }
            }
            finally
            {
                H5G.close(series);
            }
        }

        private static void WriteBlock(long dataset, ushort[] buffer, ulong t0, ulong n, ulong w)
        {
            long fileSpace = H5D.get_space(dataset);
            long memSpace = H5S.create_simple(1, new[] { n * w }, null);
            GCHandle handle = GCHandle.Alloc(buffer, GCHandleType.Pinned);
            try
            {
                H5io.Check(H5S.select_hyperslab(fileSpace, H5S.seloper_t.SET, new[] { t0, 0UL }, null, new[] { n, w }, null), "hyperslab");
                H5io.Check(H5D.write(dataset, H5T.NATIVE_USHORT, memSpace, fileSpace, H5P.DEFAULT, handle.AddrOfPinnedObject()), SeriesPath);
            }
            finally
            {
                handle.Free();
                H5S.close(memSpace);
                H5S.close(fileSpace);
            }
        }
    }
}
