using ControlsUI;
using DeviceSimulator;
using SpikeDetectorRMS;

namespace BrainComputer.Tests
{
    public class SpikeComparisonTests
    {
        [Fact]
        public void Compare_CountsFoundMissedAndFalse()
        {
            int[] tc = { 0, 0, 0, 1 };
            long[] tp = { 100, 200, 300, 100 };
            // 0: 102 finds 100, 260 finds nothing, 300 finds 300; 1: 150 finds nothing; 2: false only.
            int[] dc = { 0, 0, 0, 1, 2 };
            long[] dp = { 102, 260, 300, 150, 500 };

            var r = SpikeComparison.Compare(tc, tp, dc, dp, tolerance: 5);

            Assert.Equal(4, r.Truth);
            Assert.Equal(5, r.Detected);
            Assert.Equal(2, r.Found);
            Assert.Equal(2, r.Missed);
            Assert.Equal(3, r.False);
            Assert.Equal(0.5, r.Recall);
            Assert.Equal(0.4, r.Precision);
            Assert.Equal(2.0 * 2 / 9, r.F1, 12);
            Assert.Equal(1, r.MeanOffset);
            Assert.Equal(1, r.MeanAbsOffset);
            Assert.Equal(new[] { 0, 1, 2 }, r.Channels.Select(c => c.Ch));
            Assert.Equal(new SpikeComparison.Channel(2, 0, 0, 1), r.Channels[2]);
        }

        [Fact]
        public void Compare_EachDetectionFindsOneSpike()
        {
            // Two true spikes 4 samples apart, one detection between them: one found, one missed.
            var r = SpikeComparison.Compare(new[] { 0, 0 }, new long[] { 100, 104 }, new[] { 0 }, new long[] { 102 }, 5);
            Assert.Equal(1, r.Found);
            Assert.Equal(1, r.Missed);
            Assert.Equal(0, r.False);
        }

        [Fact]
        public void Compare_FindsTheMostPairs()
        {
            // Pairing 104 with 101 would leave 98 alone: 98–101 and 104–106 find both.
            var r = SpikeComparison.Compare(new[] { 0, 0 }, new long[] { 101, 106 }, new[] { 0, 0 }, new long[] { 98, 104 }, 3);
            Assert.Equal(2, r.Found);
        }

        [Fact]
        public void Compare_OnlyTheProcessedChannels()
        {
            var r = SpikeComparison.Compare(new[] { 0, 1 }, new long[] { 10, 10 }, new[] { 0 }, new long[] { 10 }, 0, only: new[] { 0 });
            Assert.Equal(1, r.Truth);
            Assert.Equal(1, r.Recall);
        }

        [Fact]
        public void Compare_Nothing_IsNaN()
        {
            var r = SpikeComparison.Compare(Array.Empty<int>(), Array.Empty<long>(), Array.Empty<int>(), Array.Empty<long>(), 5);
            Assert.True(double.IsNaN(r.Recall));
            Assert.True(double.IsNaN(r.Precision));
            Assert.True(double.IsNaN(r.MeanOffset));
            Assert.Contains("Recall: -", r.Report(20000, 4));
        }

        [Fact]
        public void Report_ListsTheWorstChannelsFirst()
        {
            var r = SpikeComparison.Compare(new[] { 0, 5, 5 }, new long[] { 10, 10, 50 }, new[] { 0 }, new long[] { 10 }, 0);
            string[] lines = r.Report(20000, 4).Split(Environment.NewLine);
            int header = Array.FindIndex(lines, l => l.StartsWith("Channel   "));
            Assert.StartsWith("      5    1   1", lines[header + 1]);
            Assert.StartsWith("      0    0   0", lines[header + 2]);
        }

        [Fact]
        public void Simulator_RmsDetector_ComparedWithGroundTruth()
        {
            var s = new SimulatorSettings { Rows = 2, Cols = 2, DurationS = 10, UnitsPerChannel = 1, SpikeAmplitudeUv = 150, LfpAmplitudeUv = 0 };
            SimulatedRecording rec = SpikeSimulator.Record(s, null, CancellationToken.None);
            var settings = RmsSettings.FromUserUnits(6, windowMs: 3, blockWindows: 100, prePostRatio: 0.5, s.SamplingRate);
            RmsResult found = SpikeDetectorRMS.SpikeDetectorRMS.Detect(rec, settings, null, null, CancellationToken.None);

            var r = SpikeComparison.Compare(rec.Truth.Channels, rec.Truth.Peaks, found.ChannelIdx, found.PeakTimes, 10, found.Channels);

            Assert.Equal(rec.Truth.Count, r.Truth);
            Assert.True(r.Recall >= 0.95, r.Report(s.SamplingRate, s.Cols));
            Assert.True(r.Precision >= 0.95, r.Report(s.SamplingRate, s.Cols));
        }
    }
}
