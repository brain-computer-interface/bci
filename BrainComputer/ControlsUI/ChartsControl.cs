using NeuroInterfaces;
using ScottPlot;
using ScottPlot.Colormaps;
using Color = ScottPlot.Color;

namespace ControlsUI
{
    /// <summary>
    /// Charts of detected spikes: spike rate heat map, signal with spike marks,
    /// spike waveforms and raster plot.
    /// </summary>
    public partial class ChartsControl : UserControl
    {
        /// <summary>
        /// What the heat map shows.
        /// </summary>
        public enum HotmapMode
        {
            /// <summary>Spike rate over the whole recording.</summary>
            RateRecording,

            /// <summary>Spike rate in the signal window.</summary>
            RateWindow,

            /// <summary>Electrode voltage at <see cref="Position"/>.</summary>
            Voltage,

            /// <summary>First-spike latency of each electrode in the burst set by <see cref="SetBurst"/>.</summary>
            Latency,
        }

        private static readonly string[] HotmapModeNames =
        {
            "Spike rate: whole recording",
            "Spike rate: signal window",
            "Voltage at the slider position",
            "Latency in the selected burst",
        };

        private (long Start, long End)? _burst;

        private readonly System.Windows.Forms.Timer _positionTimer = new() { Interval = 40 };
        private IBrainRawData? _rawData;
        private IDetectedSpikes? _detectedSpikes;
        private bool[,]? _selection;
        private readonly Dictionary<int, List<int>> _spikesByChannel = new();
        private readonly IColormap _turbo = new Turbo();
        private ScottPlot.Panels.ColorBar? _colorBar;
        private int _pos;

        /// <summary>Signal and raster window, samples.</summary>
        public const int SignalWindow = 30000;

        /// <summary>At most this many waveforms of a channel are drawn.</summary>
        public const int MaxWaveforms = 200;

        /// <summary>
        /// Raised when the user selects or deselects an electrode on the heat map.
        /// </summary>
        public event EventHandler? SelectionChanged;

        /// <summary>
        /// ChartsControl constructor
        /// </summary>
        public ChartsControl()
        {
            InitializeComponent();

            fpHotmap.UserInputProcessor.IsEnabled = true;
            fpHotmap.UserInputProcessor.UserActionResponses.Clear();

            var pixelSelectButton = ScottPlot.Interactivity.StandardMouseButtons.Left;
            Action<ScottPlot.IPlotControl, ScottPlot.Pixel> pixelSelectAction = (plotControl, pixel) => PixelSelectAction(plotControl, pixel);
            var pixelSelectResponse = new ScottPlot.Interactivity.UserActionResponses.SingleClickResponse(pixelSelectButton, pixelSelectAction);
            fpHotmap.UserInputProcessor.UserActionResponses.Add(pixelSelectResponse);

            cbHotmapMode.Items.AddRange(HotmapModeNames);
            cbHotmapMode.SelectedIndex = 0;
            // The signal and raster show a line at the voltage map's time.
            cbHotmapMode.SelectedIndexChanged += (s, e) => RenderAll();

            // Slider moves come in bursts: draw once they pause instead of on every move.
            _positionTimer.Tick += (s, e) =>
            {
                _positionTimer.Stop();
                RenderPositionDependent();
            };
            Disposed += (s, e) => _positionTimer.Dispose();
        }

        /// <summary>
        /// What the heat map shows.
        /// </summary>
        public HotmapMode Mode
        {
            get => (HotmapMode)Math.Max(0, cbHotmapMode.SelectedIndex);
            set => cbHotmapMode.SelectedIndex = (int)value;
        }

        /// <summary>
        /// Show a recording and its detected spikes. The selection is kept if the recording's
        /// shape did not change.
        /// </summary>
        /// <param name="rawData">recording, or null</param>
        /// <param name="detectedSpikes">detected spikes, or null</param>
        public void SetData(IBrainRawData? rawData, IDetectedSpikes? detectedSpikes)
        {
            _rawData = rawData;
            _detectedSpikes = detectedSpikes;
            _burst = null;
            if (rawData == null)
            {
                _selection = null;
            }
            else if (_selection == null || _selection.GetLength(0) != rawData.R || _selection.GetLength(1) != rawData.C)
            {
                _selection = new bool[rawData.R, rawData.C];
            }

            _spikesByChannel.Clear();
            if (detectedSpikes != null)
            {
                int[] idx = detectedSpikes.ChannelIdx;
                for (int i = 0; i < idx.Length; ++i)
                {
                    if (!_spikesByChannel.TryGetValue(idx[i], out var list))
                    {
                        _spikesByChannel[idx[i]] = list = new List<int>();
                    }
                    list.Add(i);
                }
            }
            RenderAll();
        }

