using System.Globalization;
using NeuroInterfaces;

namespace CultureTraining
{
    /// <summary>What the culture is told and given while it plays.</summary>
    public enum PongCondition
    {
        /// <summary>The ball's place is stimulated; a hit is followed by a predictable pulse train, a miss by unpredictable pulses.</summary>
        Feedback,

        /// <summary>The ball's place is stimulated; hits and misses are followed by nothing.</summary>
        NoFeedback,

        /// <summary>Nothing is stimulated: the paddle moves with the culture's own activity.</summary>
        Silent,

        /// <summary>
        /// Stimulus avoidance (after Shahaf and Marom 2001, Sinapayen et al. 2017): the ball's
        /// place is stimulated again soon after a pulse whose response moved the paddle away
        /// from the ball or not at all, and only after a pause after one that moved it towards
        /// the ball. Hits and misses are followed by nothing; the pulse rate does not tell the
        /// ball's distance.
        /// </summary>
        Avoidance,

        /// <summary>
        /// A yoked control: the pulses another culture got, at the same times, and its ball;
        /// this culture's paddle is scored against that ball but changes nothing it is given.
        /// </summary>
        Yoked,
    }

    /// <summary>
    /// What a game gave its culture and where its ball was, tick by tick: what a yoked culture
    /// is given (<see cref="PongCondition.Yoked"/>).
    /// </summary>
    public sealed class PongRecording
    {
        /// <summary>The culture's time at the start of the first tick, ms.</summary>
        public long StartMs { get; init; }

        /// <summary>Ticks recorded.</summary>
        public int Ticks => BallX.Count;

        /// <summary>The ball's x at each tick, as the motor signal was read.</summary>
        public List<float> BallX { get; } = new();

        /// <summary>The ball's y at each tick, as the motor signal was read.</summary>
        public List<float> BallY { get; } = new();

        /// <summary>Ticks at whose end the ball reached the paddle's edge, and its height there.</summary>
        public List<(int Tick, float Y)> Reached { get; } = new();

        /// <summary>Pulses given: time, ms, the electrodes, and what for ("sensory", "hit", "miss").</summary>
        public List<(long T, int[] Channels, string Kind)> Pulses { get; } = new();
    }

    /// <summary>
    /// The game and how it is wired to the array. The field is 1 × 1, the paddle on its left
    /// edge; the ball bounces off the other three walls.
    /// </summary>
    public sealed record PongSettings
    {
        /// <summary>Height of the paddle, part of the field's.</summary>
        public double PaddleHeight { get; init; } = 0.3;

        /// <summary>Speed of the ball, fields per second.</summary>
        public double BallSpeed { get; init; } = 0.5;

        /// <summary>The paddle moves and the motor regions are read every this many ms.</summary>
        public int TickMs { get; init; } = 10;

        /// <summary>Paddle speed for a motor signal of 1 (one region firing twice its usual rate more than the other), fields per second.</summary>
        public double PaddleGain { get; init; } = 2;

        /// <summary>Largest paddle speed, fields per second.</summary>
        public double MaxPaddleSpeed { get; init; } = 2;

        /// <summary>The usual rate of a motor region is its mean over about this long, ms.</summary>
        public double RateMemoryMs { get; init; } = 10000;

        /// <summary>
        /// Only spikes within this many ms after a pulse on the ball's sensory electrode move the
        /// paddle: the response to the ball, not the culture's own bursts, which otherwise drown
        /// it. 0: every spike.
        /// </summary>
        public int ReadWindowMs { get; init; } = 40;

        /// <summary>Electrodes that tell where the ball is: the ball's height picks one of them.</summary>
        public int[] SensoryChannels { get; init; } = Array.Empty<int>();

        /// <summary>Electrodes whose spikes move the paddle up.</summary>
        public int[] UpChannels { get; init; } = Array.Empty<int>();

        /// <summary>Electrodes whose spikes move the paddle down.</summary>
        public int[] DownChannels { get; init; } = Array.Empty<int>();

        /// <summary>
        /// Pulse rate on the sensory electrode with the ball at the far wall, Hz. Kagan et al.
        /// (2022) used 4–40 Hz; in the simulated culture, whose synapses tire (short-term
        /// depression), the response to a train of pulses on one electrode fades to nothing
        /// within a second at 10 Hz and keeps about half its size at 2 Hz, hence slower ones.
        /// </summary>
        public double FarRateHz { get; init; } = 1;

