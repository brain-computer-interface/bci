using BrainComputer.Render;

namespace BrainComputer.Tests
{
    public class HeatMapScaleTests
    {
        [Fact]
        public void Robust_IgnoresOutliersAndNaN()
        {
            // 100 values -50..49, one saturated electrode and a NaN (not recorded).
            var map = new double[11, 10];
            for (int i = 0; i < 100; ++i) { map[i / 10, i % 10] = i - 50; }
            map[10, 0] = 4125;
            for (int c = 1; c < 10; ++c) { map[10, c] = double.NaN; }

            var range = HeatMapScale.Robust(map);

            Assert.NotNull(range);
            Assert.InRange(range!.Value.Min, -50, -48);
            Assert.InRange(range.Value.Max, 47, 50);
        }

        [Fact]
        public void Robust_FlatMap_ReturnsNonEmptyRange()
        {
            var map = new double[2, 2] { { 5, 5 }, { 5, 5 } };
            Assert.Equal((4.0, 6.0), HeatMapScale.Robust(map));
        }

        [Fact]
        public void Robust_NoFiniteValues_ReturnsNull()
        {
            var map = new double[1, 2] { { double.NaN, double.NaN } };
            Assert.Null(HeatMapScale.Robust(map));
        }
    }
}