        /// <summary>
        /// Selected chip channels (ch = r·C + c).
        /// </summary>
        public IEnumerable<int> SelectedChannels
        {
            get
            {
                if (_selection == null) { yield break; }
                int rows = _selection.GetLength(0), cols = _selection.GetLength(1);
                for (int r = 0; r < rows; ++r)
                {
                    for (int c = 0; c < cols; ++c)
                    {
                        if (_selection[r, c]) { yield return r * cols + c; }
                    }
                }
            }
        }

        /// <summary>
        /// Select exactly these chip channels and redraw.
        /// </summary>
        public void SelectChannels(IEnumerable<int> channels)
        {
            if (_selection == null) { return; }
            Array.Clear(_selection);
            int rows = _selection.GetLength(0), cols = _selection.GetLength(1);
            foreach (int ch in channels)
            {
                if (ch >= 0 && ch < rows * cols) { _selection[ch / cols, ch % cols] = true; }
            }
            RenderAll();
        }

        /// <summary>
        /// Slider position, samples: start of the signal and raster window and the time of the
        /// voltage map. Setting it redraws the charts that depend on it shortly after.
        /// </summary>
        public int Position
        {
            get => _pos;
            set
            {
                _pos = value;
                _positionTimer.Stop();
                _positionTimer.Start();
            }
        }

        /// <summary>
        /// Burst shown in <see cref="HotmapMode.Latency"/> and marked on the signal and raster;
        /// null for none. Redraws.
        /// </summary>
        /// <param name="burst">[start, end) in samples, or null</param>
        public void SetBurst((long Start, long End)? burst)
        {
            if (_burst == burst) { return; }
            _burst = burst;
            RenderAll();
        }

        /// <summary>
        /// Redraw the charts that depend on <see cref="Position"/> now.
        /// </summary>
        public void RenderPositionDependent()
        {
            _positionTimer.Stop();
            RenderSignal();
            RenderRasterPlot();
            if (Mode is HotmapMode.RateWindow or HotmapMode.Voltage)
            {
                RenderHotmap();
            }
        }

        #region UI events
        private void PixelSelectAction(ScottPlot.IPlotControl plotControl, ScottPlot.Pixel pixel)
        {
            if (_selection == null) { return; }
            Coordinates coordinates = plotControl.Plot.GetCoordinates(pixel.X, pixel.Y);
            // Heat map cells are centred on integer coordinates.
            int r = (int)Math.Round(coordinates.Y);
            int c = (int)Math.Round(coordinates.X);
            if (r < 0 || c < 0 || r >= _selection.GetLength(0) || c >= _selection.GetLength(1)) { return; }

            _selection[r, c] = !_selection[r, c];
            RenderAll();
            SelectionChanged?.Invoke(this, EventArgs.Empty);
        }
        #endregion

        #region Render
        private void RenderAll()
        {
            _positionTimer.Stop();
            RenderHotmap();
            RenderSignal();
            RenderWaveform();
            RenderRasterPlot();
        }

        private int WindowStart(out int cnt)
        {
            cnt = 0;
            if (_rawData == null || _rawData.SamplesCnt == 0) { return 0; }
            cnt = (int)Math.Min(SignalWindow, _rawData.SamplesCnt);
            // Keep a full window: near the end of the recording, shift it back instead of shrinking it.
            return (int)Math.Max(0, Math.Min(_pos, (long)_rawData.SamplesCnt - cnt));
        }

        /// <summary>
        /// Spike rate per electrode over [from, from + cnt), Hz; electrodes that were not
        /// processed are NaN.
        /// </summary>
        private double[,] SpikeRate(int rows, int cols, long from, long cnt)
        {
            var rate = NaNMap(rows, cols);
            double seconds = _rawData!.SamplingRate > 0 ? cnt / _rawData.SamplingRate : 0;
            if (_detectedSpikes == null || seconds <= 0) { return rate; }

            bool whole = from == 0 && cnt >= _rawData.SamplesCnt;
            long[] times = _detectedSpikes.PeakTimes;
            foreach (int ch in _detectedSpikes.Channels)
            {
                if (ch < 0 || ch >= rows * cols) { continue; }
                int n = 0;
                if (_spikesByChannel.TryGetValue(ch, out var list))
                {
                    n = whole ? list.Count : list.Count(i => times[i] >= from && times[i] < from + cnt);
                }
                rate[ch / cols, ch % cols] = n / seconds;
            }
            return rate;
        }

