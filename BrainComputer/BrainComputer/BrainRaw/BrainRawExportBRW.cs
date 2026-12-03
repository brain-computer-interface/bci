using System.Runtime.InteropServices;
using HDF.PInvoke;
using NeuroInterfaces;

namespace BrainComputer.BrainRaw
{
    /// <summary>
    /// Writes a recording as BRW 3.x (HDF5, Version 101): <c>/3BData/Raw</c> holds frames of the
    /// recorded channels listed in <c>/3BRecInfo/3BMeaStreams/Raw/Chs</c>. Raw samples are written
    /// unchanged, with MinVolt, MaxVolt, BitDepth and SignalInversion chosen so that
    /// µV = SignalInversion·MinVolt + raw·SignalInversion·(MaxVolt−MinVolt)/2^BitDepth gives the
    /// recording's own values: opened again, the file reads as the recording did.
    /// </summary>
    internal static class BrainRawExportBRW
    {
        /// <summary>Samples written per HDF5 call (frames × channels).</summary>
        private const int BlockSamples = 1 << 20;

        /// <summary>
        /// Write <paramref name="data"/> to <paramref name="fileName"/>, replacing the file.
        /// A file it has created is deleted if writing fails or is cancelled.
        /// </summary>
        /// <param name="data">recording; channels whose samples it cannot give are not written</param>
        /// <param name="fileName">target</param>
        /// <param name="progress">0..100, or null</param>
        /// <param name="cancel">cancellation: throws <see cref="OperationCanceledException"/></param>
        /// <exception cref="InvalidDataException">the recording is empty or its samples cannot be read</exception>
        public static void Export(IBrainRawData data, string fileName, IProgress<int>? progress, CancellationToken cancel)
        {
            if (data.R == 0 || data.C == 0 || data.SamplesCnt == 0)
            {
                throw new InvalidDataException("The recording is empty.");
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
                Write(data, channels, fileName, progress, cancel, ref created);
            }
            catch when (created)
            {
                try { File.Delete(fileName); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                throw;
            }
        }

        /// <summary>
        /// BRW 3.x scale for the recording: the values of raw 0 and 1 give offset and step.
        /// </summary>
        internal static (double MinVolt, double MaxVolt, byte BitDepth, double SignalInversion) Scale(IBrainRawData data)
        {
            double offset = data.ToAnalog(0);
            double lsb = data.ToAnalog(1) - offset;
            if (lsb == 0 || double.IsNaN(lsb) || double.IsInfinity(lsb))
            {
                throw new InvalidDataException("The recording has no ADC scale.");
            }
            byte bits = data.BitsADC is >= 1 and <= 16 && data.MaxDigitValue < (1 << data.BitsADC) ? data.BitsADC : (byte)16;
            double inversion = lsb < 0 ? -1 : 1;
            double minVolt = inversion * offset;
            return (minVolt, minVolt + Math.Abs(lsb) * (1 << bits), bits, inversion);
        }

        private static void Write(IBrainRawData data, int[] channels, string fileName, IProgress<int>? progress, CancellationToken cancel,
            ref bool created)
        {
            int w = channels.Length;
            long frames = data.SamplesCnt;
            var (minVolt, maxVolt, bits, inversion) = Scale(data);
            int blockFrames = Math.Max(1, BlockSamples / w);

            long file, raw;
            lock (Hdf5.Sync)
            {
                file = H5F.create(fileName, H5F.ACC_TRUNC, H5P.DEFAULT, H5P.DEFAULT);
                if (file < 0) { throw new IOException($"Cannot create {fileName}"); }
                created = true;
                raw = -1;
                try
                {
                    WriteAttribute(file, "Version", H5T.NATIVE_INT32, new[] { 101 });
                    foreach (var g in new[] { "/3BRecInfo", "/3BRecInfo/3BRecVars", "/3BRecInfo/3BMeaChip",
                        "/3BRecInfo/3BMeaStreams", "/3BRecInfo/3BMeaStreams/Raw", "/3BData" })
                    {
                        Check(H5G.close(H5G.create(file, g, H5P.DEFAULT, H5P.DEFAULT, H5P.DEFAULT)), g);
                    }
                    const string vars = "/3BRecInfo/3BRecVars/";
                    WriteArray(file, vars + "MinVolt", H5T.NATIVE_DOUBLE, new[] { minVolt });
                    WriteArray(file, vars + "MaxVolt", H5T.NATIVE_DOUBLE, new[] { maxVolt });
                    WriteArray(file, vars + "BitDepth", H5T.NATIVE_UINT8, new[] { bits });
                    WriteArray(file, vars + "SignalInversion", H5T.NATIVE_DOUBLE, new[] { inversion });
                    WriteArray(file, vars + "SamplingRate", H5T.NATIVE_DOUBLE, new[] { data.SamplingRate });
                    WriteArray(file, vars + "NRecFrames", H5T.NATIVE_INT64, new[] { frames });
                    WriteArray(file, "/3BRecInfo/3BMeaChip/NRows", H5T.NATIVE_UINT32, new[] { data.R });
                    WriteArray(file, "/3BRecInfo/3BMeaChip/NCols", H5T.NATIVE_UINT32, new[] { data.C });
                    WriteChannels(file, "/3BRecInfo/3BMeaStreams/Raw/Chs",
                        channels.Select(ch => ((short)(ch / data.C + 1), (short)(ch % data.C + 1))).ToArray());

                    long space = H5S.create_simple(1, new[] { (ulong)(frames * w) }, null);
                    raw = H5D.create(file, "/3BData/Raw", H5T.NATIVE_USHORT, space, H5P.DEFAULT, H5P.DEFAULT, H5P.DEFAULT);
                    H5S.close(space);
                    Check(raw, "/3BData/Raw");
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
                        WriteBlock(raw, buffer, (ulong)(t0 * w), (ulong)((long)n * w));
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

        private static void WriteBlock(long dataset, ushort[] buffer, ulong start, ulong count)
        {
            long fileSpace = H5D.get_space(dataset);
            long memSpace = H5S.create_simple(1, new[] { count }, null);
            GCHandle handle = GCHandle.Alloc(buffer, GCHandleType.Pinned);
            try
            {
                Check(H5S.select_hyperslab(fileSpace, H5S.seloper_t.SET, new[] { start }, null, new[] { count }, null), "hyperslab");
                Check(H5D.write(dataset, H5T.NATIVE_USHORT, memSpace, fileSpace, H5P.DEFAULT, handle.AddrOfPinnedObject()), "/3BData/Raw");
            }
            finally
            {
                handle.Free();
                H5S.close(memSpace);
                H5S.close(fileSpace);
            }
        }

        private static void WriteArray<T>(long file, string name, long type, T[] values) where T : struct
        {
            long space = H5S.create_simple(1, new[] { (ulong)values.Length }, null);
            long dset = H5D.create(file, name, type, space, H5P.DEFAULT, H5P.DEFAULT, H5P.DEFAULT);
            GCHandle handle = GCHandle.Alloc(values, GCHandleType.Pinned);
            try
            {
                Check(dset, name);
                Check(H5D.write(dset, type, H5S.ALL, H5S.ALL, H5P.DEFAULT, handle.AddrOfPinnedObject()), name);
            }
            finally
            {
                handle.Free();
                if (dset >= 0) { H5D.close(dset); }
                H5S.close(space);
            }
        }

        private static void WriteAttribute<T>(long obj, string name, long type, T[] values) where T : struct
        {
            long space = H5S.create_simple(1, new[] { (ulong)values.Length }, null);
            long attr = H5A.create(obj, name, type, space, H5P.DEFAULT, H5P.DEFAULT);
            GCHandle handle = GCHandle.Alloc(values, GCHandleType.Pinned);
            try
            {
                Check(attr, name);
                Check(H5A.write(attr, type, handle.AddrOfPinnedObject()), name);
            }
            finally
            {
                handle.Free();
                if (attr >= 0) { H5A.close(attr); }
                H5S.close(space);
            }
        }

        /// <summary>Chs: compound (int16 Row, int16 Col), 1-based.</summary>
        private static void WriteChannels(long file, string name, (short Row, short Col)[] chs)
        {
            short[] pairs = chs.SelectMany(ch => new[] { ch.Row, ch.Col }).ToArray();
            long type = H5T.create(H5T.class_t.COMPOUND, new IntPtr(4));
            H5T.insert(type, "Row", new IntPtr(0), H5T.NATIVE_SHORT);
            H5T.insert(type, "Col", new IntPtr(2), H5T.NATIVE_SHORT);
            long space = H5S.create_simple(1, new[] { (ulong)chs.Length }, null);
            long dset = H5D.create(file, name, type, space, H5P.DEFAULT, H5P.DEFAULT, H5P.DEFAULT);
            GCHandle handle = GCHandle.Alloc(pairs, GCHandleType.Pinned);
            try
            {
                Check(dset, name);
                Check(H5D.write(dset, type, H5S.ALL, H5S.ALL, H5P.DEFAULT, handle.AddrOfPinnedObject()), name);
            }
            finally
            {
                handle.Free();
                if (dset >= 0) { H5D.close(dset); }
                H5S.close(space);
                H5T.close(type);
            }
        }

        private static void Check(long result, string what)
        {
            if (result < 0) { throw new IOException($"HDF5 write failed: {what}"); }
        }
    }

    /// <summary>
    /// The HDF5 library may be built without thread safety: every HDF5 call of the application
    /// is made under this lock.
    /// </summary>
    internal static class Hdf5
    {
        public static readonly object Sync = new();
    }
}