        /// <summary>Pulse rate with the ball at the paddle, Hz.</summary>
        public double NearRateHz { get; init; } = 4;

        /// <summary>After a hit, all sensory electrodes together at this rate, Hz.</summary>
        public double HitRateHz { get; init; } = 100;

        /// <summary>After a hit, for this long, ms.</summary>
        public int HitMs { get; init; } = 100;

        /// <summary>After a miss, a random sensory electrode at random times, this often, Hz.</summary>
        public double MissRateHz { get; init; } = 5;

        /// <summary>After a miss, for this long, ms; the game waits meanwhile.</summary>
        public int MissMs { get; init; } = 4000;

        /// <summary>
        /// With <see cref="PongCondition.Feedback"/>, a simulated culture with rewarded STDP is
        /// given this reward on a hit (<see cref="DeviceSimulator.CultureNetwork.Reward"/>); a
        /// living one only gets the pulses.
        /// </summary>
        public double HitReward { get; init; } = 1;

        /// <summary>Reward on a miss, for such a culture.</summary>
        public double MissReward { get; init; } = -1;

        /// <summary>
        /// Avoidance: after a pulse whose response moved the paddle towards the ball, the ball's
        /// place is left alone this long, ms, from the end of the read window.
        /// </summary>
        public int AvoidPauseMs { get; init; } = 1000;

        /// <summary>
        /// Avoidance: after any other response, the next pulse comes this long after the last
        /// one, ms (or at the end of its read window, if later).
        /// </summary>
        public int AvoidRetryMs { get; init; } = 100;

        /// <summary>
        /// After every hit and every miss the paddle goes back to the middle. Which way is right
        /// then depends mostly on the ball's place alone (upper half: up), not on where the
        /// paddle happens to be, so a sensory electrode always asks the same of the culture.
        /// </summary>
        public bool CentreAfterReturn { get; init; }

        /// <summary>Seed of the game's own randomness (the ball's serve, the miss pulses).</summary>
        public int Seed { get; init; } = 1;

        /// <summary>
        /// The layout used unless one is given: 8 sensory electrodes along the middle row, so
        /// the ball's height does not favour either motor region; the rows above (from two away
        /// from it) move the paddle up, as many rows below down.
        /// </summary>
        public static PongSettings For(int rows, int cols)
        {
            if (rows < 7 || cols < 8) { throw new ArgumentException("The game needs at least 7 rows and 8 columns of electrodes."); }
            int mid = rows / 2;
            int[] sensory = Enumerable.Range(0, 8).Select(k => mid * cols + (int)Math.Round((k + 0.5) * cols / 8.0 - 0.5)).ToArray();
            // As many rows each side, as far from the sensory row.
            int span = Math.Min(mid - 2, rows - 1 - (mid + 2)) + 1;
            int[] up = Enumerable.Range(0, rows * cols).Where(ch => ch / cols <= mid - 2 && ch / cols > mid - 2 - span).ToArray();
            int[] down = Enumerable.Range(0, rows * cols).Where(ch => ch / cols >= mid + 2 && ch / cols < mid + 2 + span).ToArray();
            return new PongSettings { SensoryChannels = sensory, UpChannels = up, DownChannels = down };
        }

        /// <summary>Throw if a setting is out of range.</summary>
        public void Validate(int channels)
        {
            if (!(PaddleHeight is > 0 and <= 1)) { throw new ArgumentException("Paddle height must be in (0, 1]."); }
            if (!(BallSpeed > 0) || !(PaddleGain >= 0) || !(MaxPaddleSpeed > 0)) { throw new ArgumentException("Speeds must be positive."); }
            if (TickMs < 1 || ReadWindowMs < 0 || HitMs < 0 || MissMs < 0 || !(RateMemoryMs >= TickMs) || AvoidPauseMs < 0 || AvoidRetryMs < 1) { throw new ArgumentException("Times must be positive."); }
            if (SensoryChannels.Length == 0 || UpChannels.Length == 0 || DownChannels.Length == 0) { throw new ArgumentException("Sensory, up and down electrodes are needed."); }
            if (SensoryChannels.Concat(UpChannels).Concat(DownChannels).Any(ch => ch < 0 || ch >= channels)) { throw new ArgumentException("An electrode is outside the array."); }
            if (UpChannels.Intersect(DownChannels).Any()) { throw new ArgumentException("An electrode cannot move the paddle both up and down."); }
            if (!(FarRateHz >= 0 && NearRateHz >= FarRateHz && HitRateHz >= 0 && MissRateHz >= 0)) { throw new ArgumentException("Rates must not be negative."); }
        }
    }