        private static double[,] NaNMap(int rows, int cols)
        {
            var map = new double[rows, cols];
            for (int r = 0; r < rows; ++r)
            {
                for (int c = 0; c < cols; ++c) { map[r, c] = double.NaN; }
            }
            return map;
        }

        /// <summary>
        /// Heat map in the selected <see cref="Mode"/>, with the selected electrodes outlined.
        /// </summary>
        private void RenderHotmap()
        {
            var plot = fpHotmap.Plot;
            plot.Clear();
            if (_colorBar != null)
            {
                plot.Remove(_colorBar);
                _colorBar = null;
            }
            if (_rawData == null || _rawData.R == 0 || _rawData.C == 0)
            {
                fpHotmap.Refresh();
                return;
            }

            int rows = (int)_rawData.R, cols = (int)_rawData.C;
            double fs = _rawData.SamplingRate;
            double[,] map;
            string label;
            (double Min, double Max)? range;
            string empty;
            switch (Mode)
            {
                case HotmapMode.Voltage:
                    {
                        int pos = (int)Math.Clamp(_pos, 0, Math.Max(0, (long)_rawData.SamplesCnt - 1));
                        map = _rawData.GetHeatMap(pos);
                        // Percentiles, so dead or saturated electrodes do not wash out the activity.
                        range = HeatMapScale.Robust(map);
                        label = "Voltage, µV";
                        plot.Title(fs > 0 ? $"Voltage at {pos / fs:0.000} s" : $"Voltage at sample {pos}");
                        empty = "No recorded electrodes at this position";
                    }
                    break;
                case HotmapMode.Latency:
                    {
                        if (_burst is var (bs, be) && _detectedSpikes != null)
                        {
                            map = Bursts.Latency(_detectedSpikes.ChannelIdx, _detectedSpikes.PeakTimes, rows, cols, bs, be, fs);
                            range = RateRange(map);
                            plot.Title(fs > 0 ? $"Latency in the burst at {bs / fs:0.000} s" : "Latency in the burst");
                        }
                        else
                        {
                            map = NaNMap(rows, cols);
                            range = null;
                            plot.Title("Latency");
                        }
                        label = "First spike after the burst's earliest, ms";
                        empty = "Select a burst in the Bursts tab";
                    }
                    break;
                case HotmapMode.RateWindow:
                    {
                        int from = WindowStart(out int cnt);
                        map = SpikeRate(rows, cols, from, cnt);
                        range = RateRange(map);
                        label = "Spike rate, Hz";
                        plot.Title(fs > 0 ? $"Spike rate {from / fs:0.00}–{(from + cnt) / fs:0.00} s" : "Spike rate in the window");
                        empty = "Press Calculate to detect spikes";
                    }
                    break;
                default:
                    map = SpikeRate(rows, cols, 0, _rawData.SamplesCnt);
                    range = RateRange(map);
                    label = "Spike rate, Hz";
                    plot.Title("Spike rate");
                    empty = "Press Calculate to detect spikes";
                    break;
            }

            if (range is var (min, max))
            {
                // ScottPlot's Heatmap.Update throws on a map with no finite value, even with a
                // ManualRange, so such a map is not added.
                var hm = plot.Add.Heatmap(map);
                hm.ManualRange = new ScottPlot.Range(min, max);
                hm.FlipVertically = true;
                hm.Colormap = _turbo;
                _colorBar = plot.Add.ColorBar(hm);
                _colorBar.Label = label;
            }
            else
            {
                plot.Add.Annotation(empty);
            }

            if (_selection != null)
            {
                for (int r = 0; r < rows; ++r)
                {
                    for (int c = 0; c < cols; ++c)
                    {
                        if (!_selection[r, c]) { continue; }
                        var rc = plot.Add.Rectangle(c - 0.5, c + 0.5, r - 0.5, r + 0.5);
                        rc.FillColor = Colors.White;
                        rc.LineStyle.Color = Colors.Black;
                    }
                }
            }
            plot.Axes.SetLimitsX(left: -0.5, right: cols - 0.5);
            plot.Axes.SetLimitsY(bottom: -0.5, top: rows - 0.5);
            fpHotmap.Refresh();
        }

