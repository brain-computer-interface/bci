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
        private readonly NumericUpDown _branches = Number(0, 100, 1, 0);
        private readonly NumericUpDown _dendrites = Number(0, 20, 0, 0);
        private readonly NumericUpDown _dendriteLength = Number(0, 5000, 0, 150);
        private readonly NumericUpDown _ais = Number(0, 200, 0, 0);
        private readonly NumericUpDown _velocitySpread = Number(0, 99, 0, 0);
        private readonly NumericUpDown _burstRate = Number(0, 10, 2, 0);
        private readonly NumericUpDown _burstMs = Number(1, 2000, 0, 100);
        private readonly NumericUpDown _burstSpikes = Number(0, 50, 1, 3);
        private readonly NumericUpDown _speed = Number(0, 100, 1, 1);
        private readonly Button _culture = new() { AutoSize = true, Text = "Culture..." };
        private readonly Button _noCulture = new() { AutoSize = true, Text = "None", Enabled = false };
        private readonly Label _cultureName = new() { AutoSize = true, Text = "Own firing (no culture)", Anchor = AnchorStyles.Left };
        private readonly Button _saveMorphology = new() { AutoSize = true, Text = "Save morphology...", Enabled = false };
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
            Add(table, "Axon branch points per mm", _branches);
            Add(table, "Dendrites per neuron", _dendrites);
            Add(table, "Dendrite length, µm", _dendriteLength);
            Add(table, "Axon initial segment, µm", _ais);
            Add(table, "Velocity spread, %", _velocitySpread);
            Add(table, "Network bursts per s", _burstRate);
            Add(table, "Burst length, ms", _burstMs);
            Add(table, "Spikes per neuron in a burst", _burstSpikes);
            var cultureButtons = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = new Padding(0), WrapContents = false };
            cultureButtons.Controls.Add(_culture);
            cultureButtons.Controls.Add(_noCulture);
            Add(table, "Firing of a saved culture", cultureButtons);
            Add(table, "Live: speed × real time (0 = fastest)", _speed);
            table.Controls.Add(_cultureName);
            table.SetColumnSpan(_cultureName, 2);
            _culture.Click += Culture_Click;
            _noCulture.Click += (s, e) => { CulturePath = null; SpreadChanged(); };
            _neurons.ValueChanged += (s, e) => SpreadChanged();
            SpreadChanged();
            table.Controls.Add(_recorded);
            table.SetColumnSpan(_recorded, 2);
            table.Controls.Add(_save);
            table.SetColumnSpan(_save, 2);
            _save.Click += Save_Click;
            table.Controls.Add(_saveMorphology);
            table.SetColumnSpan(_saveMorphology, 2);
            _saveMorphology.Click += SaveMorphology_Click;

            Controls.Add(table);
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
        }

        /// <summary>Live recording: real time times this; 0 for as fast as it can.</summary>
        public double LiveSpeed => (double)_speed.Value;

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
            BranchesPerMm = (double)_branches.Value,
            Dendrites = (int)_dendrites.Value,
            DendriteLengthUm = (double)_dendriteLength.Value,
            AisLengthUm = (double)_ais.Value,
            VelocitySpread = (double)_velocitySpread.Value / 100,
            BurstRateHz = (double)_burstRate.Value,
            BurstMs = (double)_burstMs.Value,
            BurstSpikes = (double)_burstSpikes.Value,
        };

        /// <summary>
        /// A saved culture whose neurons fire in the recording, at their places, or null for the
        /// simulator's own neurons (<see cref="SpikeSimulator.Record(SimulatorSettings, CultureNetwork, IProgress{int}?, CancellationToken)"/>).
        /// </summary>
        public string? CulturePath { get; private set; }

        private void Culture_Click(object? sender, EventArgs e)
        {
            using var dialog = new OpenFileDialog { Filter = "Culture (*.culture)|*.culture|All files (*.*)|*.*" };
            if (dialog.ShowDialog(this) != DialogResult.OK) { return; }
            try
            {
                CultureNetwork net = CultureNetwork.Load(dialog.FileName);
                CulturePath = dialog.FileName;
                _cultureName.Text = string.Format(CultureInfo.CurrentCulture, "{0}: {1}x{2} electrodes, {3:N0} neurons, {4} electrodes/ms",
                    Path.GetFileName(dialog.FileName), net.Rows, net.Cols, net.NeuronCount, net.Settings.VelocityElectrodesPerMs);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or System.Text.Json.JsonException)
            {
                MessageBox.Show(this, ex.Message, "Simulator", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            SpreadChanged();
        }

        /// <summary>
        /// Neurons per electrode, or the neurons over the array and their axons; with a culture,
        /// its array, neurons, firing and velocity.
        /// </summary>
        private void SpreadChanged()
        {
            bool culture = CulturePath != null;
            bool spread = culture || _neurons.Value > 0;
            _units.Enabled = !spread;
            foreach (NumericUpDown box in new[] { _pitch, _axonLength, _velocity, _axonAmplitude, _branches, _dendrites, _dendriteLength, _ais, _velocitySpread, _burstRate, _burstMs, _burstSpikes }) { box.Enabled = spread; }
            foreach (NumericUpDown box in new[] { _rows, _cols, _neurons, _rate, _velocity, _burstRate, _burstMs, _burstSpikes }) { box.Enabled = !culture; }
            _noCulture.Enabled = culture;
            if (!culture) { _cultureName.Text = "Own firing (no culture)"; }
        }

        /// <summary>Show the recording the application has opened and offer its spikes for saving.</summary>
        public void ShowRecorded(SimulatedRecording recording)
        {
            _recording = recording;
            _recorded.Text = string.Format(CultureInfo.CurrentCulture, "Recorded: {0:N0} spikes on {1} electrodes, {2:0.###} s.",
                recording.Truth.Count, recording.Settings.Channels, recording.Settings.DurationS);
            _save.Enabled = true;
            _saveMorphology.Enabled = recording.Neurons.Count > 0;
        }

        /// <summary>The true somata, axons and dendrites, for the reconstruction window to compare with.</summary>
        private void SaveMorphology_Click(object? sender, EventArgs e)
        {
            if (_recording == null) { return; }
            try
            {
                using var sfd = new SaveFileDialog { Filter = "Morphology (*.json)|*.json", FileName = "morphology.json" };
                if (sfd.ShowDialog(this) != DialogResult.OK) { return; }
                using var stream = File.Create(sfd.FileName);
                _recording.Morphology.Save(stream);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "Simulator", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void Save_Click(object? sender, EventArgs e)
        {
            if (_recording == null) { return; }
            try
            {
                using var sfd = new SaveFileDialog { Filter = "CSV files (*.csv)|*.csv", FileName = "ground_truth.csv" };
                if (sfd.ShowDialog(this) != DialogResult.OK) { return; }
                using var writer = new StreamWriter(sfd.FileName);
                SpikeCsv.Write(writer, _recording.TruthDescription, (int)_recording.C, _recording.SamplingRate,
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
                ? string.Format(CultureInfo.InvariantCulture, "{0} neurons over the array (pitch {1} um, axon {2} um at {3} m/s, {4} uV{5}{6}{7}{8}{9})",
                    s.Neurons, s.PitchUm, s.AxonLengthUm, s.VelocityMps, s.AxonAmplitudeUv,
                    s.BranchesPerMm > 0 ? string.Format(CultureInfo.InvariantCulture, ", {0} branch points/mm", s.BranchesPerMm) : "",
                    s.Dendrites > 0 ? string.Format(CultureInfo.InvariantCulture, ", {0} dendrites of {1} um", s.Dendrites, s.DendriteLengthUm) : "",
                    s.AisLengthUm > 0 ? string.Format(CultureInfo.InvariantCulture, ", initial segment {0} um", s.AisLengthUm) : "",
                    s.VelocitySpread > 0 ? string.Format(CultureInfo.InvariantCulture, ", velocity ±{0:0.##}", s.VelocitySpread) : "",
                    s.BurstRateHz > 0 ? string.Format(CultureInfo.InvariantCulture, ", network bursts {0}/s of {1} ms, {2} spikes each", s.BurstRateHz, s.BurstMs, s.BurstSpikes) : "")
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