    /// <summary>A culture that passes everything on to another one, e.g. to watch or keep what passes.</summary>
    public interface IWrappingLoop : IClosedLoop
    {
        /// <summary>The culture it passes on to.</summary>
        IClosedLoop Inner { get; }
    }

    /// <summary>A rally: from a serve to the miss that ends it.</summary>
    /// <param name="EndMs">time of the miss</param>
    /// <param name="Hits">hits in it; 0 is an ace</param>
    public readonly record struct Rally(long EndMs, int Hits);

    /// <summary>What happened in a session.</summary>
    public sealed class PongResult
    {
        /// <summary>Condition played.</summary>
        public required PongCondition Condition { get; init; }

        /// <summary>Length, ms.</summary>
        public required long DurationMs { get; init; }

        /// <summary>Times of the hits, ms.</summary>
        public required IReadOnlyList<long> HitTimes { get; init; }

        /// <summary>Rallies ended by a miss, in order.</summary>
        public required IReadOnlyList<Rally> Rallies { get; init; }

        /// <summary>Spikes seen in the up and down regions.</summary>
        public required long UpSpikes { get; init; }

        /// <summary>Spikes seen in the down region.</summary>
        public required long DownSpikes { get; init; }

        /// <summary>Pulses given (sensory and feedback).</summary>
        public required long Pulses { get; init; }

        /// <summary>Avoidance: responses to the ball's pulses judged.</summary>
        public long Judged { get; init; }

        /// <summary>Avoidance: of them, those that moved the paddle towards the ball.</summary>
        public long Correct { get; init; }

        /// <summary>Hits over hits and misses between two times; NaN without either.</summary>
        public double HitShare(long fromMs, long toMs)
        {
            int hits = HitTimes.Count(t => t >= fromMs && t < toMs);
            int misses = Rallies.Count(r => r.EndMs >= fromMs && r.EndMs < toMs);
            return hits + misses == 0 ? double.NaN : (double)hits / (hits + misses);
        }

        /// <summary>Mean hits per rally of the rallies ending between two times; NaN without any.</summary>
        public double MeanRally(long fromMs, long toMs)
        {
            Rally[] r = Rallies.Where(x => x.EndMs >= fromMs && x.EndMs < toMs).ToArray();
            return r.Length == 0 ? double.NaN : r.Average(x => x.Hits);
        }

        /// <summary>Share of the rallies ending between two times that had no hit.</summary>
        public double AceShare(long fromMs, long toMs)
        {
            Rally[] r = Rallies.Where(x => x.EndMs >= fromMs && x.EndMs < toMs).ToArray();
            return r.Length == 0 ? double.NaN : (double)r.Count(x => x.Hits == 0) / r.Length;
        }

        /// <inheritdoc />
        public override string ToString() => string.Format(CultureInfo.InvariantCulture,
            "{0}: {1:0.#} min, {2} hits, {3} misses, hit share {4:P0}, mean rally {5:0.00}",
            Condition, DurationMs / 60000.0, HitTimes.Count, Rallies.Count, HitShare(0, DurationMs), MeanRally(0, DurationMs));
    }

