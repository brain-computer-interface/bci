using NeuroInterfaces;
using SignalFilters;
using SpikeClustering;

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

        /// <summary>Waveform each spike is sorted by: this long, ms…</summary>
        public const double SortWindowMs = 3;

        /// <summary>…of which this much before its peak, ms.</summary>
        public const double SortPreMs = 1;

        /// <summary>
        /// How the spikes of each electrode are sorted into units before reconstruction:
        /// principal components of their waveforms, not normalized (size tells the neurons of
        /// one electrode apart best), k-means, the number of units chosen by silhouette, up to 4.
        /// </summary>
        public static ClassifierSettings SortSettings => ClassifierSettings.For(ClusteringScope.PerChannel);

        /// <summary>
        /// The spikes with each electrode's sorted into units (<see cref="SortSettings"/> unless
        /// given), on the signal as it is averaged (<see cref="SpikeInput.Read"/>), so that
        /// neurons seen by the same electrode give footprints of their own. Spikes whose window
        /// cannot be read get no unit. One neuron split into several units is joined again by
        /// the reconstruction (<see cref="ReconstructionSettings.SameSomaElectrodes"/>).
        /// </summary>
        public static SortResult Sorted(SpikeInput input, ClassifierSettings? settings, IProgress<int>? progress, CancellationToken cancel)
        {
            settings ??= SortSettings;
            int window = Math.Max(2, (int)Math.Round(SortWindowMs * input.SamplingRate / 1000));
            int pre = Math.Clamp((int)Math.Round(SortPreMs * input.SamplingRate / 1000), 0, window - 1);
            var set = new SpikeSet(input.Channels, input.Peaks, pre, window, input.Read);
            ClassifierResult sorting = SpikeClassifier.Classify(set, settings, progress, cancel);
            return new SortResult(input with { Groups = sorting.Labels }, sorting, sorting.Sets.Sum(s => s.Groups), sorting.Sets.Count);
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

    /// <summary>Spikes sorted into units before reconstruction.</summary>
    /// <param name="Input">the spikes with their units (<see cref="SpikeInput.Groups"/>)</param>
    /// <param name="Sorting">the classification</param>
    /// <param name="Units">units on all electrodes</param>
    /// <param name="Electrodes">electrodes with spikes sorted</param>
    public sealed record SortResult(SpikeInput Input, ClassifierResult Sorting, int Units, int Electrodes)
    {
        /// <summary>The sorting's settings, e.g. "PCA 3 components, each electrode apart, …".</summary>
        public string Description => Sorting.Settings.ToString();
    }
}