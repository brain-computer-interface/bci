using System.Globalization;
using NeuroInterfaces;

namespace DeviceSimulator
{
    /// <summary>What a simulated culture is made of. Distances in electrodes, times in ms.</summary>
    public sealed record CultureSettings
    {
        /// <summary>Electrode rows.</summary>
        public int Rows { get; init; } = 16;

        /// <summary>Electrode columns.</summary>
        public int Cols { get; init; } = 16;

        /// <summary>Neurons, spread evenly over the array and its layers.</summary>
        public int Neurons { get; init; } = 1000;

        /// <summary>
        /// Layers of neurons stacked over the array, the lowest on it. Electrodes see and
        /// stimulate the neurons near them, so mostly those of the lowest layer; the layers
        /// above are hidden, as in a thick culture or an organoid.
        /// </summary>
        public int Layers { get; init; } = 1;

        /// <summary>Height between layers, electrodes.</summary>
        public double LayerSpacingElectrodes { get; init; } = 1;

        /// <summary>A neuron's targets lie this far above or below it (Gaussian σ), electrodes; with one layer unused.</summary>
        public double VerticalSpreadElectrodes { get; init; } = 1;

        /// <summary>Share of excitatory neurons; the rest inhibit.</summary>
        public double ExcitatoryShare { get; init; } = 0.8;

        /// <summary>Synapses each neuron makes.</summary>
        public int SynapsesPerNeuron { get; init; } = 100;

        /// <summary>An excitatory neuron's targets lie around it, this far on average (Gaussian σ), electrodes.</summary>
        public double SpreadElectrodes { get; init; } = 4;

        /// <summary>An inhibitory neuron's targets, excitatory only, lie this far (σ), electrodes.</summary>
        public double InhibitorySpreadElectrodes { get; init; } = 2;

        /// <summary>
        /// Axonal conduction velocity, electrodes per ms: the delay of a synapse is 1 ms plus its distance over it.
        /// 10 at a 42 µm pitch is 0.42 m/s, as in cultured neurons (0.3–0.5 m/s); 1 was 0.04 m/s, and its
        /// axons, recorded, took ~24 ms, beyond the window morphology looks in. Saved cultures keep their own.
        /// </summary>
        public double VelocityElectrodesPerMs { get; init; } = 10;

        /// <summary>Longest delay of a synapse, ms.</summary>
        public int MaxDelayMs { get; init; } = 20;

        /// <summary>Starting weight of an excitatory synapse (Izhikevich units).</summary>
        public double InitialWeight { get; init; } = 8;

        /// <summary>Largest weight of an excitatory synapse.</summary>
        public double MaxWeight { get; init; } = 14;

        /// <summary>Weight of an inhibitory synapse.</summary>
        public double InhibitoryWeight { get; init; } = -5;

        /// <summary>
        /// Short-term depression (Tsodyks–Markram): each spike of a neuron uses this part of
        /// its synapses' resources, and a spike passes on its weight times what is left. 0: none.
        /// </summary>
        public double DepressionUse { get; init; } = 0.6;

        /// <summary>Short-term depression: the resources come back with this time constant, ms.</summary>
        public double DepressionRecoveryMs { get; init; } = 2000;

        /// <summary>
        /// Slow (NMDA-like) excitation: besides its 1 ms kick, a spike over an excitatory synapse
        /// adds this part of what it passes on to a current that fades with <see cref="NmdaTauMs"/>
        /// and is blocked by magnesium at rest, so it drives a neuron only while it is depolarised
        /// (Jahr–Stevens, 1 mM). It keeps a burst going after its first wave: a model of the long,
        /// self-sustained events of an epileptic culture. 0: none.
        /// </summary>
        public double NmdaRatio { get; init; }

        /// <summary>Slow excitation: its current fades with this time constant, ms.</summary>
        public double NmdaTauMs { get; init; } = 100;

        /// <summary>
        /// Slow (GABA-like) inhibition: besides its 1 ms kick, a spike over an inhibitory synapse
        /// adds this part of what it passes on to a current that fades with <see cref="GabaTauMs"/>.
        /// It lets inhibition hold a burst back over its course, as fast-spiking interneurons do; weakened,
        /// it is a model of the lost inhibition of Dravet syndrome. 0: none.
        /// </summary>
        public double GabaRatio { get; init; }

        /// <summary>Slow inhibition: its current fades with this time constant, ms.</summary>
        public double GabaTauMs { get; init; } = 20;

        /// <summary>How excitatory synapses change.</summary>
        public PlasticityRule Plasticity { get; init; } = PlasticityRule.Stdp;

        /// <summary>
        /// STDP: depression over potentiation for spikes the same time apart. Izhikevich (2006)
        /// uses 1.2 to keep his network from running away; here short-term depression does that,
        /// and with 1.2 the weights sink until the culture falls silent. With 1 it keeps bursting.
        /// </summary>
        public double StdpDepressionRatio { get; init; } = 1;

