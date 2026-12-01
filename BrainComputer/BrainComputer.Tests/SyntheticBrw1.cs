using System.Text;

namespace BrainComputer.Tests
{
    /// <summary>
    /// Writes a minimal binary "Level 1" BRW file with the layout seen in 3Brain demo files.
    /// </summary>
    internal static class SyntheticBrw1
    {
        public const double MinVolt = -4125.0;
        public const double MaxVolt = 4125.0;
        public const double Inversion = -1.0;

        public static ushort Sample(long t, int s) => (ushort)((t * 3 + s * 11) % 4096);

        /// <param name="chs">recorded channels, 1-based (Row, Col), in stream order</param>
        /// <param name="extraSysChannel">add the extra bytes found in some files between the map and the sampling rate</param>
        public static void Write(string path, int rows, int cols, (ushort Row, ushort Col)[] chs, int frames,
            int samplingRate = 7022, bool extraSysChannel = false, int trailer = 123)
        {
            using var ms = new MemoryStream();
            using var w = new BinaryWriter(ms);

            w.Write(Encoding.ASCII.GetBytes("BRAINWAVE Source Data File | --Level 1 BRW-file format--"));
            while (ms.Length < 390) { w.Write((byte)0); }

            // Electrode map
            w.Write(rows);
            for (int r = 0; r < rows; ++r)
            {
                w.Write(cols);
                for (int c = 0; c < cols; ++c) { w.Write((byte)1); }
            }

            w.Write(new byte[] { 0x02, 0x00, 0x00 });
            if (extraSysChannel)
            {
                w.Write(1);
                w.Write((ushort)1);
                w.Write((ushort)1);
            }
            w.Write(samplingRate);
            w.Write(chs.Length);
            foreach (var (row, col) in chs)
            {
                w.Write(row);
                w.Write(col);
            }

            const int bits = 12;
            w.Write((short)bits);
            w.Write(MinVolt);
            w.Write(MaxVolt);
            w.Write(Inversion * (MaxVolt - MinVolt) / (1 << bits));
            w.Write(Inversion * MinVolt);
            w.Write(Inversion);

            long dataStart = ms.Length;
            for (int t = 0; t < frames; ++t)
            {
                for (int s = 0; s < chs.Length; ++s) { w.Write(Sample(t, s)); }
            }
            long dataLength = ms.Length - dataStart;
            w.Write(new byte[trailer]);

            // Data length field in the fixed header area.
            ms.Position = 0xF7;
            w.Write((uint)dataLength);

            File.WriteAllBytes(path, ms.ToArray());
        }
    }
}
