using System.Numerics;
using SignalFilters;

namespace BrainComputer.Tests
{
    public class SignalFiltersTests
    {
        private const double Fs = 20000;

        public static IEnumerable<object[]> IirSpecs()
        {
            foreach (FilterFamily family in new[] { FilterFamily.Butterworth, FilterFamily.Bessel })
            {
                foreach (int order in new[] { 1, 2, 3, 4, 8 })
                {
                    yield return new object[] { FilterSpec.HighPass(100, family, order) };
                    yield return new object[] { FilterSpec.LowPass(3000, family, order) };
                    yield return new object[] { FilterSpec.BandPass(300, 3000, family, order) };
                }
            }
        }

        [Fact]
        public void ButterworthHighPass2_MatchesTheBilinearFormula()
        {
            foreach (double fc in new[] { 100.0, 300.0, 1234.5 })
            {
                SignalFilter f = FilterSpec.HighPass(fc).Design(Fs);
                Biquad s = Assert.Single(f.Sections);
                double k = Math.Tan(Math.PI * fc / Fs);
                double norm = 1 / (1 + Math.Sqrt(2) * k + k * k);
                Assert.Equal(norm, s.B0, 12);
                Assert.Equal(-2 * norm, s.B1, 12);
                Assert.Equal(norm, s.B2, 12);
                Assert.Equal(2 * (k * k - 1) * norm, s.A1, 12);
                Assert.Equal((1 - Math.Sqrt(2) * k + k * k) * norm, s.A2, 12);
            }
        }

        [Theory]
        [MemberData(nameof(IirSpecs))]
        public void Iir_IsMinus3DbAtItsEdgesAndPassesItsBand(FilterSpec spec)
        {
            SignalFilter f = spec.Design(Fs);
            Assert.Equal(spec.Band == FilterBand.BandPass ? spec.Order : (spec.Order + 1) / 2, f.Sections.Count);
            double half = 1 / Math.Sqrt(2);
            if (spec.Band != FilterBand.LowPass) { Assert.Equal(half, f.Magnitude(spec.LowHz), 6); }
            if (spec.Band != FilterBand.HighPass) { Assert.Equal(half, f.Magnitude(spec.HighHz), 6); }
            double pass = spec.Band switch
            {
                FilterBand.LowPass => 0,
                FilterBand.HighPass => Fs / 2,
                // The centre of the band-pass: the geometric mean of the prewarped edges.
                _ => Fs / Math.PI * Math.Atan(Math.Sqrt(Math.Tan(Math.PI * spec.LowHz / Fs) * Math.Tan(Math.PI * spec.HighHz / Fs))),
            };
            Assert.Equal(1, f.Magnitude(pass), 6);
        }

        [Fact]
        public void BesselPrototype_Order2Poles()
        {
            var (_, p, k) = IirDesign.BesselPrototype(2);
            Assert.Equal(2, p.Count);
            Assert.All(p, v => Assert.Equal(-1.10160133, v.Real, 7));
            Assert.Equal(0.63600982, p.Max(v => v.Imaginary), 7);
            // Unit gain at DC: k / Π(−p) = 1.
            Complex prod = Complex.One;
            foreach (Complex v in p) { prod *= -v; }
            Assert.Equal(1, k / prod.Real, 12);
        }

        [Fact]
        public void BesselHasFlatterGroupDelayThanButterworth()
        {
            double Spread(FilterFamily family)
            {
                SignalFilter f = FilterSpec.LowPass(1000, family, 4).Design(Fs);
                double Delay(double hz)
                {
                    double d = 1;
                    return -(f.Response(hz + d).Phase - f.Response(hz - d).Phase) / (2 * Math.PI * 2 * d) * Fs;
                }
                return Math.Abs(Delay(800) - Delay(50));
            }
            Assert.True(Spread(FilterFamily.Bessel) < Spread(FilterFamily.Butterworth) / 3);
        }

        [Fact]
        public void ZeroPhaseIir_SquaresTheMagnitude()
        {
            SignalFilter f = FilterSpec.HighPass(100, phase: FilterPhase.ZeroPhase).Design(Fs);
            Assert.Equal(0.5, f.Magnitude(100), 6);
            Assert.Equal(0, f.Response(1000).Imaginary, 12);
        }