        /// <summary>STDP: weight change of a pre- and postsynaptic spike at the same time (Izhikevich 2006: 0.1).</summary>
        public double StdpAmplitude { get; init; } = 0.1;

        /// <summary>
        /// STDP: the change gathered in a second is added to the weight at its end, and this part
        /// of it is kept for the next second (Izhikevich 2006: 0.9, so each pair of spikes counts
        /// about 10 times over). 0: once.
        /// </summary>
        public double StdpCarryOver { get; init; } = 0.9;

        /// <summary>STDP: every excitatory weight grows by this much a second whatever the spikes (Izhikevich 2006: 0.01).</summary>
        public double StdpDriftPerSecond { get; init; } = 0.01;

        /// <summary>
        /// Rewarded STDP: how long a synapse stays eligible after its spikes' timing has marked it, ms.
        /// </summary>
        public double EligibilityMs { get; init; } = 1000;

        /// <summary>Rewarded STDP: weight change for a reward of 1 on a synapse its timing has fully marked.</summary>
        public double RewardGain { get; init; } = 5;

        /// <summary>Random input: each neuron is kicked this often, Hz.</summary>
        public double BackgroundHz { get; init; } = 1;

        /// <summary>Current of a random kick.</summary>
        public double BackgroundCurrent { get; init; } = 20;

        /// <summary>Current a pulse gives a neuron right at its electrode; it falls off with distance.</summary>
        public double StimulusCurrent { get; init; } = 30;

        /// <summary>A pulse's current falls to half at this distance, electrodes.</summary>
        public double StimulusRadiusElectrodes { get; init; } = 1;

        /// <summary>An electrode sees the spikes of neurons within this distance, electrodes.</summary>
        public double DetectRadiusElectrodes { get; init; } = 0.4;

        /// <summary>After a pulse no electrode sees anything for this long (its artefact), ms.</summary>
        public int BlankMs { get; init; } = 2;

        /// <summary>Seed: equal settings give equal cultures.</summary>
        public int Seed { get; init; } = 1;

        /// <summary>Throw if a setting is out of range.</summary>
        public void Validate()
        {
            Check(Rows is >= 1 and <= 64 && Cols is >= 1 and <= 64, "Rows and columns must be 1..64.");
            Check(Neurons is >= 2 and <= 20000, "Neurons must be 2..20000.");
            Check(Layers is >= 1 and <= 10, "Layers must be 1..10.");
            Check(LayerSpacingElectrodes > 0 && VerticalSpreadElectrodes > 0, "Layer spacing and vertical spread must be positive.");
            Check(ExcitatoryShare is > 0 and <= 1, "Excitatory share must be in (0, 1].");
            Check(SynapsesPerNeuron >= 1 && SynapsesPerNeuron < Neurons, "Synapses per neuron must be 1..neurons − 1.");
            Check(SpreadElectrodes > 0 && InhibitorySpreadElectrodes > 0, "Spreads must be positive.");
            Check(VelocityElectrodesPerMs > 0, "Velocity must be positive.");
            Check(MaxDelayMs is >= 1 and <= 100, "Longest delay must be 1..100 ms.");
            Check(InitialWeight >= 0 && MaxWeight >= InitialWeight, "Weights: 0 ≤ initial ≤ largest.");
            Check(InhibitoryWeight <= 0, "Inhibitory weight must not be positive.");
            Check(BackgroundHz is >= 0 and <= 1000, "Background rate must be 0..1000 Hz.");
            Check(StimulusRadiusElectrodes > 0 && DetectRadiusElectrodes > 0, "Radii must be positive.");
            Check(BlankMs >= 0, "Blanking must not be negative.");
            Check(EligibilityMs > 0 && RewardGain >= 0, "Eligibility and reward gain must be positive.");
            Check(StdpDepressionRatio >= 0, "STDP depression ratio must not be negative.");
            Check(StdpAmplitude >= 0 && StdpCarryOver is >= 0 and < 1, "STDP amplitude must not be negative, its carry-over 0..1 (exclusive).");
            Check(DepressionUse is >= 0 and < 1 && DepressionRecoveryMs > 0, "Depression: use must be 0..1 (exclusive), recovery positive.");
            Check(NmdaRatio >= 0 && NmdaTauMs > 0, "Slow excitation: ratio must not be negative, its time constant positive.");
            Check(GabaRatio >= 0 && GabaTauMs > 0, "Slow inhibition: ratio must not be negative, its time constant positive.");
        }

        private static void Check(bool ok, string message)
        {
            if (!ok) { throw new ArgumentException(message); }
        }

        /// <summary>Electrode pitch the defaults are set for, µm (a 3Brain HD-MEA).</summary>
        public const double DefaultPitchUm = 42;

