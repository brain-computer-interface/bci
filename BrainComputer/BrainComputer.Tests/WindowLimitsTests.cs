using ControlsUI;

namespace BrainComputer.Tests
{
    /// <summary>Windows shrunk as far as they let themselves keep their controls in view.</summary>
    public class WindowLimitsTests
    {
        /// <summary>Shows a window, shrinks it to its minimum and runs a check on it, on a UI thread.</summary>
        private static void Shrunk(Func<Form> make, Action<Form> check)
        {
            Exception? failure = null;
            var thread = new Thread(() =>
            {
                using Form form = make();
                form.StartPosition = FormStartPosition.Manual;
                form.Location = new Point(0, 0);
                form.ShowInTaskbar = false;
                form.Shown += (s, e) =>
                {
                    try
                    {
                        Application.DoEvents();
                        form.Size = new Size(50, 50);
                        Application.DoEvents();
                        Assert.True(form.Size.Width > 50 && form.Size.Height > 50, "no minimum size");
                        check(form);
                    }
                    catch (Exception ex) { failure = ex; }
                    finally { form.Close(); }
                };
                Application.Run(form);
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join();
            if (failure != null) { throw new Xunit.Sdk.XunitException(failure.ToString()); }
        }

        /// <summary>Every button, box and list shown is inside the window, with some size.</summary>
        private static void AllInside(Form form)
        {
            Rectangle client = form.ClientRectangle;
            foreach (Control c in SpikeDetectionViewTests.All(form).Where(c => c.Visible
                && c is ButtonBase or ComboBox or NumericUpDown or TextBoxBase or ListBox or ProgressBar))
            {
                Rectangle b = SpikeDetectionViewTests.BoundsIn(c, form);
                if (c.Parent is ScrollableControl { AutoScroll: true } || c.Parent?.Parent is ScrollableControl { AutoScroll: true })
                {
                    // In a scrolled panel only the width matters.
                    Assert.True(b.Right <= client.Right + 1, $"{c.GetType().Name} '{c.Text}' {b} is outside {client}");
                    continue;
                }
                Assert.True(client.Contains(b), $"{c.GetType().Name} '{c.Text}' {b} is outside {client}");
                Assert.True(b.Width >= 20 && b.Height >= 10, $"{c.GetType().Name} '{c.Text}' is {b.Size}");
            }
        }

        public static IEnumerable<object[]> Detectors() => new[]
        {
            new object[] { "RMS" }, new object[] { "Emphasizer" }, new object[] { "FIR" },
        };

        [Theory]
        [MemberData(nameof(Detectors))]
        public void DetectionWindow_KeepsItsControls(string name)
        {
            Shrunk(() =>
            {
                NeuroInterfaces.IDetectedSpikes detector = name switch
                {
                    "RMS" => new SpikeDetectorRMS.SpikeDetectorRMS(),
                    "Emphasizer" => new SpikeDetectorEmphasizer.SpikeDetectorEmphasizer(),
                    _ => new SpikeDetectorFIR.SpikeDetectorFIR(),
                };
                var form = new Form { Size = new Size(1200, 900) };
                detector.Control.Dock = DockStyle.Fill;
                form.Controls.Add(detector.Control);
                return form;
            }, AllInside);
        }

        [Fact]
        public void ClusteringWindow_KeepsItsControls()
        {
            Shrunk(() =>
            {
                var form = new Form { Size = new Size(1200, 800) };
                Control c = new SpikeClustering.SpikeClusterer().Control;
                c.Dock = DockStyle.Fill;
                form.Controls.Add(c);
                return form;
            }, AllInside);
        }

        [Fact]
        public void MainWindow_KeepsTheLeftColumnAboveTheTimeLine()
        {
            Shrunk(() => new BrainComputerForm(), form =>
            {
                Control Find(string name) => form.Controls.Find(name, true).Single();
                Rectangle timeLine = SpikeDetectionViewTests.BoundsIn(Find("pnTimeLine"), form);
                Rectangle progress = SpikeDetectionViewTests.BoundsIn(Find("pbProgress"), form);
                Rectangle charts = SpikeDetectionViewTests.BoundsIn(Find("pnCharts"), form);
                Rectangle heat = SpikeDetectionViewTests.BoundsIn(Find("pnHeatMap"), form);
                Assert.True(progress.Bottom <= timeLine.Top, $"progress {progress} under the time line {timeLine}");
                Rectangle recording = SpikeDetectionViewTests.BoundsIn(Find("lbRecording"), form);
                Control info = Find("lbInfo");
                Rectangle infoLine = SpikeDetectionViewTests.BoundsIn(info, form);
                Assert.True(recording.Top >= progress.Bottom && recording.Bottom <= infoLine.Top, $"recording {recording}, info {infoLine}");
                Assert.True(infoLine.Top + info.Font.Height <= timeLine.Top, $"info {infoLine} under the time line {timeLine}");
                Assert.True(charts.Width >= 200 && charts.Bottom <= timeLine.Top + 1, $"charts {charts}");
                Assert.True(heat.Right <= charts.Left, $"heat map {heat} under the charts {charts}");
            });
        }
    }
}
