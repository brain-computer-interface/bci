using System.Reflection;
using NeuroInterfaces;

namespace BrainComputer.Collections
{
    /// <summary>
    /// Finds plugins: classes implementing a NeuroInterfaces interface in the assemblies of a
    /// folder. Plugins are not compiled against; they are found at run time.
    /// </summary>
    internal static class PluginLoader
    {
        private static readonly string InterfacesAssemblyName =
            typeof(IDetectedSpikes).Assembly.GetName().Name ?? "NeuroInterfaces";

        /// <summary>
        /// Create an instance of every concrete <typeparamref name="T"/> in the folder's assemblies.
        /// A plugin that cannot be loaded or created is logged and skipped.
        /// </summary>
        /// <param name="path">folder</param>
        public static List<T> Load<T>(string path) where T : class
        {
            var result = new List<T>();
            foreach (FileInfo f in new DirectoryInfo(path).GetFiles("*.dll"))
            {
                foreach (Type type in PluginTypes(f.FullName))
                {
                    if (type.IsAbstract || type.IsInterface || !typeof(T).IsAssignableFrom(type))
                    {
                        continue;
                    }
                    try
                    {
                        if (Activator.CreateInstance(type) is T plugin)
                        {
                            result.Add(plugin);
                        }
                    }
                    catch (Exception ex)
                    {
                        Logging.Logging.Instance.LogWarning($"{type.FullName}: {ex.Message}");
                    }
                }
            }
            return result;
        }

        private static Type[] PluginTypes(string fileName)
        {
            Assembly asm;
            try
            {
                // Throws BadImageFormatException for native DLLs (e.g. hdf5.dll): not a plugin.
                AssemblyName.GetAssemblyName(fileName);
                asm = Assembly.LoadFrom(fileName);
            }
            catch (BadImageFormatException)
            {
                return Type.EmptyTypes;
            }
            catch (Exception ex)
            {
                Logging.Logging.Instance.LogWarning($"{fileName}: {ex.Message}");
                return Type.EmptyTypes;
            }

            // Plugins must reference NeuroInterfaces; skip libraries like ScottPlot quickly.
            if (!asm.GetReferencedAssemblies().Any(n => n.Name == InterfacesAssemblyName))
            {
                return Type.EmptyTypes;
            }

            try
            {
                return asm.GetTypes();
            }
            catch (ReflectionTypeLoadException ex)
            {
                Logging.Logging.Instance.LogWarning($"{fileName}: {ex.Message}");
                return ex.Types.Where(t => t != null).ToArray()!;
            }
        }
    }
}
