using DeviceSimulator;
using NeuroInterfaces;

namespace CultureTraining.Seizures
{
    /// <summary>Which electrodes a responsive pulse goes to.</summary>
    public enum StimulusSite
    {
        /// <summary>Those that spiked in the bin the trigger fired in: where the burst is.</summary>
        Active,

        /// <summary>The whole array.</summary>
        Whole,
    }

    /// <summary>What a responsive pulse is.</summary>
    public enum StimulusKind
    {
        /// <summary>An electrical pulse: every neuron near the electrode, and an artefact.</summary>
        Electrical,

        /// <summary>Light on interneurons that carry an opsin: only the inhibitory neurons, no artefact.</summary>
        InhibitoryOnly,
    }

    /// <summary>
    /// Responsive stimulation, as a responsive neurostimulator does it: once a burst has lasted
    /// <see cref="TriggerMs"/>, a coin decides whether it gets a pulse train or a sham (nothing,
    /// but the trigger is kept), so that stimulated and sham bursts of the same culture can be
    /// compared.
    /// </summary>
    public sealed record ResponsiveSettings
    {
        /// <summary>A burst triggers once it has lasted this long, ms (a multiple of the bin).</summary>
        public int TriggerMs { get; init; } = 100;

        /// <summary>Share of the triggers that get the pulses; the rest are sham. 0: all sham.</summary>
        public double StimulatedShare { get; init; } = 0.5;

        /// <summary>Where the pulses go.</summary>
        public StimulusSite Site { get; init; } = StimulusSite.Active;

        /// <summary>What the pulses are.</summary>
        public StimulusKind Kind { get; init; } = StimulusKind.Electrical;

        /// <summary>Pulses in the train.</summary>
        public int Pulses { get; init; } = 1;

        /// <summary>Between the pulses of the train, ms.</summary>
        public int PulseIntervalMs { get; init; } = 10;

        /// <summary>The coin's seed.</summary>
        public int Seed { get; init; } = 1;

        /// <summary>Throw if a setting is out of range.</summary>
        public void Validate()
        {
            if (TriggerMs < BurstTracker.DefaultBinMs || TriggerMs % BurstTracker.DefaultBinMs != 0) { throw new ArgumentException($"Trigger must be a positive multiple of {BurstTracker.DefaultBinMs} ms."); }
            if (StimulatedShare is < 0 or > 1) { throw new ArgumentException("Stimulated share must be 0..1."); }
            if (Pulses < 1 || PulseIntervalMs < 1) { throw new ArgumentException("A train has at least one pulse, at least 1 ms apart."); }
        }
    }

    /// <summary>A trigger: when it fired, whether it was stimulated, and how long its burst lasted in the end.</summary>
    public sealed class TriggerRecord
    {
        /// <summary>When the trigger fired, ms of the culture.</summary>
        public long TimeMs { get; init; }

        /// <summary>Whether the burst got the pulses (false: sham).</summary>
        public bool Stimulated { get; init; }

        /// <summary>Electrodes pulsed (or that would have been).</summary>
        public int Electrodes { get; init; }

        /// <summary>How long the burst lasted, as seen; -1 while it goes on.</summary>
        public long BurstMs { get; internal set; } = -1;

        /// <summary>Whether the burst became a seizure-like event.</summary>
        public bool Seizure => BurstMs >= BurstStats.SeizureMs;
    }

    /// <summary>
    /// A culture under responsive stimulation, run millisecond by millisecond: its bursts are
    /// followed in 10 ms bins of the spikes the electrodes see, each that lasts long enough
    /// triggers once, and the coin's choice of pulses is delivered.
    /// </summary>
    public sealed class ResponsiveStimulator
    {
        private readonly CultureNetwork _net;
        private readonly ResponsiveSettings _s;
        private readonly Random _coin;
        private readonly HashSet<int> _bin = new();
        private readonly int[] _all;
        private int[] _train = Array.Empty<int>();
        private int _pulsesLeft;
        private long _nextPulse;
        private TriggerRecord? _open;
        private bool _triggered;

        /// <summary>Stimulate this culture so.</summary>
        public ResponsiveStimulator(CultureNetwork net, ResponsiveSettings settings)
        {
            settings.Validate();
            _net = net;
            _s = settings;
            _coin = new Random(settings.Seed);
            Tracker = new BurstTracker(net.Rows * net.Cols, BurstTracker.DefaultBinMs);
            _all = Enumerable.Range(0, net.Rows * net.Cols).ToArray();
        }

        /// <summary>The culture.</summary>
        public CultureNetwork Culture => _net;

        /// <summary>The bursts as followed.</summary>
        public BurstTracker Tracker { get; }

        /// <summary>The triggers so far.</summary>
        public List<TriggerRecord> Triggers { get; } = new();

        /// <summary>Pulses delivered so far (one per electrode and pulse counts once).</summary>
        public int PulsesDelivered { get; private set; }

        /// <summary>Called after each bin: the spikes seen in it and the electrodes spiking.</summary>
        public Action<IReadOnlyList<ElectrodeSpike>, int>? BinDone { get; set; }

        private readonly List<ElectrodeSpike> _binSpikes = new();

        /// <summary>Run for <paramref name="ms"/> milliseconds.</summary>
        public void Run(long ms)
        {
            for (long k = 0; k < ms; ++k) { Step(); }
        }

        /// <summary>One millisecond.</summary>
        public void Step()
        {
            long t = _net.TimeMs;
            if (_pulsesLeft > 0 && t >= _nextPulse)
            {
                if (_s.Kind == StimulusKind.Electrical) { _net.Stimulate(_train); }
                else { _net.StimulateInhibitory(_train); }
                --_pulsesLeft;
                ++PulsesDelivered;
                _nextPulse = t + _s.PulseIntervalMs;
            }
            foreach (ElectrodeSpike s in _net.Advance(1))
            {
                _bin.Add(s.Channel);
                _binSpikes.Add(s);
            }
            if (_net.TimeMs % Tracker.BinMs != 0) { return; }

            bool wasIn = Tracker.InBurst;
            Tracker.Add(_bin.Count);
            if (Tracker.InBurst && !wasIn) { _triggered = false; }
            if (!Tracker.InBurst && wasIn && _open != null)
            {
                _open.BurstMs = Tracker.BurstMs;
                _open = null;
            }
            if (Tracker.InBurst && !_triggered && Tracker.BurstMs >= _s.TriggerMs)
            {
                _triggered = true;
                bool stimulate = _coin.NextDouble() < _s.StimulatedShare;
                int[] site = _s.Site == StimulusSite.Whole ? _all : _bin.ToArray();
                _open = new TriggerRecord { TimeMs = _net.TimeMs, Stimulated = stimulate, Electrodes = site.Length };
                Triggers.Add(_open);
                if (stimulate)
                {
                    _train = site;
                    _pulsesLeft = _s.Pulses;
                    _nextPulse = _net.TimeMs;
                }
            }
            BinDone?.Invoke(_binSpikes, _bin.Count);
            _bin.Clear();
            _binSpikes.Clear();
        }
    }
}
