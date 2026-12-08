using CultureTraining;
using DeviceSimulator;
using NeuroInterfaces;
using SpikeDetectorRMS;
using Xunit.Abstractions;

namespace BrainComputer.Tests
{
    /// <summary>A closed loop live: spikes found in the stream, pulses given through it.</summary>
    public class ClosedLoopStreamTests(ITestOutputHelper output)
    {
        private static readonly CultureSettings Culture = new()
        {
            Rows = 12, Cols = 12, Neurons = 60, SynapsesPerNeuron = 20, BackgroundHz = 5, VelocityElectrodesPerMs = 10, Seed = 5,
        };

        private static readonly SimulatorSettings Signal = new() { DurationS = 20, SpikeAmplitudeUv = 150, LfpAmplitudeUv = 0 };

        private static RmsSettings Rms(double fs) => RmsSettings.FromUserUnits(5, windowMs: 3, blockWindows: 100, prePostRatio: 0.5, fs,
            filter: SignalFilters.FilterSpec.HighPass(100));

        private static (CultureStream Stream, StreamLoop Loop) Open(CultureNetwork culture, double seconds, double blankMs = StreamLoop.DefaultBlankMs, bool keep = true)
        {
            var stream = new CultureStream(Signal with { DurationS = seconds }, culture, speed: 0, chunkMs: 1, keep: keep);
            return (stream, new StreamLoop(stream, new OnlineRmsDetector(Rms(stream.Format.SamplingRate), stream.Format), blankMs));
        }

        /// <summary>The electrode nearest a neuron of the culture's lowest layer.</summary>
        private static int NearNeuron(CultureNetwork culture)
        {
            int i = Enumerable.Range(0, culture.NeuronCount).First(n => culture.LayerOf(n) == 0);
            int row = Math.Clamp((int)Math.Round(culture.Row[i]), 0, culture.Rows - 1);
            int col = Math.Clamp((int)Math.Round(culture.Col[i]), 0, culture.Cols - 1);
            return row * culture.Cols + col;
        }

        [Fact]
        public void CultureStream_PulsesReachTheCulture_WithTheirArtifact()
        {
            var culture = new CultureNetwork(Culture);
            var fired = new List<long>();
            culture.NeuronFired = (_, t) => fired.Add(t);
            int ch = NearNeuron(culture);
            using var stream = new CultureStream(Signal with { DurationS = 3 }, culture, speed: 0, chunkMs: 1);
            double fs = stream.Format.SamplingRate;
            var chunk = Enumerable.Range(0, stream.Format.Channels).Select(_ => new ushort[stream.ChunkSamples]).ToArray();
            var pulseMs = new List<long>();
            while (stream.Read(chunk, CancellationToken.None) > 0)
            {
                if (stream.Position % (long)(0.1 * fs) == 0 && stream.Position < stream.Length - fs / 10)
                {
                    long at = stream.Stimulate(new[] { ch });
                    // Not in the past, and not long after the samples given out.
                    Assert.InRange(at, stream.Position, stream.Position + (CultureStream.LeadMs + 1) * fs / 1000);
                    pulseMs.Add(stream.StartMs + (long)(at * 1000 / fs));
                }
            }
            Assert.Equal(pulseMs.Count, stream.Pulses.Count);
            Assert.All(stream.Pulses, p => Assert.Equal(new[] { ch }, p.Channels));

            // The culture answers the pulses.
            int after = pulseMs.Sum(p => fired.Count(t => t >= p && t < p + 10));
            int before = pulseMs.Sum(p => fired.Count(t => t >= p - 10 && t < p));
            output.WriteLine($"{pulseMs.Count} pulses on {ch}: {after} spikes in the 10 ms after them, {before} in the 10 ms before");
            // At least one more spike for every pulse.
            Assert.True(after >= before + pulseMs.Count, $"{after} after, {before} before");

            // Each pulse shows on its electrode, not on one far from it.
            SimulatedRecording rec = stream.Recording();
            int far = ch < 72 ? 143 : 0;
            foreach (StreamPulse p in stream.Pulses)
            {
                double[] here = rec.GetValue(ch, (int)p.Sample, 8)!;
                double[] there = rec.GetValue(far, (int)p.Sample, 8)!;
                Assert.True(here.Min() < -400 && here.Max() > 400, $"artifact {here.Min():0}..{here.Max():0} µV");
                Assert.True(there.Max(Math.Abs) < 400);
            }
        }

        [Fact]
        public void StreamLoop_SeesTheCulturesSpikes_SoonAfterTheyHappen()
        {
            (CultureStream stream, StreamLoop loop) = Open(new CultureNetwork(Culture), 5);
            using (loop)
            {
                Assert.Equal(stream.StartMs, loop.TimeMs);
                Assert.Equal((Culture.Rows, Culture.Cols), (loop.Rows, loop.Cols));
                var seen = new List<(ElectrodeSpike Spike, long Now)>();
                while (loop.TimeMs - loop.StartMs < 4900)
                {
                    foreach (ElectrodeSpike s in loop.Advance(1)) { seen.Add((s, loop.TimeMs)); }
                }

                double fs = stream.Format.SamplingRate;
                SimulatedRecording rec = stream.Recording();
                var found = seen.Select(x => (x.Spike.Channel, x.Spike.TimeMs)).ToHashSet();
                var truth = rec.Truth.Channels.Zip(rec.Truth.Peaks)
                    .Select(x => (Ch: x.First, Ms: stream.StartMs + (long)Math.Floor(x.Second * 1000 / fs)))
                    .Where(x => x.Ms - stream.StartMs is > 100 and < 4890).ToArray();
                int matched = truth.Count(x => found.Contains((x.Ch, x.Ms)) || found.Contains((x.Ch, x.Ms - 1)) || found.Contains((x.Ch, x.Ms + 1)));
                double recall = (double)matched / truth.Length;
                output.WriteLine($"{truth.Length} true spikes, {seen.Count} seen: recall {recall:P1}; {loop.Description}");
                Assert.True(recall > 0.85, $"recall {recall:P1}");

                // Seen no sooner than they happen, and no later than the chunk and the detector's delay.
                double most = 1 + loop.Detector.DelaySamples * 1000 / fs;
                Assert.All(seen, x => Assert.InRange(x.Now - x.Spike.TimeMs, 0, (long)Math.Ceiling(most) + 1));
                Assert.InRange(loop.MaxLatencyMs, 0, most + 0.01);
                Assert.Equal(seen.Count, loop.SpikesFound);
            }
        }

