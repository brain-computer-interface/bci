using System.Collections;
using BrainComputer.Collections;
using NeuroInterfaces;

namespace BrainComputer.Tests
{
    public class SpikeDetectorCollectionTests
    {
        [Fact]
        public void Load_FindsEveryDetectorPlugin()
        {
            // The test output holds the plugin DLLs, as the application's folder does.
            var detectors = new SpikeDetectorCollection();
            var table = new Hashtable();
            detectors.Load(AppContext.BaseDirectory, ref table);

            var names = detectors.Cast<IDetectedSpikes>().Select(d => d.MethodName).ToList();
            Assert.Contains("RMS", names);
            Assert.Contains("Emphasizer", names);
            Assert.Contains("FIR", names);
        }
    }
}