        /// <summary>
        /// The same culture over an array of another pitch: the lengths in electrodes (spreads,
        /// stimulus and detection radii, conduction velocity) rescaled so that they stay the same
        /// in µm, and the neurons so that their density stays the same. These settings are taken
        /// to be for <paramref name="fromPitchUm"/>. On a sparse array such as CL1's (8 × 8,
        /// 200 µm), an electrode then sees a few neurons and a pulse excites those near it, as on
        /// a real one; the defaults at 8 × 8 would stretch a neuron's axon over the whole array.
        /// </summary>
        public CultureSettings AtPitch(double pitchUm, double fromPitchUm = DefaultPitchUm)
        {
            Check(pitchUm > 0 && fromPitchUm > 0, "Pitch must be positive.");
            double k = fromPitchUm / pitchUm;
            return this with
            {
                Neurons = (int)Math.Round(Neurons / (k * k)),
                SpreadElectrodes = SpreadElectrodes * k,
                InhibitorySpreadElectrodes = InhibitorySpreadElectrodes * k,
                VerticalSpreadElectrodes = VerticalSpreadElectrodes * k,
                LayerSpacingElectrodes = LayerSpacingElectrodes * k,
                StimulusRadiusElectrodes = StimulusRadiusElectrodes * k,
                DetectRadiusElectrodes = DetectRadiusElectrodes * k,
                VelocityElectrodesPerMs = VelocityElectrodesPerMs * k,
            };
        }

        /// <inheritdoc />
        public override string ToString() => string.Format(CultureInfo.InvariantCulture,
            "{0} neurons ({1:P0} excitatory) over {2}×{3} electrodes in {6} layer(s), {4} synapses each, {5}",
            Neurons, ExcitatoryShare, Rows, Cols, SynapsesPerNeuron,
            Plasticity switch { PlasticityRule.Stdp => "STDP", PlasticityRule.RewardedStdp => "rewarded STDP", _ => "fixed weights" }, Layers);
    }

    /// <summary>How the excitatory synapses of a simulated culture change.</summary>
    public enum PlasticityRule
    {
        /// <summary>They do not.</summary>
        None,

        /// <summary>By the timing of their spikes (STDP), as in Izhikevich (2006).</summary>
        Stdp,

        /// <summary>
        /// STDP marks a synapse eligible, and only a reward changes it, by the reward times
        /// how eligible it still is (Izhikevich 2007). A model of a culture that can learn by
        /// construction, to check that the measures of learning see it: a living culture
        /// cannot be given a reward, only pulses.
        /// </summary>
        RewardedStdp,
    }

    /// <summary>
    /// A simulated culture over an electrode array, recorded and stimulated as it runs, in steps
    /// of 1 ms. Neurons after Izhikevich (2003): regular spiking excitatory and fast spiking
    /// inhibitory ones, connected locally with delays that grow with distance; excitatory
    /// synapses learn by spike-timing-dependent plasticity as in Izhikevich (2006), each
    /// change applied once a second. A random kick now and then keeps the culture active. An
    /// electrode sees the spikes of the neurons close to it and stimulates those around it;
    /// after a pulse nothing is seen for <see cref="CultureSettings.BlankMs"/>.
    /// </summary>
    public sealed class CultureNetwork : IClosedLoop
    {
        private const double TauMs = 20;

        private readonly CultureSettings _s;
        private Random _rnd;
        private readonly int _n, _excitatory;
        private readonly double[] _v, _u, _a, _d, _input;
        private readonly long[] _lastSpike;
        // Synapses grouped by their neuron: those of i are _from[i].._from[i + 1].
        private readonly int[] _from, _target, _delay;
        private readonly double[] _weight, _change;
        private readonly long[] _lastArrival, _changedAt;
        private readonly int[][] _incoming;
        // Spikes on their way: synapse and the part of its weight the spike carries.
        private readonly List<(int Syn, float Part)>[] _arriving;
        private readonly double[] _resources;
        // Slow excitation of each neuron, before the magnesium block.
        private readonly double[] _nmda;
        // Slow inhibition of each neuron (negative).
        private readonly double[] _gaba;
        private readonly int[] _channelOf;
        private readonly (int Neuron, double Current)[][] _stimulated;
        private readonly List<int> _pending = new();
        private long _blankUntil = long.MinValue;

