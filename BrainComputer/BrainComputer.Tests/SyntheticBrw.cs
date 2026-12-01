using System.Runtime.InteropServices;
using HDF.PInvoke;

namespace BrainComputer.Tests
{
    /// <summary>
    /// Writes a minimal 3Brain-like BRW (HDF5) file for tests.
    /// </summary>
    internal static class SyntheticBrw
    {
        public const double MinVolt = -4125.0;
        public const double MaxVolt = 4125.0;
        public const double SamplingRate = 17855.5;

        /// <summary>Raw value of channel <paramref name="ch"/> at frame <paramref name="t"/>.</summary>
        public static ushort Sample(long t, int ch, int bitDepth) =>
            (ushort)((t * 7 + ch * 13) % (1 << bitDepth));

        /// <param name="chs">recorded channels as 1-based (Row, Col); null = whole chip, no Chs dataset</param>
        /// <param name="signalInversion">SignalInversion value; null = dataset not written</param>
        public static void Write(string path, uint rows, uint cols, uint frames,
            byte bitDepth = 12, int trailingSamples = 0, bool writeBitDepth = true,
            (short Row, short Col)[]? chs = null, double? signalInversion = null)
        {
            int sz = chs?.Length ?? (int)(rows * cols);
            ushort[] raw = new ushort[(long)frames * sz + trailingSamples];
            for (long t = 0; t < frames; ++t)
            {
                for (int ch = 0; ch < sz; ++ch)
                {
                    raw[t * sz + ch] = Sample(t, ch, bitDepth);
                }
            }

            long file = H5F.create(path, H5F.ACC_TRUNC, H5P.DEFAULT, H5P.DEFAULT);
            Assert.True(file >= 0, "H5F.create failed");
            try
            {
                foreach (var g in new[] { "/3BRecInfo", "/3BRecInfo/3BRecVars", "/3BRecInfo/3BMeaChip", "/3BData",
                    "/3BRecInfo/3BMeaStreams", "/3BRecInfo/3BMeaStreams/Raw" })
                {
                    H5G.close(H5G.create(file, g, H5P.DEFAULT, H5P.DEFAULT, H5P.DEFAULT));
                }

                if (chs != null)
                {
                    WriteChannels(file, "/3BRecInfo/3BMeaStreams/Raw/Chs", chs);
                }
                if (signalInversion.HasValue)
                {
                    WriteArray(file, "/3BRecInfo/3BRecVars/SignalInversion", H5T.NATIVE_DOUBLE, new[] { signalInversion.Value });
                }

                WriteArray(file, "/3BRecInfo/3BRecVars/MaxVolt", H5T.NATIVE_DOUBLE, new[] { MaxVolt });
                WriteArray(file, "/3BRecInfo/3BRecVars/MinVolt", H5T.NATIVE_DOUBLE, new[] { MinVolt });
                WriteArray(file, "/3BRecInfo/3BRecVars/SamplingRate", H5T.NATIVE_DOUBLE, new[] { SamplingRate });
                if (writeBitDepth)
                {
                    WriteArray(file, "/3BRecInfo/3BRecVars/BitDepth", H5T.NATIVE_UINT8, new[] { bitDepth });
                }
                WriteArray(file, "/3BRecInfo/3BMeaChip/NRows", H5T.NATIVE_UINT32, new[] { rows });
                WriteArray(file, "/3BRecInfo/3BMeaChip/NCols", H5T.NATIVE_UINT32, new[] { cols });
                WriteArray(file, "/3BData/Raw", H5T.NATIVE_USHORT, raw);
            }
            finally
            {
                H5F.close(file);
            }
        }

        private static void WriteChannels(long file, string name, (short Row, short Col)[] chs)
        {
            short[] pairs = chs.SelectMany(ch => new[] { ch.Row, ch.Col }).ToArray();
            long type = H5T.create(H5T.class_t.COMPOUND, new IntPtr(4));
            H5T.insert(type, "Row", new IntPtr(0), H5T.NATIVE_SHORT);
            H5T.insert(type, "Col", new IntPtr(2), H5T.NATIVE_SHORT);
            long space = H5S.create_simple(1, new ulong[] { (ulong)chs.Length }, null);
            long dset = H5D.create(file, name, type, space, H5P.DEFAULT, H5P.DEFAULT, H5P.DEFAULT);
            GCHandle handle = GCHandle.Alloc(pairs, GCHandleType.Pinned);
            try
            {
                Assert.True(dset >= 0, $"H5D.create failed: {name}");
                Assert.True(H5D.write(dset, type, H5S.ALL, H5S.ALL, H5P.DEFAULT, handle.AddrOfPinnedObject()) >= 0,
                    $"H5D.write failed: {name}");
            }
            finally
            {
                handle.Free();
                H5D.close(dset);
                H5S.close(space);
                H5T.close(type);
            }
        }

        private static void WriteArray<T>(long file, string name, long type, T[] data) where T : struct
        {
            long space = H5S.create_simple(1, new ulong[] { (ulong)data.Length }, null);
            long dset = H5D.create(file, name, type, space, H5P.DEFAULT, H5P.DEFAULT, H5P.DEFAULT);
            GCHandle handle = GCHandle.Alloc(data, GCHandleType.Pinned);
            try
            {
                Assert.True(dset >= 0, $"H5D.create failed: {name}");
                Assert.True(H5D.write(dset, type, H5S.ALL, H5S.ALL, H5P.DEFAULT, handle.AddrOfPinnedObject()) >= 0,
                    $"H5D.write failed: {name}");
            }
            finally
            {
                handle.Free();
                H5D.close(dset);
                H5S.close(space);
            }
        }
    }
}
