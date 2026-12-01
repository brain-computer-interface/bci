using System.Collections;
using System.Reflection;
using NeuroInterfaces;

namespace BrainComputer.Collections
{
    /// <summary>
    /// Spike detector plugins loaded from assemblies that reference NeuroInterfaces.
    /// </summary>
    internal class SpikeDetectorCollection : CollectionBase
    {
        private static readonly string InterfacesAssemblyName =
            typeof(IDetectedSpikes).Assembly.GetName().Name ?? "NeuroInterfaces";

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
                DirectoryInfo dir = new DirectoryInfo(path);
                this.tableIAdaptee = tableIAdaptee;

                foreach (FileInfo f in dir.GetFiles("*.dll"))
                {
                    LoadAssembly(f.FullName);
                }

                InnerList.Sort(Comparer<object>.Create((a, b) => string.Compare(
                    ((IDetectedSpikes)a!).MethodName, ((IDetectedSpikes)b!).MethodName, StringComparison.Ordinal)));
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message);
                Logging.Logging.Instance.LogWarning(ex.Message);
            }
        }

        private void LoadAssembly(string fileName)
        {
            Type typeSpikeDetector = typeof(IDetectedSpikes);
            Assembly asm;

            try
            {
                // Throws BadImageFormatException for native DLLs (e.g. hdf5.dll): not a plugin.
                AssemblyName.GetAssemblyName(fileName);
                asm = Assembly.LoadFrom(fileName);
            }
            catch (BadImageFormatException)
            {
                return;
            }
            catch (Exception ex)
            {
                Logging.Logging.Instance.LogWarning($"{fileName}: {ex.Message}");
                return;
            }

            // Plugins must reference NeuroInterfaces; skip libraries like ScottPlot quickly.
            if (!asm.GetReferencedAssemblies().Any(n => n.Name == InterfacesAssemblyName))
            {
                return;
            }

            Type[] types;
            try
            {
                types = asm.GetTypes();
            }
            catch (ReflectionTypeLoadException ex)
            {
                Logging.Logging.Instance.LogWarning($"{fileName}: {ex.Message}");
                types = ex.Types.Where(t => t != null).ToArray()!;
            }

            foreach (Type type in types)
            {
                if (type.IsAbstract || type.IsInterface || !typeSpikeDetector.IsAssignableFrom(type))
                {
                    continue;
                }

                try
                {
                    if (Activator.CreateInstance(type) is IDetectedSpikes desc)
                    {
                        if (tableIAdaptee != null && !tableIAdaptee.ContainsKey(desc.MethodName))
                        {
                            tableIAdaptee.Add(desc.MethodName, desc);
                        }
                        InnerList.Add(desc);
                    }
                }
                catch (Exception ex)
                {
                    Logging.Logging.Instance.LogWarning($"{type.FullName}: {ex.Message}");
                }
            }
        }
    }
}