        /// <summary>
        /// Signals of the selected electrodes with their spike peaks marked.
        /// </summary>
        private void RenderSignal()
        {
            var plot = fpSignal.Plot;
            plot.Clear();
            int pos = WindowStart(out int cnt);
            if (_rawData == null || cnt == 0 || _rawData.SamplingRate <= 0)
            {
                fpSignal.Refresh();
                return;
            }

            double fs = _rawData.SamplingRate;
            int cols = (int)_rawData.C;
            bool any = false;
            foreach (int ch in SelectedChannels)
            {
                double[]? values = SignalValues(ch, pos, cnt);
                if (values == null) { continue; }
                any = true;
                var signal = plot.Add.Signal(values);
                signal.LegendText = $"R:{ch / cols} C:{ch % cols}";
                signal.Data.Period = 1 / fs;
                signal.Data.XOffset = pos / fs;
                signal.Color = ChannelColor(ch);
                AddLevels(plot, ch, pos, cnt, fs, signal.Color, signal.LegendText);

                var xs = new List<double>();
                var ys = new List<double>();
                foreach (int i in SpikesOf(ch))
                {
                    long t = _detectedSpikes!.PeakTimes[i];
                    if (t < pos || t >= pos + cnt) { continue; }
                    xs.Add(t / fs);
                    ys.Add(values[t - pos]);
                }
                if (xs.Count > 0)
                {
                    var marks = plot.Add.Scatter(xs.ToArray(), ys.ToArray());
                    marks.LineWidth = 0;
                    marks.MarkerSize = 7;
                    marks.Color = signal.Color;
                }
            }
            if (!any)
            {
                plot.Add.Annotation("Click electrodes on the heat map, or a channel in the list");
            }
            AddTimeMarks(plot, fs);
            plot.Title(FilterName is { Length: > 0 } filter ? $"Signal ({filter})" : "Signal");
            plot.XLabel("Time, s");
            plot.Axes.AutoScale();
            fpSignal.Refresh();
        }

        /// <summary>
        /// Waveforms of the selected electrodes' spikes and their mean.
        /// </summary>
        public void RenderWaveform()
        {
            var plot = fpWaveform.Plot;
            plot.Clear();
            if (_rawData == null || _detectedSpikes == null || _detectedSpikes.SpikeSize <= 0 || _rawData.SamplingRate <= 0)
            {
                fpWaveform.Refresh();
                return;
            }

            int size = _detectedSpikes.SpikeSize;
            double fs = _rawData.SamplingRate;
            int pre = PreSamples(size);
            double[] xs = Enumerable.Range(0, size).Select(i => (i - pre) * 1000.0 / fs).ToArray();
            int cols = (int)_rawData.C;

            foreach (int ch in SelectedChannels)
            {
                var spikes = SpikesOf(ch).ToList();
                if (spikes.Count == 0) { continue; }
                Color color = ChannelColor(ch);
                var mean = new double[size];
                int drawn = 0;
                // Evenly spread over the recording, not just its start.
                int step = Math.Max(1, spikes.Count / MaxWaveforms);
                for (int k = 0; k < spikes.Count && drawn < MaxWaveforms; k += step)
                {
                    long start = _detectedSpikes.PeakTimes[spikes[k]] - pre;
                    double[]? wave = start >= 0 && start <= int.MaxValue ? SignalValues(ch, start, size) : null;
                    if (wave == null) { continue; }
                    var line = plot.Add.ScatterLine(xs, wave);
                    // Faint, in proportion to the channel's own opacity.
                    line.Color = color.WithAlpha(0.15 * ChannelOpacity(ch / cols, (int)_rawData.R));
                    line.LineWidth = 1;
                    for (int i = 0; i < size; ++i) { mean[i] += wave[i]; }
                    ++drawn;
                }
                if (drawn == 0) { continue; }
                for (int i = 0; i < size; ++i) { mean[i] /= drawn; }
                var avg = plot.Add.ScatterLine(xs, mean);
                avg.Color = color;
                avg.LineWidth = 3;
                avg.LegendText = $"R:{ch / cols} C:{ch % cols} ({spikes.Count})";
            }
            plot.Title("Waveforms");
            plot.XLabel("Time from peak, ms");
            plot.Axes.AutoScale();
            fpWaveform.Refresh();
        }