    /// <summary>
    /// The game played by a culture, millisecond by millisecond: the ball's height picks the
    /// sensory electrode to stimulate and its distance the pulse rate (closer, faster); every
    /// tick the paddle moves by how much more the up region fired than the down one, each
    /// against its usual rate. With <see cref="PongCondition.Feedback"/> a hit is followed by
    /// all sensory electrodes pulsing together (predictable), a miss by pulses on random sensory
    /// electrodes at random times while the game waits (unpredictable), after Kagan et al. (2022).
    /// With <see cref="PongCondition.Avoidance"/> the ball's pulses stop for a while when the
    /// response to one moves the paddle towards the ball; with <see cref="PongCondition.Yoked"/>
    /// the culture is given what another one was.
    /// </summary>
    public sealed class PongGame
    {
        private readonly IClosedLoop _culture;
        private readonly PongSettings _s;
        private readonly PongCondition _condition;
        private readonly Random _rnd;
        private readonly bool[] _up, _down;
        private readonly PongRecording? _replay;
        private readonly long _replayOffset;
        private int _tick, _replayPulse, _replayReach;

        private double _ballX, _ballY, _vx, _vy, _paddle = 0.5;
        private double _upMean = double.NaN, _downMean = double.NaN;
        private int _rallyHits;
        private long _nextSensory, _hitUntil = long.MinValue, _missUntil = long.MinValue, _nextMissPulse, _nextHitPulse, _lastSensory = long.MinValue / 2;
        private long _judgeAt = long.MaxValue;
        private double _judgeSum;
        private readonly List<long> _hits = new();
        private readonly List<Rally> _rallies = new();
        private long _upSpikes, _downSpikes, _pulses, _judged, _correct;

        /// <summary>A game on <paramref name="culture"/>; with <paramref name="record"/>, what it gives the culture is kept in <see cref="Recording"/>.</summary>
        public PongGame(IClosedLoop culture, PongSettings settings, PongCondition condition, bool record = false)
        {
            if (condition == PongCondition.Yoked) { throw new ArgumentException("A yoked game needs the recording it replays."); }
            settings.Validate(culture.Rows * culture.Cols);
            _culture = culture;
            _s = settings;
            _condition = condition;
            _rnd = new Random(settings.Seed);
            int channels = culture.Rows * culture.Cols;
            _up = new bool[channels];
            _down = new bool[channels];
            foreach (int ch in settings.UpChannels) { _up[ch] = true; }
            foreach (int ch in settings.DownChannels) { _down[ch] = true; }
            if (record) { Recording = new PongRecording { StartMs = culture.TimeMs }; }
            Serve();
        }

        /// <summary>
        /// A yoked game: <paramref name="culture"/> is given the pulses of <paramref name="replay"/>
        /// at the same times from its start, and its paddle is scored against that ball.
        /// </summary>
        public PongGame(IClosedLoop culture, PongSettings settings, PongRecording replay)
            : this(culture, settings, PongCondition.NoFeedback)
        {
            _condition = PongCondition.Yoked;
            _replay = replay;
            _replayOffset = culture.TimeMs - replay.StartMs;
            if (replay.Ticks > 0) { _ballX = replay.BallX[0]; _ballY = replay.BallY[0]; }
        }

        /// <summary>
        /// After every tick: the ball (x, y) and the motor signal (positive: up), e.g. to see
        /// how much the paddle follows the ball.
        /// </summary>
        public event Action<double, double, double>? Ticked;

        /// <summary>
        /// A pulse given: time (ms), electrodes, and what for: "sensory" (the ball), "hit" or
        /// "miss" (the feedback after them).
        /// </summary>
        public event Action<long, IReadOnlyList<int>, string>? Pulsed;

        /// <summary>What the game has given its culture, if it was asked to keep it; null otherwise.</summary>
        public PongRecording? Recording { get; }

        /// <summary>Ball position, 0..1 (x from the paddle's edge).</summary>
        public (double X, double Y) Ball => (_ballX, _ballY);

        /// <summary>Centre of the paddle, 0..1.</summary>
        public double Paddle => _paddle;

        /// <summary>Whether the game waits for the feedback of a miss.</summary>
        public bool Waiting => _culture.TimeMs < _missUntil;

        private void Serve()
        {
            double angle = (_rnd.NextDouble() - 0.5) * Math.PI / 2;
            _ballX = 1;
            _ballY = 0.1 + 0.8 * _rnd.NextDouble();
            _vx = -_s.BallSpeed * Math.Cos(angle);
            _vy = _s.BallSpeed * Math.Sin(angle);
            _rallyHits = 0;
        }