        /// <summary>Make the culture.</summary>
        public CultureNetwork(CultureSettings s)
        {
            s.Validate();
            _s = s;
            _rnd = new Random(s.Seed);
            _n = s.Neurons;
            _excitatory = Math.Max(1, (int)Math.Round(s.ExcitatoryShare * _n));
            Rows = s.Rows;
            Cols = s.Cols;

            // Positions in electrode units: electrode r, c at row r, column c; neurons over the whole array.
            // Height above the array: layer times spacing.
            Row = new double[_n];
            Col = new double[_n];
            Height = new double[_n];
            for (int i = 0; i < _n; ++i)
            {
                Row[i] = _rnd.NextDouble() * Rows - 0.5;
                Col[i] = _rnd.NextDouble() * Cols - 0.5;
                if (s.Layers > 1) { Height[i] = _rnd.Next(s.Layers) * s.LayerSpacingElectrodes; }
            }

            _v = new double[_n];
            _u = new double[_n];
            _a = new double[_n];
            _d = new double[_n];
            _input = new double[_n];
            _lastSpike = Enumerable.Repeat(long.MinValue / 2, _n).ToArray();
            for (int i = 0; i < _n; ++i)
            {
                bool exc = i < _excitatory;
                _a[i] = exc ? 0.02 : 0.1;
                _d[i] = exc ? 8 : 2;
                _v[i] = -65;
                _u[i] = 0.2 * _v[i];
            }

            // Synapses: targets drawn near the neuron, no self, no repeats.
            int m = s.SynapsesPerNeuron;
            _from = new int[_n + 1];
            _target = new int[_n * m];
            _delay = new int[_n * m];
            _weight = new double[_n * m];
            _change = new double[_n * m];
            _lastArrival = Enumerable.Repeat(long.MinValue / 2, _n * m).ToArray();
            _changedAt = new long[_n * m];
            var incoming = Enumerable.Range(0, _n).Select(_ => new List<int>()).ToArray();
            var chosen = new HashSet<int>();
            for (int i = 0; i < _n; ++i)
            {
                _from[i] = i * m;
                bool exc = i < _excitatory;
                double sigma = exc ? s.SpreadElectrodes : s.InhibitorySpreadElectrodes;
                int pool = exc ? _n : _excitatory;
                chosen.Clear();
                for (int k = 0; k < m; ++k)
                {
                    int j = NearTarget(i, sigma, pool, chosen);
                    chosen.Add(j);
                    int syn = i * m + k;
                    _target[syn] = j;
                    double dist = Math.Sqrt(Distance2(i, Row[j], Col[j], Height[j]));
                    _delay[syn] = exc ? Math.Min(s.MaxDelayMs, 1 + (int)Math.Round(dist / s.VelocityElectrodesPerMs)) : 1;
                    _weight[syn] = exc ? s.InitialWeight : s.InhibitoryWeight;
                    incoming[j].Add(syn);
                }
            }
            _from[_n] = _n * m;
            _incoming = incoming.Select(l => l.ToArray()).ToArray();
            _arriving = Enumerable.Range(0, s.MaxDelayMs + 1).Select(_ => new List<(int, float)>()).ToArray();
            _resources = Enumerable.Repeat(1.0, _n).ToArray();
            _nmda = new double[_n];
            _gaba = new double[_n];

            // Which electrode sees each neuron, and which neurons each electrode stimulates.
            _channelOf = new int[_n];
            for (int i = 0; i < _n; ++i)
            {
                int r = (int)Math.Round(Row[i]), c = (int)Math.Round(Col[i]);
                r = Math.Clamp(r, 0, Rows - 1);
                c = Math.Clamp(c, 0, Cols - 1);
                double dist = Math.Sqrt(Distance2(i, r, c, 0));
                _channelOf[i] = dist <= s.DetectRadiusElectrodes ? r * Cols + c : -1;
            }
            double reach = 3 * s.StimulusRadiusElectrodes;
            _stimulated = new (int, double)[Rows * Cols][];
            for (int ch = 0; ch < _stimulated.Length; ++ch)
            {
                int r = ch / Cols, c = ch % Cols;
                var list = new List<(int, double)>();
                for (int i = 0; i < _n; ++i)
                {
                    double d2 = Distance2(i, r, c, 0);
                    if (d2 <= reach * reach)
                    {
                        list.Add((i, s.StimulusCurrent / (1 + d2 / (s.StimulusRadiusElectrodes * s.StimulusRadiusElectrodes))));
                    }
                }
                _stimulated[ch] = list.ToArray();
            }
        }

        /// <summary>A target within reach of neuron <paramref name="i"/>: Gaussian offset, nearest neuron to it.</summary>
        private int NearTarget(int i, double sigma, int pool, HashSet<int> chosen)
        {
            for (int attempt = 0; attempt < 50; ++attempt)
            {
                double r = Row[i] + sigma * Gaussian(), c = Col[i] + sigma * Gaussian();
                double h = _s.Layers > 1 ? Height[i] + _s.VerticalSpreadElectrodes * Gaussian() : 0;
                int best = -1;
                double bestD = double.MaxValue;
                // A few candidates at random; the nearest of them to the drawn place.
                for (int k = 0; k < 16; ++k)
                {
                    int j = _rnd.Next(pool);
                    double d = Distance2(j, r, c, h);
                    if (d < bestD) { bestD = d; best = j; }
                }
                if (best != i && !chosen.Contains(best)) { return best; }
            }
            int any;
            do { any = _rnd.Next(pool); } while (any == i || chosen.Contains(any));
            return any;
        }

