using ControlsUI;

namespace BrainComputer.Tests
{
    public class BurstsTests
    {
        private const double Fs = 10000; // 10 ms bin = 100 samples

        /// <summary>
        /// 100 electrodes: sparse background spikes plus a wave at 1 s that starts at electrode 0
        /// and reaches electrode k after k samples (1 electrode per 0.1 ms).
        /// </summary>
        private static (int[] Channels, long[] Peaks) Recording()
        {
            var chs = new List<int>();
            var peaks = new List<long>();
            for (int ch = 0; ch < 100; ++ch)
            {
                // Background: one spike per electrode, spread over 0..3 s.
                chs.Add(ch);
                peaks.Add(ch * 300 + 7);
                // The wave.
                chs.Add(ch);
                peaks.Add(10000 + ch);
            }
            return (chs.ToArray(), peaks.ToArray());
        }

        [Fact]
        public void Detect_FindsTheWave_NotTheBackground()
        {
            var (chs, peaks) = Recording();

            var bursts = Bursts.Detect(chs, peaks, channelCount: 100, totalSamples: 30000, Fs, minPercent: 20);

            Burst b = Assert.Single(bursts);
            Assert.True(b.Start <= 10000 && b.End > 10099, $"{b.Start}..{b.End}");
            Assert.Equal(100, b.Channels);
        }

        [Fact]
        public void Detect_ExtendsStartWhileActivityIsAboveHalfThreshold()
        {
            // 10 electrodes per bin: bins 0..1 have 10 (below 15), bin 2 has 30.
            var chs = new List<int>();
            var peaks = new List<long>();
            for (int ch = 0; ch < 10; ++ch) { chs.Add(ch); peaks.Add(10); }
            for (int ch = 10; ch < 20; ++ch) { chs.Add(ch); peaks.Add(110); }
            for (int ch = 20; ch < 50; ++ch) { chs.Add(ch); peaks.Add(210); }

            var bursts = Bursts.Detect(chs.ToArray(), peaks.ToArray(), channelCount: 100, totalSamples: 1000, Fs, minPercent: 15);

            Burst b = Assert.Single(bursts);
            Assert.Equal(0, b.Start);
            Assert.Equal(300, b.End);
            Assert.Equal(50, b.Spikes);
        }

        [Fact]
        public void Detect_SeparateBursts()
        {
            var chs = new List<int>();
            var peaks = new List<long>();
            foreach (long t in new long[] { 1000, 5000 })
            {
                for (int ch = 0; ch < 50; ++ch) { chs.Add(ch); peaks.Add(t + ch); }
            }

            var bursts = Bursts.Detect(chs.ToArray(), peaks.ToArray(), channelCount: 100, totalSamples: 10000, Fs, minPercent: 20);

            Assert.Equal(2, bursts.Count);
            Assert.True(bursts[0].End <= bursts[1].Start);
        }

        [Fact]
        public void Detect_NoSpikes_ReturnsEmpty()
        {
            Assert.Empty(Bursts.Detect(Array.Empty<int>(), Array.Empty<long>(), 100, 1000, Fs, 10));
        }

        [Fact]
        public void Latency_IsFirstSpikeAfterEarliest()
        {
            var (chs, peaks) = Recording();

            double[,] map = Bursts.Latency(chs, peaks, rows: 10, cols: 10, start: 10000, end: 10300, Fs);

            Assert.Equal(0, map[0, 0], 9);
            Assert.Equal(0.1, map[0, 1], 9);   // electrode 1: 1 sample = 0.1 ms
            Assert.Equal(9.9, map[9, 9], 9);   // electrode 99
        }

        [Fact]
        public void Latency_ElectrodeWithoutSpikesIsNaN()
        {
            double[,] map = Bursts.Latency(new[] { 0 }, new long[] { 50 }, rows: 1, cols: 2, start: 0, end: 100, Fs);
            Assert.Equal(0, map[0, 0]);
            Assert.True(double.IsNaN(map[0, 1]));
        }
    }
}