        /// <summary>Play for <paramref name="ms"/> milliseconds.</summary>
        public void Play(long ms, CancellationToken cancel = default)
        {
            long end = _culture.TimeMs + ms;
            while (_culture.TimeMs < end)
            {
                cancel.ThrowIfCancellationRequested();
                Tick();
            }
        }

        /// <summary>One tick: pulses and spikes millisecond by millisecond, then the paddle and the ball.</summary>
        public void Tick()
        {
            int up = 0, down = 0;
            var pulse = new List<int>();
            for (int k = 0; k < _s.TickMs; ++k)
            {
                long t = _culture.TimeMs;
                pulse.Clear();
                string kind = _replay != null ? Replayed(t, pulse) : Pulses(t, pulse);
                if (pulse.Count > 0)
                {
                    _culture.Stimulate(pulse);
                    _pulses += pulse.Count;
                    int[] given = pulse.ToArray();
                    Recording?.Pulses.Add((t, given, kind));
                    Pulsed?.Invoke(t, given, kind);
                }
                bool read = _s.ReadWindowMs == 0 || t - _lastSensory < _s.ReadWindowMs;
                foreach (ElectrodeSpike sp in _culture.Advance(1))
                {
                    if (!read) { continue; }
                    if (_up[sp.Channel]) { ++up; } else if (_down[sp.Channel]) { ++down; }
                }
            }
            _upSpikes += up;
            _downSpikes += down;
            Move(up, down);
            ++_tick;
        }

        /// <summary>The electrodes to pulse at time <paramref name="t"/>; returns what for.</summary>
        private string Pulses(long t, List<int> pulse)
        {
            if (_condition == PongCondition.Silent) { return ""; }
            if (t < _missUntil)
            {
                if (t >= _nextMissPulse)
                {
                    pulse.Add(_s.SensoryChannels[_rnd.Next(_s.SensoryChannels.Length)]);
                    _nextMissPulse = t + Math.Max(1, (long)Math.Round(-Math.Log(1 - _rnd.NextDouble()) * 1000 / Math.Max(1e-9, _s.MissRateHz)));
                }
                return "miss";
            }
            if (t < _hitUntil)
            {
                if (t >= _nextHitPulse)
                {
                    pulse.AddRange(_s.SensoryChannels);
                    _nextHitPulse = t + Math.Max(1, (long)Math.Round(1000 / Math.Max(1e-9, _s.HitRateHz)));
                }
                return "hit";
            }
            if (t >= _nextSensory)
            {
                int index = Math.Clamp((int)(_ballY * _s.SensoryChannels.Length), 0, _s.SensoryChannels.Length - 1);
                pulse.Add(_s.SensoryChannels[index]);
                _lastSensory = t;
                if (_condition == PongCondition.Avoidance)
                {
                    // The next pulse waits for the response to this one.
                    _nextSensory = long.MaxValue / 4;
                    _judgeAt = t + Math.Max(_s.ReadWindowMs, _s.TickMs);
                    _judgeSum = 0;
                }
                else
                {
                    double rate = _s.FarRateHz + (_s.NearRateHz - _s.FarRateHz) * (1 - Math.Clamp(_ballX, 0, 1));
                    _nextSensory = t + (rate > 0 ? Math.Max(1, (long)Math.Round(1000 / rate)) : long.MaxValue / 4);
                }
            }
            return "sensory";
        }

        /// <summary>The recorded pulses of time <paramref name="t"/>.</summary>
        private string Replayed(long t, List<int> pulse)
        {
            List<(long T, int[] Channels, string Kind)> all = _replay!.Pulses;
            string kind = "";
            while (_replayPulse < all.Count && all[_replayPulse].T + _replayOffset <= t)
            {
                (long when, int[] channels, string what) = all[_replayPulse++];
                if (when + _replayOffset < t) { continue; }
                pulse.AddRange(channels);
                kind = what;
                if (what == "sensory") { _lastSensory = t; }
            }
            return kind;
        }