        /// <summary>Squared distance of neuron <paramref name="i"/> from a place, electrodes².</summary>
        private double Distance2(int i, double row, double col, double height) =>
            (Row[i] - row) * (Row[i] - row) + (Col[i] - col) * (Col[i] - col) + (Height[i] - height) * (Height[i] - height);

        private double Gaussian()
        {
            double u1 = 1 - _rnd.NextDouble(), u2 = _rnd.NextDouble();
            return Math.Sqrt(-2 * Math.Log(u1)) * Math.Cos(2 * Math.PI * u2);
        }

        /// <summary>Settings.</summary>
        public CultureSettings Settings => _s;

        /// <inheritdoc />
        public int Rows { get; }

        /// <inheritdoc />
        public int Cols { get; }

        /// <inheritdoc />
        public long TimeMs { get; private set; }

        /// <summary>Row of each neuron, electrodes.</summary>
        public double[] Row { get; }

        /// <summary>Column of each neuron, electrodes.</summary>
        public double[] Col { get; }

        /// <summary>Height of each neuron above the array, electrodes: 0 on the lowest layer.</summary>
        public double[] Height { get; }

        /// <summary>Layer of a neuron, 0 the lowest.</summary>
        public int LayerOf(int neuron) => (int)Math.Round(Height[neuron] / _s.LayerSpacingElectrodes);

        /// <summary>Neurons; the first <see cref="Excitatory"/> excite.</summary>
        public int NeuronCount => _n;

        /// <summary>Excitatory neurons.</summary>
        public int Excitatory => _excitatory;

        /// <summary>Electrode that sees a neuron, -1 for none.</summary>
        public int ChannelOf(int neuron) => _channelOf[neuron];

        /// <summary>Spikes of every neuron so far (seen or not).</summary>
        public long TotalSpikes { get; private set; }

        /// <summary>
        /// Called on every spike of every neuron, seen by an electrode or not, blanked or not:
        /// the neuron and the time, ms. For a recording of the culture's whole activity
        /// (<see cref="SpikeSimulator.Record(SimulatorSettings, CultureNetwork, IProgress{int}?, CancellationToken)"/>).
        /// </summary>
        public Action<int, long>? NeuronFired { get; set; }

        /// <summary>
        /// Mean weight of the excitatory synapses from neurons seen by <paramref name="from"/>
        /// electrodes to neurons seen by <paramref name="to"/> electrodes, or near them: the
        /// truth a learnt pathway is checked against; NaN without such synapses.
        /// </summary>
        public double MeanWeight(ISet<int> from, ISet<int> to)
        {
            double sum = 0;
            int count = 0;
            for (int i = 0; i < _excitatory; ++i)
            {
                if (_channelOf[i] < 0 || !from.Contains(_channelOf[i])) { continue; }
                for (int syn = _from[i]; syn < _from[i + 1]; ++syn)
                {
                    int j = _target[syn];
                    if (_channelOf[j] >= 0 && to.Contains(_channelOf[j])) { sum += _weight[syn]; ++count; }
                }
            }
            return count == 0 ? double.NaN : sum / count;
        }

        /// <summary>
        /// Mean weight of the excitatory synapses from neurons that <paramref name="from"/>
        /// accepts to neurons that <paramref name="to"/> accepts, seen or not; NaN without such synapses.
        /// </summary>
        public double MeanWeight(Func<int, bool> from, Func<int, bool> to)
        {
            double sum = 0;
            int count = 0;
            for (int i = 0; i < _excitatory; ++i)
            {
                if (!from(i)) { continue; }
                for (int syn = _from[i]; syn < _from[i + 1]; ++syn)
                {
                    if (to(_target[syn])) { sum += _weight[syn]; ++count; }
                }
            }
            return count == 0 ? double.NaN : sum / count;
        }

        /// <summary>Mean weight of all excitatory synapses.</summary>
        public double MeanExcitatoryWeight => _weight.Take(_excitatory * _s.SynapsesPerNeuron).Average();

        /// <inheritdoc />
        public void Stimulate(IReadOnlyCollection<int> channels)
        {
            foreach (int ch in channels)
            {
                if (ch < 0 || ch >= Rows * Cols) { throw new ArgumentOutOfRangeException(nameof(channels), $"No electrode {ch}."); }
                _pending.Add(ch);
            }
        }

