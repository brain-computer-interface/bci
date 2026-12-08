using NeuroInterfaces;
using SignalFilters;

namespace MorphologyReconstruction
{
    /// <summary>
    /// Plugin: somata and axons of neurons from the footprints of their spikes on the array,
    /// in electrode units.
    /// </summary>
    public sealed class MorphologyReconstructor : IMorphologyReconstructor
    {
        private MorphologyControl? _control;
        private IReadOnlyList<IDetectedSpikes> _detectors = Array.Empty<IDetectedSpikes>();

        /// <inheritdoc />
        public string Name => "Spike-triggered footprints";

        /// <inheritdoc />
        public IReadOnlyList<IDetectedSpikes> Detectors
        {
            get => _detectors;
            set
            {
                _detectors = value;
                _control?.SetDetectors(value);
            }
        }

        /// <inheritdoc />
        public Control Control
        {
            get
            {
                if (_control == null)
                {
                    _control = new MorphologyControl();
                    _control.SetDetectors(_detectors);
                }
                return _control;
            }
        }

        /// <inheritdoc />
        public IReconstructedMorphology? Result => _control?.Result;

        /// <inheritdoc />
        public IDetectedSpikes? ResultDetector => _control?.Result == null ? null : _control.ResultDetector;

        /// <summary>
        /// The spikes of a detector, with their groups if it has a classification, and the
        /// recording read through the zero-phase high-pass of the settings.
        /// </summary>
        public static SpikeInput InputOf(IDetectedSpikes detector, IBrainRawData raw, ReconstructionSettings settings)
        {
            int[]? groups = null;
            byte[]? labels = detector.SpikesClustered?.SpikesGroup;
            if (labels != null && labels.Length == detector.PeakTimes.Length)
            {
                groups = labels.Select(l => l == byte.MaxValue ? -1 : (int)l).ToArray();
            }
            return InputOf(raw, (int[])detector.ChannelIdx.Clone(), (long[])detector.PeakTimes.Clone(), groups, settings);
        }

        /// <summary>Spikes of a recording, its signal read through the zero-phase high-pass of the settings.</summary>
        public static SpikeInput InputOf(IBrainRawData raw, int[] channels, long[] peaks, int[]? groups, ReconstructionSettings settings)
        {
            Func<int, long, int, double[]?> read;
            if (settings.HighPassHz > 0)
            {
                SignalFilter filter = FilterSpec.HighPass(settings.HighPassHz, phase: FilterPhase.ZeroPhase).Design(raw.SamplingRate);
                read = (ch, start, count) => RecordingFilter.Filtered(raw, ch, start, count, filter);
            }
            else
            {
                read = (ch, start, count) => start < 0 || start + count > (long)raw.SamplesCnt ? null : raw.GetValue(ch, (int)start, count);
            }
            return new SpikeInput((int)raw.R, (int)raw.C, raw.SamplingRate, raw.SamplesCnt, channels, peaks, groups, read);
        }
    }
}