        /// <summary>
        /// Spikes of every processed electrode in the signal window; selected electrodes are highlighted.
        /// </summary>
        public void RenderRasterPlot()
        {
            var plot = fpRasterPlot.Plot;
            plot.Clear();
            int pos = WindowStart(out int cnt);
            if (_rawData == null || _detectedSpikes == null || cnt == 0 || _rawData.SamplingRate <= 0)
            {
                fpRasterPlot.Refresh();
                return;
            }

            double fs = _rawData.SamplingRate;
            var selected = SelectedChannels.ToHashSet();
            var xs = new List<double>();
            var ys = new List<double>();
            var sel = selected.ToDictionary(ch => ch, ch => new List<double>());
            long[] times = _detectedSpikes.PeakTimes;
            int[] idx = _detectedSpikes.ChannelIdx;
            for (int i = 0; i < times.Length && i < idx.Length; ++i)
            {
                if (times[i] < pos || times[i] >= pos + cnt) { continue; }
                if (sel.TryGetValue(idx[i], out var list))
                {
                    list.Add(times[i] / fs);
                }
                else
                {
                    xs.Add(times[i] / fs);
                    ys.Add(idx[i]);
                }
            }
            AddDots(plot, xs, ys, Colors.Black, 2);
            // Selected electrodes on top, each in its own colour.
            foreach (var (ch, sxs) in sel)
            {
                AddDots(plot, sxs, Enumerable.Repeat((double)ch, sxs.Count).ToList(), ChannelColor(ch), 5);
            }
            AddTimeMarks(plot, fs);

            plot.Title("Raster");
            plot.XLabel("Time, s");
            plot.YLabel("Channel");
            plot.Axes.SetLimitsX(pos / fs, (pos + cnt) / fs);
            plot.Axes.SetLimitsY(-1, _rawData.R * _rawData.C);
            fpRasterPlot.Refresh();
        }

        /// <summary>
        /// The levels the detector used on a channel, block by block over [pos, pos + cnt):
        /// mean (solid), mean ± RMS (dotted; RMS around the mean is the standard deviation)
        /// and mean ± k·RMS, the detection threshold (dashed).
        /// </summary>
        private void AddLevels(Plot plot, int ch, int pos, int cnt, double fs, Color color, string name)
        {
            if (_detectedSpikes is not ISignalLevels source) { return; }
            IReadOnlyList<SignalLevel> levels = source.GetLevels(ch);
            if (levels.Count == 0) { return; }

            double k = source.LevelsThreshold;
            var parts = new (double Factor, LinePattern Pattern, float Width, string Label)[]
            {
                (0, LinePattern.Solid, 1.5f, "mean"),
                (1, LinePattern.Dotted, 1.5f, "±RMS (SD)"),
                (-1, LinePattern.Dotted, 1.5f, ""),
                (k, LinePattern.Dashed, 2f, $"±{k:0.#}·RMS threshold"),
                (-k, LinePattern.Dashed, 2f, ""),
            };

            long from = pos, to = (long)pos + cnt;
            foreach (var part in parts)
            {
                // A step line: two points per block, so each block keeps its own level.
                var xs = new List<double>();
                var ys = new List<double>();
                foreach (SignalLevel l in levels)
                {
                    long s = Math.Max(l.Start, from), e = Math.Min(l.End, to);
                    if (s >= e) { continue; }
                    double y = l.Mean + part.Factor * l.Rms;
                    xs.Add(s / fs);
                    ys.Add(y);
                    xs.Add(e / fs);
                    ys.Add(y);
                }
                if (xs.Count == 0) { continue; }
                var line = plot.Add.ScatterLine(xs.ToArray(), ys.ToArray());
                line.Color = color.Darken(0.4);
                line.LineWidth = part.Width;
                line.LinePattern = part.Pattern;
                if (part.Label.Length > 0) { line.LegendText = $"{name} {part.Label}"; }
            }
        }

        /// <summary>
        /// The selected burst as a shaded span and, in <see cref="HotmapMode.Voltage"/>, a line at the time the heat map shows.
        /// </summary>
        private void AddTimeMarks(Plot plot, double fs)
        {
            if (_burst is var (bs, be) && fs > 0)
            {
                var span = plot.Add.HorizontalSpan(bs / fs, be / fs);
                span.FillStyle.Color = Colors.Orange.WithAlpha(0.15);
                span.LineStyle.Width = 0;
            }
            if (Mode != HotmapMode.Voltage || _rawData == null || _rawData.SamplesCnt == 0) { return; }
            long pos = Math.Clamp(_pos, 0, (long)_rawData.SamplesCnt - 1);
            var line = plot.Add.VerticalLine(pos / fs);
            line.Color = Colors.Magenta;
            line.LineWidth = 1;
        }

