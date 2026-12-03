using System.Collections;
using NeuroInterfaces;

namespace BrainComputer.Collections
{
    /// <summary>
    /// Spike detector plugins loaded from assemblies that reference NeuroInterfaces.
    /// </summary>
    internal class SpikeDetectorCollection : CollectionBase
    {
        private Hashtable? tableIAdaptee = null;

        public void Add(IDetectedSpikes spikeDetector)
        {
            InnerList.Add(spikeDetector);
        }

        public void Remove(IDetectedSpikes spikeDetector)
        {
            InnerList.Remove(spikeDetector);
        }

        public IDetectedSpikes? GetSpikeDetector(string name)
        {
            foreach (IDetectedSpikes spikeDetector in InnerList)
            {
                if (spikeDetector.MethodName == name)
                    return spikeDetector;
            }
            return null;
        }

        public IDetectedSpikes this[int index] => (IDetectedSpikes)InnerList[index]!;

        public void Load(string path, ref Hashtable tableIAdaptee)
        {
            try
            {
                this.tableIAdaptee = tableIAdaptee;
                foreach (IDetectedSpikes desc in PluginLoader.Load<IDetectedSpikes>(path)
                    .OrderBy(d => d.MethodName, StringComparer.Ordinal))
                {
                    if (!tableIAdaptee.ContainsKey(desc.MethodName))
                    {
                        tableIAdaptee.Add(desc.MethodName, desc);
                    }
                    InnerList.Add(desc);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message);
                Logging.Logging.Instance.LogWarning(ex.Message);
            }
        }
    }
}
