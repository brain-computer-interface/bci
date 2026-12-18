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

        /// <summary>
        /// After the train, the pulses go on this long, ever sparser: their rate falls evenly from
        /// the train's to none, as light dimmed out instead of switched off, against the rebound
        /// after a sudden end. 0: the train just stops.
        /// </summary>
        public int TaperMs { get; init; }

        /// <summary>The coin's seed.</summary>
        public int Seed { get; init; } = 1;

        /// <summary>Throw if a setting is out of range.</summary>
        public void Validate()
        {
            if (TriggerMs < BurstTracker.DefaultBinMs || TriggerMs % BurstTracker.DefaultBinMs != 0) { throw new ArgumentException($"Trigger must be a positive multiple of {BurstTracker.DefaultBinMs} ms."); }
            if (StimulatedShare is < 0 or > 1) { throw new ArgumentException("Stimulated share must be 0..1."); }
            if (Pulses < 1 || PulseIntervalMs < 1) { throw new ArgumentException("A train has at least one pulse, at least 1 ms apart."); }
            if (TaperMs < 0) { throw new ArgumentException("Taper must not be negative."); }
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
        // The taper after the train: when it started (-1: none going), and the pulses' share gathered.
        private long _taperFrom = -1;
        private double _taperPhase;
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
            StartMs = net.TimeMs;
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

        /// <summary>Culture time when this stimulator began, ms.</summary>
        public long StartMs { get; }

        /// <summary>
        /// While true no burst triggers (a train going on still finishes): a stretch without
        /// stimulation, to see what the culture does by itself.
        /// </summary>
        public bool Paused { get; set; }

        /// <summary>
        /// A yoked control: when set, no burst triggers; instead a train goes to the whole array at
        /// each of these times, ms since <see cref="StartMs"/> (another culture's
        /// <see cref="Schedule"/>), as many pulses as that culture got but none tied to this one's bursts.
        /// </summary>
        public IReadOnlyList<long>? Yoke { get; init; }

        private int _yokeAt;

        /// <summary>When trains began, ms since <see cref="StartMs"/>: for a yoked partner.</summary>
        public long[] Schedule => Triggers.Where(t => t.Stimulated).Select(t => t.TimeMs - StartMs).ToArray();

        private void Start(int[] site)
        {
            _train = site;
            _pulsesLeft = _s.Pulses;
            _nextPulse = _net.TimeMs;
            _taperFrom = -1;
        }

        private void Pulse()
        {
            if (_s.Kind == StimulusKind.Electrical) { _net.Stimulate(_train); }
            else { _net.StimulateInhibitory(_train); }
            ++PulsesDelivered;
        }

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
                Pulse();
                --_pulsesLeft;
                _nextPulse = t + _s.PulseIntervalMs;
                if (_pulsesLeft == 0 && _s.TaperMs > 0) { _taperFrom = _nextPulse; _taperPhase = 0; }
            }
            else if (_taperFrom >= 0 && t >= _taperFrom)
            {
                // Rate falls evenly from one pulse an interval to none.
                double into = t - _taperFrom;
                if (into >= _s.TaperMs) { _taperFrom = -1; }
                else
                {
                    _taperPhase += (1 - into / _s.TaperMs) / _s.PulseIntervalMs;
                    if (_taperPhase >= 1) { _taperPhase -= 1; Pulse(); }
                }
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
            if (Yoke != null)
            {
                // Yoked: the pulses come when the partner's did, whatever this culture does.
                long since = _net.TimeMs - StartMs;
                while (_yokeAt < Yoke.Count && Yoke[_yokeAt] <= since)
                {
                    ++_yokeAt;
                    if (Paused) { continue; }
                    Triggers.Add(new TriggerRecord { TimeMs = _net.TimeMs, Stimulated = true, Electrodes = _all.Length, BurstMs = 0 });
                    Start(_all);
                }
            }
            else if (Tracker.InBurst && !_triggered && Tracker.BurstMs >= _s.TriggerMs && !Paused)
            {
                _triggered = true;
                bool stimulate = _coin.NextDouble() < _s.StimulatedShare;
                int[] site = _s.Site == StimulusSite.Whole ? _all : _bin.ToArray();
                _open = new TriggerRecord { TimeMs = _net.TimeMs, Stimulated = stimulate, Electrodes = site.Length };
                Triggers.Add(_open);
                if (stimulate) { Start(site); }
            }
            BinDone?.Invoke(_binSpikes, _bin.Count);
            _bin.Clear();
            _binSpikes.Clear();
        }
    }
}
