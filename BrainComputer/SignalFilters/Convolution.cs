using System.Collections.Concurrent;

namespace SignalFilters
{
    /// <summary>
    /// "Valid" convolution of a signal with a kernel: output[i] = Σ h[k]·input[i + N − 1 − k],
    /// N the kernel length, as many outputs as input.Length − N + 1. Short kernels are applied
    /// directly; long ones through the FFT (overlap-save, two real blocks per complex FFT).
    /// </summary>
    public sealed class Convolution
    {
        /// <summary>Longest kernel applied directly: beyond it the FFT is faster.</summary>
        public const int DirectMaxTaps = 64;

        private readonly double[] _h;
        private readonly int _blockSize;
        private readonly Lazy<(double[] Re, double[] Im)> _spectrum;

        /// <summary>Constructor</summary>
        /// <param name="kernel">kernel, copied</param>
        public Convolution(ReadOnlySpan<double> kernel)
        {
            if (kernel.Length == 0) { throw new ArgumentException("Empty kernel.", nameof(kernel)); }
            _h = kernel.ToArray();
            // Blocks of 8 kernels: most of each FFT gives output.
            _blockSize = Math.Max(256, (int)System.Numerics.BitOperations.RoundUpToPowerOf2((uint)(8 * _h.Length)));
            _spectrum = new Lazy<(double[], double[])>(() =>
            {
                var re = new double[_blockSize];
                var im = new double[_blockSize];
                _h.CopyTo(re, 0);
                Fft.Get(_blockSize).Forward(re, im);
                return (re, im);
            });
        }

        /// <summary>Kernel length.</summary>
        public int Length => _h.Length;

        /// <summary>Whether the FFT is used.</summary>
        public bool UsesFft => _h.Length > DirectMaxTaps;

        /// <summary>Convolve; output.Length must be input.Length − Length + 1 (or more inputs are ignored).</summary>
        public void Valid(ReadOnlySpan<double> input, Span<double> output)
        {
            int n = _h.Length;
            int count = input.Length - n + 1;
            if (count <= 0) { return; }
            if (output.Length < count) { throw new ArgumentException("Output too short.", nameof(output)); }
            if (UsesFft) { ValidFft(input, output[..count]); }
            else { ValidDirect(input, output[..count]); }
        }

        /// <summary>Direct convolution, for tests and short kernels.</summary>
        public void ValidDirect(ReadOnlySpan<double> input, Span<double> output)
        {
            int n = _h.Length;
            double[] h = _h;
            for (int i = 0; i < output.Length; ++i)
            {
                double sum = 0;
                ReadOnlySpan<double> seg = input.Slice(i, n);
                for (int k = 0; k < n; ++k) { sum += h[k] * seg[n - 1 - k]; }
                output[i] = sum;
            }
        }

        private void ValidFft(ReadOnlySpan<double> input, Span<double> output)
        {
            int n = _h.Length, size = _blockSize, step = size - n + 1;
            var (hRe, hIm) = _spectrum.Value;
            Fft fft = Fft.Get(size);
            var re = new double[size];
            var im = new double[size];
            // Two blocks at a time: one in the real part, the next in the imaginary part; the
            // kernel is real, so their convolutions come back in the real and imaginary parts.
            for (int start = 0; start < output.Length; start += 2 * step)
            {
                Load(input, start, re);
                Load(input, start + step, im);
                fft.Forward(re, im);
                for (int i = 0; i < size; ++i)
                {
                    double r = re[i] * hRe[i] - im[i] * hIm[i];
                    im[i] = re[i] * hIm[i] + im[i] * hRe[i];
                    re[i] = r;
                }
                fft.Inverse(re, im);
                Store(re, start, output);
                Store(im, start + step, output);
            }

            void Load(ReadOnlySpan<double> src, int outStart, double[] dst)
            {
                // Output outStart needs inputs from outStart on (N − 1 before its own position).
                int avail = Math.Max(0, Math.Min(size, src.Length - outStart));
                if (avail > 0) { src.Slice(outStart, avail).CopyTo(dst); }
                Array.Clear(dst, avail, size - avail);
            }

            void Store(double[] src, int outStart, Span<double> dst)
            {
                int cnt = Math.Min(step, dst.Length - outStart);
                if (cnt > 0) { src.AsSpan(n - 1, cnt).CopyTo(dst.Slice(outStart, cnt)); }
            }
        }
    }

    /// <summary>Iterative radix-2 complex FFT of a power-of-two size; one shared plan per size.</summary>
    internal sealed class Fft
    {
        private static readonly ConcurrentDictionary<int, Fft> Plans = new();

        private readonly int _size;
        private readonly int[] _reverse;
        private readonly double[] _cos, _sin;

        private Fft(int size)
        {
            _size = size;
            int bits = System.Numerics.BitOperations.Log2((uint)size);
            _reverse = new int[size];
            for (int i = 0; i < size; ++i)
            {
                int r = 0;
                for (int b = 0; b < bits; ++b) { r |= ((i >> b) & 1) << (bits - 1 - b); }
                _reverse[i] = r;
            }
            _cos = new double[size / 2];
            _sin = new double[size / 2];
            for (int i = 0; i < size / 2; ++i)
            {
                _cos[i] = Math.Cos(2 * Math.PI * i / size);
                _sin[i] = -Math.Sin(2 * Math.PI * i / size);
            }
        }

        /// <summary>Plan for a size (a power of two).</summary>
        public static Fft Get(int size) => Plans.GetOrAdd(size, s => new Fft(s));

        /// <summary>In-place forward transform, e^(−iωt).</summary>
        public void Forward(double[] re, double[] im) => Transform(re, im, false);

        /// <summary>In-place inverse transform, scaled by 1/size.</summary>
        public void Inverse(double[] re, double[] im)
        {
            Transform(re, im, true);
            double s = 1.0 / _size;
            for (int i = 0; i < _size; ++i) { re[i] *= s; im[i] *= s; }
        }

        private void Transform(double[] re, double[] im, bool inverse)
        {
            int n = _size;
            for (int i = 0; i < n; ++i)
            {
                int j = _reverse[i];
                if (j > i)
                {
                    (re[i], re[j]) = (re[j], re[i]);
                    (im[i], im[j]) = (im[j], im[i]);
                }
            }
            double sign = inverse ? -1 : 1;
            for (int len = 2; len <= n; len <<= 1)
            {
                int half = len >> 1, stride = n / len;
                for (int start = 0; start < n; start += len)
                {
                    for (int k = 0; k < half; ++k)
                    {
                        double wr = _cos[k * stride], wi = sign * _sin[k * stride];
                        int a = start + k, b = a + half;
                        double tr = re[b] * wr - im[b] * wi;
                        double ti = re[b] * wi + im[b] * wr;
                        re[b] = re[a] - tr;
                        im[b] = im[a] - ti;
                        re[a] += tr;
                        im[a] += ti;
                    }
                }
            }
        }
    }
}
