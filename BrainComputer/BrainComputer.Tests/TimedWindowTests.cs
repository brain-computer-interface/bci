using CultureTraining;

namespace BrainComputer.Tests
{
    /// <summary>Tests that time the window: alone, with no other test loading the processor.</summary>
    [CollectionDefinition(nameof(TimedWindowTests), DisableParallelization = true)]
    public sealed class TimedWindowCollection;

    [Collection(nameof(TimedWindowTests))]
    public class TimedWindowTests
    {
        [Fact]
        public void Window_ThroughTheSignal_StaysResponsive()
        {
            // Through the signal the culture plays slower than asked: the simulation must still let the window in.
            Exception? error = null;
            var thread = new Thread(() => { try { RunWindow(); } catch (Exception ex) { error = ex; } });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join();
            Assert.Null(error);

            static void RunWindow()
            {
                var program = new PongProgram();
                using var form = new Form { Size = new Size(1200, 800) };
                form.Controls.Add(program.Control);
                form.Show();
                Application.DoEvents();
                IEnumerable<Control> All(Control c) => c.Controls.Cast<Control>().SelectMany(x => All(x).Prepend(x));
                Control[] controls = All(form).ToArray();
                controls.OfType<ComboBox>().Single(c => c.Items.Contains("Max")).SelectedItem = "Max";
                // Every choice fits its box.
                foreach (ComboBox box in controls.OfType<ComboBox>())
                {
                    foreach (object item in box.Items) { Assert.True(TextRenderer.MeasureText(item.ToString(), box.Font).Width < box.Width, $"{item} does not fit"); }
                }
                controls.OfType<CheckBox>().Single(c => c.Text == "through the signal").Checked = true;
                controls.OfType<Button>().Single(b => b.Text == "Start").PerformClick();
                Label stats = controls.OfType<Label>().Single(l => l.Font.FontFamily.Name == FontFamily.GenericMonospace.Name);

                var clock = System.Diagnostics.Stopwatch.StartNew();
                while (clock.ElapsedMilliseconds < 60000 && !stats.Text.Contains("through the signal"))
                {
                    Application.DoEvents();
                    Thread.Sleep(20);
                }
                Assert.Contains("through the signal", stats.Text);

                // Playing now: the window's frames keep coming, each refresh quick.
                // The stats span the window and keep their size as the text changes.
                string first = stats.Text;
                long slowest = 0;
                var widths = new HashSet<int>();
                var playing = System.Diagnostics.Stopwatch.StartNew();
                while (playing.ElapsedMilliseconds < 3000)
                {
                    var step = System.Diagnostics.Stopwatch.StartNew();
                    Application.DoEvents();
                    slowest = Math.Max(slowest, step.ElapsedMilliseconds);
                    widths.Add(stats.Width);
                    Thread.Sleep(10);
                }
                Assert.NotEqual(first, stats.Text);
                Assert.InRange(slowest, 0, 500);
                Assert.Single(widths);
                Assert.InRange(stats.Width, form.ClientSize.Width - 30, form.ClientSize.Width);

                var closing = System.Diagnostics.Stopwatch.StartNew();
                form.Close();
                Assert.InRange(closing.ElapsedMilliseconds, 0, 3000);
            }
        }
    }
}