        [Fact]
        public void StreamLoop_DropsThePulsesArtifacts()
        {
            (int Near, int Blanked, long Pulses) Run(double blankMs)
            {
                var culture = new CultureNetwork(Culture);
                int ch = NearNeuron(culture);
                (CultureStream stream, StreamLoop loop) = Open(culture, 3, blankMs);
                using (loop)
                {
                    var seen = new List<ElectrodeSpike>();
                    while (loop.TimeMs - loop.StartMs < 2900)
                    {
                        if ((loop.TimeMs - loop.StartMs) % 50 == 0 && loop.TimeMs - loop.StartMs >= 200) { loop.Stimulate(new[] { ch }); }
                        seen.AddRange(loop.Advance(1));
                    }
                    double fs = stream.Format.SamplingRate;
                    long[] pulses = stream.Pulses.Select(p => stream.StartMs + (long)(p.Sample * 1000 / fs)).Where(p => p - stream.StartMs < 2880).ToArray();
                    int near = pulses.Count(p => seen.Any(s => s.Channel == ch && s.TimeMs >= p && s.TimeMs < p + 2));
                    // Delivered a moment after it was asked for: the culture runs that far ahead of the samples.
                    Assert.InRange(loop.MeanPulseDelayMs, 0, CultureStream.LeadMs + 1);
                    return (near, (int)loop.SpikesBlanked, pulses.Length);
                }
            }
            var open = Run(0);
            var blanked = Run(StreamLoop.DefaultBlankMs);
            output.WriteLine($"{open.Pulses} pulses: without blanking {open.Near} detected at a pulse; with it {blanked.Near}, {blanked.Blanked} dropped");
            Assert.True(open.Near >= 0.9 * open.Pulses, $"{open.Near} of {open.Pulses} artifacts detected");
            Assert.Equal(0, blanked.Near);
            Assert.True(blanked.Blanked >= 0.9 * blanked.Pulses);
        }

        [Fact]
        public void Pong_PlaysThroughTheSignal_AndItsRewardReachesTheCulture()
        {
            var net = new CultureNetwork(Culture with { Neurons = 200, Plasticity = PlasticityRule.RewardedStdp });
            double before = net.MeanExcitatoryWeight;
            // An hour: far more than a kept recording may be.
            (CultureStream stream, StreamLoop loop) = Open(net, 3600, keep: false);
            using (loop)
            {
                var log = new PongLog(loop) { SpikeSource = () => loop.Description };
                var game = new PongGame(log, PongSettings.For(Culture.Rows, Culture.Cols), PongCondition.Feedback);
                log.Attach(game);
                game.Play(15000);

                PongResult r = game.Result;
                output.WriteLine($"{r.HitTimes.Count} hits, {r.Rallies.Count} misses, {log.SpikeCount} spikes, {r.Pulses} pulses; {loop.Description}");
                Assert.True(r.HitTimes.Count + r.Rallies.Count > 0);
                Assert.Equal(r.Pulses, stream.Pulses.Sum(p => p.Channels.Length));
                Assert.True(log.SpikeCount > 0);
                Assert.NotEqual(before, net.MeanExcitatoryWeight);
                Assert.Contains("online", log.ToNwb(PongSettings.For(Culture.Rows, Culture.Cols), PongCondition.Feedback, null).SpikesDescription);
                Assert.Throws<InvalidOperationException>(() => stream.Recording());
            }
        }

        /// <summary>A device that streams silence and cannot stimulate.</summary>
        private sealed class Quiet(long length) : IBrainStream
        {
            public StreamFormat Format { get; } = new(8, 8, 20000, 12, 0, 4095, -4125, 4125);
            public int ChunkSamples => 20;
            public long Position { get; private set; }

            public int Read(ushort[][] chunk, CancellationToken cancel)
            {
                int n = (int)Math.Min(ChunkSamples, length - Position);
                foreach (ushort[] c in chunk) { Array.Fill(c, (ushort)2048, 0, Math.Max(0, n)); }
                Position += Math.Max(0, n);
                return Math.Max(0, n);
            }

            public IBrainRawData Recorded() => throw new NotSupportedException();
            public void Dispose() { }
        }

        [Fact]
        public void StreamLoop_OnADeviceThatDoesNotStimulate_SaysSo()
        {
            var quiet = new Quiet(20 * 50);
            using var loop = new StreamLoop(quiet, new OnlineRmsDetector(Rms(20000), quiet.Format));
            Assert.Empty(loop.Advance(10));
            Assert.Equal(10, loop.TimeMs);
            Assert.Null(loop.Source);
            loop.Stimulate(Array.Empty<int>());
            Assert.Throws<NotSupportedException>(() => loop.Stimulate(new[] { 3 }));
            Assert.Throws<EndOfStreamException>(() => loop.Advance(100));
        }
    }
}