        /// <summary>
        /// A pulse that reaches only the inhibitory neurons around these electrodes, as light does
        /// interneurons made to carry an opsin (optogenetics): the current of an electrical pulse,
        /// at the start of the next step, but no artefact, so nothing is blanked. Not part of
        /// <see cref="IClosedLoop"/>: an electrode cannot choose its neurons.
        /// </summary>
        public void StimulateInhibitory(IReadOnlyCollection<int> channels)
        {
            foreach (int ch in channels)
            {
                if (ch < 0 || ch >= Rows * Cols) { throw new ArgumentOutOfRangeException(nameof(channels), $"No electrode {ch}."); }
                // Kept with the electrical pulses, as the complement of the electrode.
                _pending.Add(~ch);
            }
        }

        /// <inheritdoc />
        public IReadOnlyList<ElectrodeSpike> Advance(int ms)
        {
            var seen = new List<ElectrodeSpike>();
            for (int k = 0; k < ms; ++k) { Step(seen); }
            return seen;
        }

        private void Step(List<ElectrodeSpike> seen)
        {
            long t = TimeMs;
            Array.Clear(_input);
            double kick = _s.BackgroundHz / 1000;
            if (kick > 0)
            {
                // About n·kick neurons, at random.
                int count = Poisson(_n * kick);
                for (int k = 0; k < count; ++k) { _input[_rnd.Next(_n)] += _s.BackgroundCurrent; }
            }
            if (_pending.Count > 0)
            {
                bool electrical = false;
                foreach (int pending in _pending)
                {
                    if (pending >= 0)
                    {
                        electrical = true;
                        foreach ((int i, double current) in _stimulated[pending]) { _input[i] += current; }
                    }
                    else
                    {
                        foreach ((int i, double current) in _stimulated[~pending]) { if (i >= _excitatory) { _input[i] += current; } }
                    }
                }
                _pending.Clear();
                if (electrical) { _blankUntil = t + _s.BlankMs; }
            }

            // Spikes arriving now.
            List<(int Syn, float Part)> now = _arriving[t % _arriving.Length];
            int excitatorySynapses = _excitatory * _s.SynapsesPerNeuron;
            bool slow = _s.NmdaRatio > 0, slowInhibition = _s.GabaRatio > 0;
            foreach ((int syn, float part) in now)
            {
                int j = _target[syn];
                _input[j] += _weight[syn] * part;
                if (syn < excitatorySynapses) { if (slow) { _nmda[j] += _s.NmdaRatio * _weight[syn] * part; } }
                else if (slowInhibition) { _gaba[j] += _s.GabaRatio * _weight[syn] * part; }
                if (_s.Plasticity != PlasticityRule.None && syn < _excitatory * _s.SynapsesPerNeuron)
                {
                    // Arriving after the target fired: depression.
                    Change(syn, -_s.StdpAmplitude * _s.StdpDepressionRatio * Math.Exp(-(t - _lastSpike[j]) / TauMs), t);
                    _lastArrival[syn] = t;
                }
            }
            now.Clear();

            double fade = slow ? Math.Exp(-1 / _s.NmdaTauMs) : 0;
            double fadeInhibition = slowInhibition ? Math.Exp(-1 / _s.GabaTauMs) : 0;
            for (int i = 0; i < _n; ++i)
            {
                double v = _v[i], u = _u[i], input = _input[i];
                if (slow && _nmda[i] > 1e-6)
                {
                    // Magnesium block at 1 mM (Jahr & Stevens 1990): ~6% open at rest, most near 0 mV.
                    input += _nmda[i] / (1 + Math.Exp(-0.062 * v) / 3.57);
                    _nmda[i] *= fade;
                }
                if (slowInhibition && _gaba[i] < -1e-6)
                {
                    input += _gaba[i];
                    _gaba[i] *= fadeInhibition;
                }
                // Two half steps for v, as Izhikevich does, for stability.
                v += 0.5 * (0.04 * v * v + 5 * v + 140 - u + input);
                v += 0.5 * (0.04 * v * v + 5 * v + 140 - u + input);
                u += _a[i] * (0.2 * v - u);
                if (v >= 30)
                {
                    v = -65;
                    u += _d[i];
                    Fired(i, t, seen);
                }
                _v[i] = v;
                _u[i] = u;
            }

            ++TimeMs;
            if (_s.Plasticity == PlasticityRule.Stdp && TimeMs % 1000 == 0)
            {
                int plastic = _excitatory * _s.SynapsesPerNeuron;
                for (int syn = 0; syn < plastic; ++syn)
                {
                    _weight[syn] = Math.Clamp(_weight[syn] + _s.StdpDriftPerSecond + _change[syn], 0, _s.MaxWeight);
                    _change[syn] *= _s.StdpCarryOver;
                }
            }
        }

