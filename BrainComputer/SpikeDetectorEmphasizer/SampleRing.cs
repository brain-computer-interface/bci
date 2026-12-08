namespace SpikeDetectorEmphasizer
{
    /// <summary>
    /// The latest values of a series that only grows, addressed by their index in it: a ring
    /// of a power-of-two size, for detection on a stream.
    /// </summary>
    public sealed class SampleRing
    {
        private double[] _buffer;
        private long _mask;

        /// <summary>A ring holding at least <paramref name="capacity"/> values.</summary>
        public SampleRing(int capacity)
        {
            _buffer = new double[Size(capacity)];
            _mask = _buffer.Length - 1;
        }

        /// <summary>Index after the last value added.</summary>
        public long End { get; private set; }

        /// <summary>Values held: those from End − Capacity on.</summary>
        public int Capacity => _buffer.Length;

        /// <summary>Value <paramref name="index"/>; valid from End − Capacity to End − 1.</summary>
        public double this[long index] => _buffer[index & _mask];

        /// <summary>Add the next value.</summary>
        public void Add(double value)
        {
            _buffer[End & _mask] = value;
            ++End;
        }

        /// <summary>Hold at least <paramref name="capacity"/> values from now on, keeping those held.</summary>
        public void Reserve(int capacity)
        {
            if (capacity <= _buffer.Length) { return; }
            var bigger = new double[Size(capacity)];
            long newMask = bigger.Length - 1;
            for (long i = Math.Max(0, End - _buffer.Length); i < End; ++i) { bigger[i & newMask] = _buffer[i & _mask]; }
            _buffer = bigger;
            _mask = newMask;
        }

        private static int Size(int capacity)
        {
            int size = 16;
            while (size < capacity) { size <<= 1; }
            return size;
        }
    }
}