        [Theory]
        [InlineData(FirWindow.Hamming, 0.004)]
        [InlineData(FirWindow.Blackman, 0.0003)]
        [InlineData(FirWindow.Kaiser, 0.0001)]
        public void Fir_IsMinus6DbAtTheEdgeAndLinearPhase(FirWindow window, double stop)
        {
            foreach (FilterSpec spec in new[]
            {
                FilterSpec.HighPass(300, FilterFamily.Fir, window: window),
                FilterSpec.LowPass(3000, FilterFamily.Fir, window: window),
                FilterSpec.BandPass(300, 3000, FilterFamily.Fir, window: window),
            })
            {
                SignalFilter f = spec.Design(Fs);
                int n = f.Taps.Count;
                Assert.Equal(1, n % 2);
                for (int i = 0; i < n / 2; ++i) { Assert.Equal(f.Taps[i], f.Taps[n - 1 - i], 15); }
                Assert.Equal((n - 1) / 2, f.DelaySamples);

                if (spec.Band != FilterBand.LowPass) { Assert.Equal(0.5, f.Magnitude(spec.LowHz), 1); }
                if (spec.Band != FilterBand.HighPass) { Assert.Equal(0.5, f.Magnitude(spec.HighHz), 1); }
                // Stop band beyond one transition from the edge.
                if (spec.Band != FilterBand.LowPass) { Assert.True(f.Magnitude(0) < stop, $"{spec}: {f.Magnitude(0)}"); }
                if (spec.Band == FilterBand.LowPass) { Assert.True(f.Magnitude(Fs / 2) < stop, $"{spec}: {f.Magnitude(Fs / 2)}"); }
            }
        }

        [Fact]
        public void Fir_TooNarrowAForTheTapsThrows()
        {
            var e = Assert.Throws<ArgumentOutOfRangeException>(() => FilterSpec.HighPass(1, FilterFamily.Fir).Design(Fs));
            Assert.Contains("IIR", e.Message);
        }

