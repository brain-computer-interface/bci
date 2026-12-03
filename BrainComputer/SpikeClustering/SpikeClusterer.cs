using NeuroInterfaces;

namespace SpikeClustering
{
    /// <summary>
    /// Plugin: classifies a detector's spikes by principal components or Haar wavelet
    /// coefficients and k-means, all electrodes together or each apart.
    /// </summary>
    public sealed class SpikeClusterer : ISpikeClusterer
    {
        private SpikeClusteringControl? _control;
        private IReadOnlyList<IDetectedSpikes> _detectors = Array.Empty<IDetectedSpikes>();

        /// <inheritdoc />
        public string Name => "PCA / wavelet, k-means";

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
                    _control = new SpikeClusteringControl();
                    _control.SetDetectors(_detectors);
                }
                return _control;
            }
        }

        /// <summary>
        /// The spikes of a detector, read as it saw them: filtered when it filters, raw otherwise.
        /// </summary>
        public static SpikeSet SpikesOf(IDetectedSpikes detector, IBrainRawData raw)
        {
            int window = detector.SpikeSize;
            double ratio = detector.PeekRelation;
            int pre = Math.Clamp((int)Math.Round(window * ratio / (1 + ratio)), 0, Math.Max(0, window - 1));
            Func<int, long, int, double[]?> read;
            if (detector is ISignalFilter f && !string.IsNullOrEmpty(f.FilterName))
            {
                read = (ch, start, count) => f.GetFiltered(raw, ch, start, count);
            }
            else
            {
                read = (ch, start, count) => start < 0 || start + count > (long)raw.SamplesCnt ? null : raw.GetValue(ch, (int)start, count);
            }
            return new SpikeSet((int[])detector.ChannelIdx.Clone(), (long[])detector.PeakTimes.Clone(), pre, window, read);
        }
    }
}