        private void Fired(int i, long t, List<ElectrodeSpike> seen)
        {
            // What the synapses have left, recovered since the last spike; this spike uses part of it.
            double part = 1;
            if (_s.DepressionUse > 0)
            {
                part = 1 - (1 - _resources[i]) * Math.Exp(-(t - _lastSpike[i]) / _s.DepressionRecoveryMs);
                _resources[i] = part * (1 - _s.DepressionUse);
            }
            _lastSpike[i] = t;
            ++TotalSpikes;
            NeuronFired?.Invoke(i, t);
            if (_channelOf[i] >= 0 && t >= _blankUntil) { seen.Add(new ElectrodeSpike(_channelOf[i], t)); }
            for (int syn = _from[i]; syn < _from[i + 1]; ++syn)
            {
                _arriving[(t + _delay[syn]) % _arriving.Length].Add((syn, (float)part));
            }
            if (_s.Plasticity != PlasticityRule.None)
            {
                // Spikes that arrived before this one: potentiation.
                int plastic = _excitatory * _s.SynapsesPerNeuron;
                foreach (int syn in _incoming[i])
                {
                    if (syn < plastic) { Change(syn, _s.StdpAmplitude * Math.Exp(-(t - _lastArrival[syn]) / TauMs), t); }
                }
            }
        }

        /// <summary>
        /// Learning planted by hand, for a positive control: the excitatory synapses from
        /// neurons within <paramref name="radius"/> electrodes of a <paramref name="from"/>
        /// electrode to neurons nearest to a <paramref name="to"/> electrode get
        /// <paramref name="delta"/> stronger, up to <paramref name="cap"/>. Not part of
        /// <see cref="IClosedLoop"/>: a living culture cannot be changed so.
        /// </summary>
        /// <returns>synapses changed</returns>
        public int Strengthen(IReadOnlyCollection<int> from, IReadOnlyCollection<int> to, double delta, double cap, double radius = 1)
        {
            var targets = new HashSet<int>(to);
            int changed = 0;
            for (int i = 0; i < _excitatory; ++i)
            {
                bool near = false;
                foreach (int ch in from)
                {
                    if (Distance2(i, ch / Cols, ch % Cols, 0) <= radius * radius) { near = true; break; }
                }
                if (!near) { continue; }
                for (int syn = _from[i]; syn < _from[i + 1]; ++syn)
                {
                    int j = _target[syn];
                    int ch = Math.Clamp((int)Math.Round(Row[j]), 0, Rows - 1) * Cols + Math.Clamp((int)Math.Round(Col[j]), 0, Cols - 1);
                    if (!targets.Contains(ch)) { continue; }
                    _weight[syn] = Math.Clamp(_weight[syn] + delta, 0, cap);
                    ++changed;
                }
            }
            return changed;
        }

        /// <summary>
        /// A timing change of a synapse: added to its change of this second (STDP), or to its
        /// eligibility, which fades (rewarded STDP).
        /// </summary>
        private void Change(int syn, double delta, long t)
        {
            if (_s.Plasticity == PlasticityRule.RewardedStdp)
            {
                _change[syn] = _change[syn] * Math.Exp(-(t - _changedAt[syn]) / _s.EligibilityMs) + delta;
                _changedAt[syn] = t;
            }
            else { _change[syn] += delta; }
        }

        /// <summary>
        /// Rewarded STDP only: every excitatory synapse changes by the reward times how eligible
        /// it still is. Not part of <see cref="IClosedLoop"/>: a living culture cannot be given one.
        /// </summary>
        public void Reward(double amount)
        {
            if (_s.Plasticity != PlasticityRule.RewardedStdp) { return; }
            long t = TimeMs;
            int plastic = _excitatory * _s.SynapsesPerNeuron;
            for (int syn = 0; syn < plastic; ++syn)
            {
                double eligible = _change[syn] * Math.Exp(-(t - _changedAt[syn]) / _s.EligibilityMs);
                _weight[syn] = Math.Clamp(_weight[syn] + _s.RewardGain * amount * eligible, 0, _s.MaxWeight);
            }
        }

        private const string FileMagic = "BCI-CULTURE";
        // 2: slow excitation saved after the pulses waiting; 3: then slow inhibition; 1 has neither.
        private const int FileVersion = 3;

        /// <summary>
        /// Save the culture as it is now: its settings, which rebuild its structure, and all that
        /// changes as it runs (weights, membranes, tired synapses, spikes on their way, time).
        /// </summary>
        public void Save(Stream stream)
        {
            using var w = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true);
            w.Write(FileMagic);
            w.Write(FileVersion);
            w.Write(System.Text.Json.JsonSerializer.Serialize(_s));
            w.Write(StructureHash());
            w.Write(TimeMs);
            w.Write(TotalSpikes);
            w.Write(_blankUntil);
            WriteArray(w, _v); WriteArray(w, _u); WriteArray(w, _resources); WriteArray(w, _lastSpike);
            WriteArray(w, _weight); WriteArray(w, _change); WriteArray(w, _lastArrival); WriteArray(w, _changedAt);
            w.Write(_arriving.Length);
            foreach (List<(int Syn, float Part)> slot in _arriving)
            {
                w.Write(slot.Count);
                foreach ((int syn, float part) in slot) { w.Write(syn); w.Write(part); }
            }
            w.Write(_pending.Count);
            foreach (int ch in _pending) { w.Write(ch); }
            WriteArray(w, _nmda);
            WriteArray(w, _gaba);
        }