        /// <summary>
        /// 0..max of a rate map, or null if it has no finite value.
        /// </summary>
        private static (double Min, double Max)? RateRange(double[,] map)
        {
            bool any = false;
            double max = 0;
            foreach (double v in map)
            {
                if (!double.IsFinite(v)) { continue; }
                any = true;
                max = Math.Max(max, v);
            }
            return any ? (0, max > 0 ? max : 1) : null;
        }

        /// <summary>Lowest opacity, of the last row: more transparent lines are hard to see.</summary>
        public const double MinChannelOpacity = 0.5;

        /// <summary>
        /// Colour of an electrode, the same on every chart: the column sets the hue, from cyan
        /// through magenta to yellow; the row sets the opacity, from 1 down to
        /// <see cref="MinChannelOpacity"/>.
        /// </summary>
        /// <param name="ch">chip channel (ch = r·C + c)</param>
        /// <param name="rows">electrode rows (R)</param>
        /// <param name="cols">electrode columns (C)</param>
        public static Color ChannelColor(int ch, int rows, int cols)
        {
            if (cols <= 0) { return Colors.Black; }
            int r = ch / cols, c = ch % cols;
            // Cyan 180°, magenta 300°, yellow 60° (= 420°): one sweep over 240° of hue.
            double t = cols > 1 ? (double)c / (cols - 1) : 0;
            double hue = (180 + 240 * t) % 360;
            // Value below 1 so that yellow stays readable on white.
            (byte red, byte green, byte blue) = HsvToRgb(hue, 1.0, 0.85);
            byte alpha = (byte)Math.Round(255 * ChannelOpacity(r, rows));
            return new Color(red, green, blue, alpha);
        }

        /// <summary>
        /// Opacity of a row: 1 for the first, <see cref="MinChannelOpacity"/> for the last.
        /// </summary>
        public static double ChannelOpacity(int row, int rows)
        {
            double t = rows > 1 ? Math.Clamp((double)row / (rows - 1), 0, 1) : 0;
            return 1 - (1 - MinChannelOpacity) * t;
        }

        private Color ChannelColor(int ch)
        {
            return _rawData == null ? Colors.Black : ChannelColor(ch, (int)_rawData.R, (int)_rawData.C);
        }

        private static (byte R, byte G, byte B) HsvToRgb(double hue, double saturation, double value)
        {
            double c = value * saturation;
            double h = hue / 60;
            double x = c * (1 - Math.Abs(h % 2 - 1));
            (double r, double g, double b) = (int)Math.Floor(h) switch
            {
                0 => (c, x, 0.0),
                1 => (x, c, 0.0),
                2 => (0.0, c, x),
                3 => (0.0, x, c),
                4 => (x, 0.0, c),
                _ => (c, 0.0, x),
            };
            double m = value - c;
            return ((byte)Math.Round(255 * (r + m)), (byte)Math.Round(255 * (g + m)), (byte)Math.Round(255 * (b + m)));
        }

        private static void AddDots(Plot plot, List<double> xs, List<double> ys, Color color, float size)
        {
            if (xs.Count == 0) { return; }
            var dots = plot.Add.Scatter(xs.ToArray(), ys.ToArray());
            dots.LineWidth = 0;
            dots.MarkerSize = size;
            dots.Color = color;
        }

        /// <summary>
        /// Filter of the detector, if it detects in a filtered signal; null otherwise.
        /// </summary>
        private string? FilterName => (_detectedSpikes as ISignalFilter)?.FilterName;

        /// <summary>
        /// Samples to draw on the signal and waveform charts: filtered if the detector
        /// detects in a filtered signal, raw otherwise.
        /// </summary>
        private double[]? SignalValues(int ch, long start, int count)
        {
            if (_rawData == null) { return null; }
            if (_detectedSpikes is ISignalFilter filter && filter.FilterName.Length > 0)
            {
                return filter.GetFiltered(_rawData, ch, start, count);
            }
            return start <= int.MaxValue ? _rawData.GetValue(ch, (int)start, count) : null;
        }

        private IEnumerable<int> SpikesOf(int ch)
        {
            return _spikesByChannel.TryGetValue(ch, out var list) ? list : Enumerable.Empty<int>();
        }

        /// <summary>
        /// Samples before the peak, from the detector's pre/post peak relation.
        /// </summary>
        private int PreSamples(int size)
        {
            double ratio = _detectedSpikes?.PeekRelation ?? 0;
            if (!(ratio >= 0)) { return 0; }
            return Math.Clamp((int)Math.Round(size * ratio / (1 + ratio)), 0, size - 1);
        }
        #endregion
    }
}