        [Fact]
        public void Validate_RejectsBadSpecs()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => FilterSpec.HighPass(10000).Design(Fs));
            Assert.Throws<ArgumentOutOfRangeException>(() => FilterSpec.HighPass(100, order: 9).Design(Fs));
            Assert.Throws<ArgumentOutOfRangeException>(() => FilterSpec.BandPass(3000, 300).Design(Fs));
            Assert.Throws<ArgumentOutOfRangeException>(() => FilterSpec.HighPass(100, FilterFamily.Fir, order: 101).Design(Fs));
        }

        [Theory]
        [InlineData(5)]
        [InlineData(64)]
        [InlineData(65)]
        [InlineData(661)]
        [InlineData(3001)]
        public void Convolution_FftEqualsDirect(int taps)
        {
            var rnd = new Random(taps);
            double[] h = Enumerable.Range(0, taps).Select(_ => rnd.NextDouble() - 0.5).ToArray();
            double[] x = Enumerable.Range(0, 20000 + taps).Select(_ => rnd.NextDouble() * 200 - 100).ToArray();
            var c = new Convolution(h);
            var fast = new double[x.Length - taps + 1];
            var direct = new double[fast.Length];
            c.Valid(x, fast);
            c.ValidDirect(x, direct);
            for (int i = 0; i < fast.Length; ++i) { Assert.True(Math.Abs(direct[i] - fast[i]) < 1e-8, $"{i}: {direct[i]} vs {fast[i]}"); }
        }

        public static IEnumerable<object[]> AllKinds()
        {
            yield return new object[] { FilterSpec.HighPass(100) };
            yield return new object[] { FilterSpec.BandPass(300, 3000, FilterFamily.Bessel, 4) };
            yield return new object[] { FilterSpec.LowPass(3000, FilterFamily.Butterworth, 3) };
            yield return new object[] { FilterSpec.HighPass(300, FilterFamily.Fir) };
            yield return new object[] { FilterSpec.LowPass(5000, FilterFamily.Fir, 20) };
        }

        [Theory]
        [MemberData(nameof(AllKinds))]
        public void Stream_EqualsTheCausalBlock(FilterSpec spec)
        {
            SignalFilter f = spec.Design(Fs);
            double[] x = Signal(30000, 3);
            double[] block = f.Apply(x);
            FilterStream stream = f.CreateStream();
            var streamed = new double[x.Length];
            var rnd = new Random(5);
            for (int at = 0; at < x.Length;)
            {
                int n = Math.Min(x.Length - at, rnd.Next(1, 3000));
                stream.Process(x.AsSpan(at, n), streamed.AsSpan(at, n));
                at += n;
            }
            for (int i = 0; i < x.Length; ++i) { Assert.Equal(block[i], streamed[i], 8); }
        }

        [Theory]
        [MemberData(nameof(AllKinds))]
        public void LeadAndTrail_MakeASpanEqualToTheWholeRecording(FilterSpec spec)
        {
            foreach (FilterPhase phase in new[] { FilterPhase.Causal, FilterPhase.ZeroPhase })
            {
                SignalFilter f = (spec with { Phase = phase }).Design(Fs);
                double[] x = Signal(40000, 7);
                double[] whole = f.Apply(x);
                int start = 15000, count = 5000;
                int from = start - f.LeadSamples, to = start + count + f.TrailSamples;
                double[] part = f.Apply(x.AsSpan(from, to - from));
                for (int i = 0; i < count; ++i) { Assert.Equal(whole[start + i], part[start - from + i], 6); }
            }
        }

        [Fact]
        public void Apply_ConstantOffsetGivesNoTransient()
        {
            double[] x = Enumerable.Repeat(1234.5, 5000).ToArray();
            foreach (object[] o in AllKinds())
            {
                var spec = (FilterSpec)o[0];
                if (spec.Band == FilterBand.LowPass) { continue; }
                foreach (FilterPhase phase in new[] { FilterPhase.Causal, FilterPhase.ZeroPhase })
                {
                    double[] y = (spec with { Phase = phase }).Design(Fs).Apply(x);
                    Assert.All(y, v => Assert.True(Math.Abs(v) < 1e-6, $"{spec}: {v}"));
                }
            }
        }

        [Theory]
        [InlineData(FilterFamily.Butterworth)]
        [InlineData(FilterFamily.Bessel)]
        [InlineData(FilterFamily.Fir)]
        public void ZeroPhase_KeepsASpikePeakInPlace(FilterFamily family)
        {
            // A biphasic spike: trough at 1000, a smaller positive phase after it.
            var x = new double[4000];
            for (int i = 0; i < x.Length; ++i)
            {
                double t = (i - 1000) / Fs * 1000; // ms
                x[i] = -100 * Math.Exp(-t * t / (2 * 0.1 * 0.1)) + 40 * Math.Exp(-(t - 0.4) * (t - 0.4) / (2 * 0.2 * 0.2));
            }
            double[] y = FilterSpec.HighPass(300, family, phase: FilterPhase.ZeroPhase).Design(Fs).Apply(x);
            int peak = Array.IndexOf(y, y.Min());
            Assert.Equal(1000, peak);
        }

        [Fact]
        public void RailSamples_HoldTheLastValidSample()
        {
            double[] x = { 2047, 5, 6, -2048, -2048, 7, 2047 };
            var invalid = new bool[x.Length];
            Assert.True(RailSamples.Replace(x, -2048, 2047, invalid));
            Assert.Equal(new double[] { 5, 5, 6, 6, 6, 7, 7 }, x);
            Assert.Equal(new[] { true, false, false, true, true, false, true }, invalid);
            Assert.False(RailSamples.Replace(new double[] { 1, 2 }, -2048, 2047, new bool[2]));
        }

        [Fact]
        public void Names()
        {
            Assert.Equal("high-pass 100 Hz (Butterworth, order 2)", FilterSpec.HighPass(100).ToString());
            Assert.Equal("band-pass 300–3000 Hz (Bessel, order 4, zero-phase)",
                FilterSpec.BandPass(300, 3000, FilterFamily.Bessel, 4, FilterPhase.ZeroPhase).ToString());
            Assert.Equal("high-pass 300 Hz (FIR, Hamming)", FilterSpec.HighPass(300, FilterFamily.Fir).ToString());
        }

        /// <summary>Noise plus an offset and a slow wave.</summary>
        private static double[] Signal(int n, int seed)
        {
            var rnd = new Random(seed);
            return Enumerable.Range(0, n).Select(i => 500 + 50 * Math.Sin(2 * Math.PI * 5 * i / Fs) + rnd.NextDouble() * 40 - 20).ToArray();
        }
    }
}