        /// <summary>Save to a file.</summary>
        public void Save(string path)
        {
            using FileStream f = File.Create(path);
            Save(f);
        }

        /// <summary>
        /// A culture saved by <see cref="Save(Stream)"/>. Its structure is built again from its
        /// settings and checked against the saved one; its random input goes on from a new seed,
        /// so it continues as such a culture would, not spike for spike as if never saved.
        /// </summary>
        /// <exception cref="InvalidDataException">not such a file, or saved by a program that builds cultures otherwise</exception>
        public static CultureNetwork Load(Stream stream)
        {
            using var r = new BinaryReader(stream, System.Text.Encoding.UTF8, leaveOpen: true);
            if (r.ReadString() != FileMagic) { throw new InvalidDataException("Not a saved culture."); }
            int version = r.ReadInt32();
            if (version is < 1 or > FileVersion) { throw new InvalidDataException($"Saved culture of version {version}; this program reads 1..{FileVersion}."); }
            CultureSettings s = System.Text.Json.JsonSerializer.Deserialize<CultureSettings>(r.ReadString())
                ?? throw new InvalidDataException("The culture's settings are missing.");
            var net = new CultureNetwork(s);
            if (r.ReadInt64() != net.StructureHash())
            {
                throw new InvalidDataException("This culture was built differently when saved (another version of the simulator).");
            }
            net.TimeMs = r.ReadInt64();
            net.TotalSpikes = r.ReadInt64();
            net._blankUntil = r.ReadInt64();
            ReadArray(r, net._v); ReadArray(r, net._u); ReadArray(r, net._resources); ReadArray(r, net._lastSpike);
            ReadArray(r, net._weight); ReadArray(r, net._change); ReadArray(r, net._lastArrival); ReadArray(r, net._changedAt);
            if (r.ReadInt32() != net._arriving.Length) { throw new InvalidDataException("The saved spikes on their way do not fit."); }
            foreach (List<(int Syn, float Part)> slot in net._arriving)
            {
                int count = r.ReadInt32();
                for (int k = 0; k < count; ++k) { slot.Add((r.ReadInt32(), r.ReadSingle())); }
            }
            int pending = r.ReadInt32();
            for (int k = 0; k < pending; ++k) { net._pending.Add(r.ReadInt32()); }
            if (version >= 2) { ReadArray(r, net._nmda); }
            if (version >= 3) { ReadArray(r, net._gaba); }
            net._rnd = new Random(HashCode.Combine(s.Seed, net.TimeMs));
            return net;
        }

        /// <summary>Load from a file.</summary>
        public static CultureNetwork Load(string path)
        {
            using FileStream f = File.OpenRead(path);
            return Load(f);
        }

        /// <summary>A fingerprint of the wiring and placing, to tell whether a saved culture is rebuilt the same.</summary>
        private long StructureHash()
        {
            unchecked
            {
                long h = 1469598103934665603;
                void Mix(long x) { h = (h ^ x) * 1099511628211; }
                for (int syn = 0; syn < _target.Length; ++syn) { Mix(_target[syn]); Mix(_delay[syn]); }
                for (int i = 0; i < _n; ++i) { Mix(BitConverter.DoubleToInt64Bits(Row[i])); Mix(BitConverter.DoubleToInt64Bits(Col[i])); Mix(_channelOf[i]); }
                return h;
            }
        }

        private static void WriteArray(BinaryWriter w, double[] a) { w.Write(a.Length); foreach (double x in a) { w.Write(x); } }

        private static void WriteArray(BinaryWriter w, long[] a) { w.Write(a.Length); foreach (long x in a) { w.Write(x); } }

        private static void ReadArray(BinaryReader r, double[] a)
        {
            if (r.ReadInt32() != a.Length) { throw new InvalidDataException("A saved array does not fit the culture."); }
            for (int k = 0; k < a.Length; ++k) { a[k] = r.ReadDouble(); }
        }

        private static void ReadArray(BinaryReader r, long[] a)
        {
            if (r.ReadInt32() != a.Length) { throw new InvalidDataException("A saved array does not fit the culture."); }
            for (int k = 0; k < a.Length; ++k) { a[k] = r.ReadInt64(); }
        }

        private int Poisson(double mean)
        {
            if (mean > 30) { return Math.Max(0, (int)Math.Round(mean + Math.Sqrt(mean) * Gaussian())); }
            double limit = Math.Exp(-mean), p = _rnd.NextDouble();
            int k = 0;
            while (p > limit) { p *= _rnd.NextDouble(); ++k; }
            return k;
        }
    }
}
