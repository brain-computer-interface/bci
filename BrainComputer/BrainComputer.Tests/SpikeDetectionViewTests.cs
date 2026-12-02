using ControlsUI;

namespace BrainComputer.Tests
{
    public class SpikeDetectionViewTests
    {
        internal static IEnumerable<Control> All(Control root)
        {
            foreach (Control c in root.Controls)
            {
                yield return c;
                foreach (Control d in All(c)) { yield return d; }
            }
        }

        internal static Rectangle BoundsIn(Control c, Control root)
        {
            return root.RectangleToClient(c.Parent!.RectangleToScreen(c.Bounds));
        }

        [Fact]
        public void RmsView_HostsParameters_AboveCalculate_AndShowsDetection()
        {
            var rnd = new Random(1);
            double[] a = Enumerable.Range(0, 20000).Select(_ => rnd.NextDouble() * 20).ToArray();
            a[5000] = -500;
            var detector = new SpikeDetectorRMS.SpikeDetectorRMS
            {
                BrainRawData = new SpikeDetectorRmsTests.FakeRaw(1, 2, new double[]?[] { a, null }),
            };

            var view = Assert.IsType<SpikeDetectionView>(detector.Control);
            using var form = new Form { Size = new Size(1200, 800) };
            view.Dock = DockStyle.Fill;
            form.Controls.Add(view);
            form.CreateControl();
            form.PerformLayout();

            var controls = All(view).ToList();
            var parameters = Assert.Single(controls.OfType<SpikeDetectorRMS.SpikeDetectorRMSControl>());
            Button calculate = controls.OfType<Button>().Single(b => b.Text == "Calculate");
            Button save = controls.OfType<Button>().Single(b => b.Text == "Save");
            Button load = controls.OfType<Button>().Single(b => b.Text == "Load");
            Rectangle p = BoundsIn(parameters, view);
            Rectangle c = BoundsIn(calculate, view);
            Rectangle s = BoundsIn(save, view);
            Rectangle l = BoundsIn(load, view);

            // Every parameter box is shown whole, above Calculate (sizes depend on the font scaling).
            foreach (var box in All(parameters).OfType<NumTextBox>())
            {
                Rectangle b = BoundsIn(box, view);
                Assert.True(b.Bottom <= p.Bottom && b.Bottom <= c.Top, $"{box.Name} is cut off or under Calculate");
                Assert.True(b.Width > 50, $"{box.Name} is {b.Width} px wide");
            }
            Assert.True(l.Top >= s.Bottom && s.Top > c.Bottom, "Save and Load are not below the results");

            detector.Calculate();
            ListBox channels = controls.OfType<ListBox>().First(lb => lb.Items.Count > 0);
            string line = channels.Items[0]!.ToString()!;
            Assert.StartsWith("R:0 C:0   1 spikes", line);
            Assert.Contains("RMS", line);
        }
    }
}