        private void Move(int up, int down)
        {
            double dt = _s.TickMs / 1000.0;
            // Each region against its usual rate, so one with more electrodes or neurons does not win by itself.
            double keep = Math.Exp(-_s.TickMs / _s.RateMemoryMs);
            _upMean = double.IsNaN(_upMean) ? up : keep * _upMean + (1 - keep) * up;
            _downMean = double.IsNaN(_downMean) ? down : keep * _downMean + (1 - keep) * down;
            double signal = up / Math.Max(0.5, _upMean) - down / Math.Max(0.5, _downMean);
            if (_replay != null && _tick < _replay.Ticks) { _ballX = _replay.BallX[_tick]; _ballY = _replay.BallY[_tick]; }
            Recording?.BallX.Add((float)_ballX);
            Recording?.BallY.Add((float)_ballY);
            Ticked?.Invoke(_ballX, _ballY, signal);
            double speed = Math.Clamp(_s.PaddleGain * signal, -_s.MaxPaddleSpeed, _s.MaxPaddleSpeed);
            double half = _s.PaddleHeight / 2;
            // Row 0 is at the top of the array and of the field: up is towards 0.
            _paddle = Math.Clamp(_paddle - speed * dt, half, 1 - half);
            long t = _culture.TimeMs;

            if (_judgeAt != long.MaxValue)
            {
                _judgeSum += signal;
                if (t >= _judgeAt)
                {
                    // Towards the ball: up (positive) when it is above the paddle's centre (smaller y).
                    bool correct = _ballY < _paddle ? _judgeSum > 0 : _judgeSum < 0;
                    ++_judged;
                    if (correct) { ++_correct; }
                    _nextSensory = correct ? t + _s.AvoidPauseMs : Math.Max(t, _lastSensory + _s.AvoidRetryMs);
                    _judgeAt = long.MaxValue;
                }
            }

            if (_replay != null)
            {
                // The other culture's ball; this paddle is scored where that ball reached the edge.
                if (_replayReach < _replay.Reached.Count && _replay.Reached[_replayReach].Tick == _tick)
                {
                    float y = _replay.Reached[_replayReach++].Y;
                    if (Math.Abs(y - _paddle) <= half) { ++_rallyHits; _hits.Add(t); }
                    else { _rallies.Add(new Rally(t, _rallyHits)); _rallyHits = 0; }
                    if (_s.CentreAfterReturn) { _paddle = 0.5; }
                }
                return;
            }

            if (Waiting) { return; }
            _ballX += _vx * dt;
            _ballY += _vy * dt;
            if (_ballY < 0) { _ballY = -_ballY; _vy = -_vy; }
            if (_ballY > 1) { _ballY = 2 - _ballY; _vy = -_vy; }
            if (_ballX > 1) { _ballX = 2 - _ballX; _vx = -_vx; }
            if (_ballX > 0) { return; }

            Recording?.Reached.Add((_tick, (float)_ballY));
            bool hit = Math.Abs(_ballY - _paddle) <= half;
            if (_s.CentreAfterReturn) { _paddle = 0.5; }
            if (hit)
            {
                _ballX = -_ballX;
                _vx = -_vx;
                ++_rallyHits;
                _hits.Add(t);
                if (_condition == PongCondition.Feedback)
                {
                    _hitUntil = t + _s.HitMs;
                    _nextHitPulse = t;
                    Network(_culture)?.Reward(_s.HitReward);
                }
                return;
            }
            _rallies.Add(new Rally(t, _rallyHits));
            if (_condition == PongCondition.Feedback)
            {
                _missUntil = t + _s.MissMs;
                _nextMissPulse = t;
                Network(_culture)?.Reward(_s.MissReward);
            }
            Serve();
        }

        /// <summary>
        /// The simulated culture under any loops that wrap it, or under a stream it is seen
        /// through; null for another culture.
        /// </summary>
        private static DeviceSimulator.CultureNetwork? Network(IClosedLoop culture)
        {
            while (true)
            {
                if (culture is IWrappingLoop w) { culture = w.Inner; }
                else if (culture is StreamLoop { Source: { } source }) { culture = source; }
                else { return culture as DeviceSimulator.CultureNetwork; }
            }
        }

        /// <summary>What happened so far.</summary>
        public PongResult Result => new()
        {
            Condition = _condition, DurationMs = _culture.TimeMs, HitTimes = _hits.ToArray(), Rallies = _rallies.ToArray(),
            UpSpikes = _upSpikes, DownSpikes = _downSpikes, Pulses = _pulses, Judged = _judged, Correct = _correct,
        };
    }
}
