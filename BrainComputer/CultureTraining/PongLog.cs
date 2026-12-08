using System.Text.Json;
using NeuroInterfaces;
using NwbFormat;

namespace CultureTraining
{
    /// <summary>
    /// A culture between the game and the program that keeps the whole session: every spike
    /// the electrodes see, every pulse with what it was for, and the game tick by tick. Times are
    /// from the start of the session; <see cref="ToNwb"/> makes it an NWB file's content.
    /// </summary>
    public sealed class PongLog : IWrappingLoop
    {
        private readonly IClosedLoop _inner;
        private readonly long _start;
        private readonly List<int> _spikeChannels = new();
        private readonly List<long> _spikeTimes = new();
        private readonly List<NwbStimulus> _pulses = new();
        private readonly List<double> _ballX = new(), _ballY = new(), _paddle = new(), _signal = new();
        private long _firstTick = -1;
        private PongGame? _game;

        /// <summary>A session on <paramref name="inner"/>, starting now.</summary>
        public PongLog(IClosedLoop inner)
        {
            _inner = inner;
            _start = inner.TimeMs;
        }

        /// <inheritdoc />
        public IClosedLoop Inner => _inner;

        /// <inheritdoc />
        public int Rows => _inner.Rows;

        /// <inheritdoc />
        public int Cols => _inner.Cols;

        /// <inheritdoc />
        public long TimeMs => _inner.TimeMs;

        /// <summary>Culture time the session started at, ms.</summary>
        public long StartMs => _start;

        /// <summary>Spikes seen so far.</summary>
        public int SpikeCount => _spikeTimes.Count;

        /// <summary>Pulses given so far (each a set of electrodes pulsed together).</summary>
        public int PulseCount => _pulses.Count;

        /// <summary>How the spikes were seen, when not straight from the culture: added to their description.</summary>
        public Func<string>? SpikeSource { get; set; }

        /// <inheritdoc />
        public IReadOnlyList<ElectrodeSpike> Advance(int ms)
        {
            IReadOnlyList<ElectrodeSpike> seen = _inner.Advance(ms);
            foreach (ElectrodeSpike s in seen)
            {
                _spikeChannels.Add(s.Channel);
                _spikeTimes.Add(s.TimeMs - _start);
            }
            return seen;
        }

        /// <inheritdoc />
        public void Stimulate(IReadOnlyCollection<int> channels) => _inner.Stimulate(channels);

        /// <summary>Follow a game played on this session: its pulses and its ticks.</summary>
        public void Attach(PongGame game)
        {
            _game = game;
            game.Pulsed += (t, channels, kind) => _pulses.Add(new NwbStimulus(t - _start, channels.ToArray(), kind));
            game.Ticked += (x, y, signal) =>
            {
                if (_firstTick < 0) { _firstTick = _inner.TimeMs - _start; }
                _ballX.Add(x);
                _ballY.Add(y);
                _paddle.Add(game.Paddle);
                _signal.Add(signal);
            };
        }

        /// <summary>The session so far as an NWB file's content.</summary>
        /// <param name="settings">the game's settings</param>
        /// <param name="condition">condition played</param>
        /// <param name="culture">the culture's settings, or null</param>
        public NwbClosedLoopSession ToNwb(PongSettings settings, PongCondition condition, object? culture)
        {
            PongResult r = _game?.Result ?? throw new InvalidOperationException("No game was played.");
            double S(long ms) => (ms - _start) / 1000.0;
            double tick = settings.TickMs / 1000.0;
            var options = new JsonSerializerOptions { WriteIndented = false };

            double[] hits = r.HitTimes.Select(S).ToArray();
            double[] rallyEnd = r.Rallies.Select(x => S(x.EndMs)).ToArray();
            double[] rallyStart = rallyEnd.Select((_, i) => i == 0 ? 0 : rallyEnd[i - 1]).ToArray();

            return new NwbClosedLoopSession
            {
                Rows = Rows,
                Cols = Cols,
                SpikeChannels = _spikeChannels.ToArray(),
                SpikeTimesMs = _spikeTimes.ToArray(),
                SpikesDescription = "spikes the electrodes saw while the culture played Pong, to the millisecond (peak_sample in ms from the start)"
                    + (SpikeSource == null ? "" : "; " + SpikeSource()),
                Stimuli = _pulses.ToArray(),
                StimulusDescription = $"Pong, condition {condition}: the ball's height picks the sensory electrode and its distance the pulse rate; "
                    + "after a hit all sensory electrodes pulse together (kind \"hit\"), after a miss random ones at random times (kind \"miss\"). "
                    + "Settings: " + JsonSerializer.Serialize(settings, options),
                Notes = culture == null ? null : "Culture: " + JsonSerializer.Serialize(culture, culture.GetType(), options),
                Behaviour = _firstTick < 0 ? Array.Empty<NwbSeries>() : new[]
                {
                    new NwbSeries("ball_x", "ball's distance from the paddle's edge, at the end of each tick", "field", _firstTick / 1000.0, 1 / tick, _ballX.ToArray()),
                    new NwbSeries("ball_y", "ball's height, 0 at the top, at the end of each tick", "field", _firstTick / 1000.0, 1 / tick, _ballY.ToArray()),
                    new NwbSeries("paddle", "centre of the paddle, 0 at the top, before it moves on the tick", "field", _firstTick / 1000.0, 1 / tick, _paddle.ToArray()),
                    new NwbSeries("motor_signal", "how much more the up region fired than the down one, each against its usual rate (positive: up)",
                        "a.u.", _firstTick / 1000.0, 1 / tick, _signal.ToArray()),
                },
                Events = new[]
                {
                    new NwbEvents("pong_hits", "the paddle hit the ball", hits, hits, Array.Empty<NwbColumn>()),
                    new NwbEvents("pong_rallies", "rallies: from the end of the last one to the miss that ends it",
                        rallyStart, rallyEnd, new[] { new NwbColumn("hits", "hits in the rally; 0 is an ace", r.Rallies.Select(x => x.Hits).ToArray()) }),
                },
            };
        }
    }
}
