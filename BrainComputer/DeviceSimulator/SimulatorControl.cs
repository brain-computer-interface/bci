using System.Globalization;
using ControlsUI;

namespace DeviceSimulator
{
    /// <summary>
    /// Parameters of the simulator, and the ground truth of the last recording, which can be
    /// saved as a spike file and loaded in a spike detector's window to compare.
    /// </summary>
    internal sealed class SimulatorControl : UserControl
    {
        private readonly NumericUpDown _rows = Number(1, 64, 0, 4);
        private readonly NumericUpDown _cols = Number(1, 64, 0, 4);
        private readonly NumericUpDown _fs = Number(1000, 100000, 0, 20000);
        private readonly NumericUpDown _duration = Number(0.1m, 3600, 1, 10);
        private readonly NumericUpDown _units = Number(0, 10, 0, 2);
        private readonly NumericUpDown _types = Number(0, SpikeSimulator.TypeCount, 0, 0);
        private readonly NumericUpDown _rate = Number(0, 200, 1, 5);
        private readonly NumericUpDown _amplitude = Number(0, 4000, 0, 120);
        private readonly NumericUpDown _noise = Number(0, 1000, 1, 10);
        private readonly NumericUpDown _lfp = Number(0, 2000, 0, 40);
        private readonly NumericUpDown _seed = Number(0, int.MaxValue, 0, 1);
        private readonly NumericUpDown _neurons = Number(0, 500, 0, 0);
        private readonly NumericUpDown _pitch = Number(1, 1000, 1, 42);
        private readonly NumericUpDown _axonLength = Number(0, 20000, 0, 1000);
        private readonly NumericUpDown _velocity = Number(0.01m, 100, 2, 0.4m);
        private readonly NumericUpDown _axonAmplitude = Number(0, 1000, 0, 20);
        private readonly Label _recorded = new() { AutoSize = true, Text = "Not recorded yet." };
        private readonly Button _save = new() { AutoSize = true, Text = "Save ground truth...", Enabled = false };
        private SimulatedRecording? _recording;

        public SimulatorControl()
        {
            var table = new TableLayoutPanel
            {
                ColumnCount = 2,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                // Not docked: an auto-sized control takes its size from undocked children
                // only (docked to its 0 width, the parameters were not shown).
                Location = new Point(0, 0),
                Padding = new Padding(3),
            };
            table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            Add(table, "Rows", _rows);
            Add(table, "Columns", _cols);
            Add(table, "Sampling rate, Hz", _fs);
            Add(table, "Duration, s", _duration);
            Add(table, "Neurons per electrode", _units);
            Add(table, "Neuron kinds (0 = random)", _types);
            Add(table, "Firing rate, Hz", _rate);
            Add(table, "Spike amplitude, µV", _amplitude);
            Add(table, "Noise RMS, µV", _noise);
            Add(table, "LFP amplitude, µV", _lfp);
            Add(table, "Seed", _seed);
            Add(table, "Neurons over the array (0 = per electrode)", _neurons);
            Add(table, "Electrode pitch, µm", _pitch);
            Add(table, "Axon length, µm", _axonLength);
            Add(table, "Conduction velocity, m/s", _velocity);
            Add(table, "Axon spike amplitude, µV", _axonAmplitude);
            _neurons.ValueChanged += (s, e) => SpreadChanged();
            SpreadChanged();
            table.Controls.Add(_recorded);
            table.SetColumnSpan(_recorded, 2);
            table.Controls.Add(_save);
            table.SetColumnSpan(_save, 2);
            _save.Click += Save_Click;

            Controls.Add(table);
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
        }

        /// <summary>Settings as entered.</summary>
        public SimulatorSettings ReadSettings() => new()
        {
            Rows = (int)_rows.Value,
            Cols = (int)_cols.Value,
            SamplingRate = (double)_fs.Value,
            DurationS = (double)_duration.Value,
            UnitsPerChannel = (int)_units.Value,
            NeuronTypes = (int)_types.Value,
            FiringRateHz = (double)_rate.Value,
            SpikeAmplitudeUv = (double)_amplitude.Value,
            NoiseRmsUv = (double)_noise.Value,
            LfpAmplitudeUv = (double)_lfp.Value,
            Seed = (int)_seed.Value,
            Neurons = (int)_neurons.Value,
            PitchUm = (double)_pitch.Value,
            AxonLengthUm = (double)_axonLength.Value,
            VelocityMps = (double)_velocity.Value,
            AxonAmplitudeUv = (double)_axonAmplitude.Value,
        };

        /// <summary>Neurons per electrode, or the neurons over the array and their axons.</summary>
        private void SpreadChanged()
        {
            bool spread = _neurons.Value > 0;
            _units.Enabled = !spread;
            foreach (NumericUpDown box in new[] { _pitch, _axonLength, _velocity, _axonAmplitude }) { box.Enabled = spread; }
        }

        /// <summary>Show the recording the application has opened and offer its spikes for saving.</summary>
        public void ShowRecorded(SimulatedRecording recording)
        {
            _recording = recording;
            _recorded.Text = string.Format(CultureInfo.CurrentCulture, "Recorded: {0:N0} spikes on {1} electrodes, {2:0.###} s.",
                recording.Truth.Count, recording.Settings.Channels, recording.Settings.DurationS);
            _save.Enabled = true;
        }

        private void Save_Click(object? sender, EventArgs e)
        {
            if (_recording == null) { return; }
            try
            {
                using var sfd = new SaveFileDialog { Filter = "CSV files (*.csv)|*.csv", FileName = "ground_truth.csv" };
                if (sfd.ShowDialog(this) != DialogResult.OK) { return; }
                using var writer = new StreamWriter(sfd.FileName);
                SpikeCsv.Write(writer, Comment(_recording.Settings), (int)_recording.C, _recording.SamplingRate,
                    _recording.Truth.Channels, _recording.Truth.Peaks, _recording.Truth.Units, _recording.Truth.Types);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "Simulator", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        /// <summary>Comment line of a ground-truth file.</summary>
        internal static string Comment(SimulatorSettings s) => string.Format(CultureInfo.InvariantCulture,
            "Simulator ground truth: {0}x{1} electrodes, {2} Hz, {3} s, {4} at {5} Hz, " +
            "amplitude {6} uV, noise {7} uV RMS, LFP {8} uV, seed {9}{10}",
            s.Rows, s.Cols, s.SamplingRate, s.DurationS,
            s.Neurons > 0
                ? string.Format(CultureInfo.InvariantCulture, "{0} neurons over the array (pitch {1} um, axon {2} um at {3} m/s, {4} uV)",
                    s.Neurons, s.PitchUm, s.AxonLengthUm, s.VelocityMps, s.AxonAmplitudeUv)
                : $"{s.UnitsPerChannel} neurons/electrode",
            s.FiringRateHz, s.SpikeAmplitudeUv, s.NoiseRmsUv, s.LfpAmplitudeUv, s.Seed,
            s.NeuronTypes > 0 ? $", {s.NeuronTypes} neuron kinds" : "");

        private static NumericUpDown Number(decimal min, decimal max, int decimals, decimal value) => new()
        {
            Minimum = min,
            Maximum = max,
            DecimalPlaces = decimals,
            Value = value,
            Width = 100,
            TextAlign = HorizontalAlignment.Right,
        };

        private static void Add(TableLayoutPanel table, string label, Control box)
        {
            table.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left });
            table.Controls.Add(box);
        }
    }
}
