using System.Runtime.InteropServices;
using System.Text;
using HDF.PInvoke;

namespace BrainComputer.BrainRaw.Nwb
{
    /// <summary>
    /// Small HDF5 helpers for NWB: text is variable-length UTF-8, as pynwb and MatNWB write it.
    /// The caller holds <see cref="Hdf5.Sync"/>.
    /// </summary>
    internal static class H5io
    {
        public static void Check(long result, string what)
        {
            if (result < 0) { throw new IOException($"HDF5 failed: {what}"); }
        }

        /// <summary>Variable-length UTF-8 string type; close it after use.</summary>
        public static long TextType()
        {
            long type = H5T.copy(H5T.C_S1);
            H5T.set_size(type, H5T.VARIABLE);
            H5T.set_cset(type, H5T.cset_t.UTF8);
            return type;
        }

        private static long Space(int? length) => length == null
            ? H5S.create(H5S.class_t.SCALAR)
            : H5S.create_simple(1, new[] { (ulong)length.Value }, null);

        public static long CreateGroup(long loc, string name)
        {
            long g = H5G.create(loc, name, H5P.DEFAULT, H5P.DEFAULT, H5P.DEFAULT);
            Check(g, name);
            return g;
        }

        public static void Group(long loc, string name) => H5G.close(CreateGroup(loc, name));

        // ---- writing ----

        /// <summary>Text attribute: one string, or an array when <paramref name="array"/>.</summary>
        public static void Attribute(long obj, string name, string[] values, bool array)
            => WriteText(values, array, (type, space) => H5A.create(obj, name, type, space, H5P.DEFAULT, H5P.DEFAULT),
                (id, type, buf) => H5A.write(id, type, buf), id => H5A.close(id), name);

        public static void Attribute(long obj, string name, string value) => Attribute(obj, name, new[] { value }, false);

        public static void Attribute(long obj, string name, double value) => Scalar(obj, name, H5T.NATIVE_DOUBLE, new[] { value }, true);

        public static void Attribute(long obj, string name, int value) => Scalar(obj, name, H5T.NATIVE_INT32, new[] { value }, true);

        /// <summary>1-D integer attribute; not empty.</summary>
        public static void Attribute(long obj, string name, int[] values)
        {
            long space = H5S.create_simple(1, new[] { (ulong)values.Length }, null);
            long attr = H5A.create(obj, name, H5T.NATIVE_INT32, space, H5P.DEFAULT, H5P.DEFAULT);
            GCHandle handle = GCHandle.Alloc(values, GCHandleType.Pinned);
            try
            {
                Check(attr, name);
                Check(H5A.write(attr, H5T.NATIVE_INT32, handle.AddrOfPinnedObject()), name);
            }
            finally
            {
                handle.Free();
                if (attr >= 0) { H5A.close(attr); }
                H5S.close(space);
            }
        }

        /// <summary>1-D numeric attribute as doubles, or null.</summary>
        public static double[]? NumberAttributes(long loc, string path, string name)
        {
            if (!Exists(loc, path) || H5A.exists_by_name(loc, path, name, H5P.DEFAULT) <= 0) { return null; }
            long attr = H5A.open_by_name(loc, path, name, H5P.DEFAULT, H5P.DEFAULT);
            if (attr < 0) { return null; }
            long space = H5A.get_space(attr);
            try
            {
                var values = new double[Math.Max(1, H5S.get_simple_extent_npoints(space))];
                GCHandle handle = GCHandle.Alloc(values, GCHandleType.Pinned);
                try
                {
                    return H5A.read(attr, H5T.NATIVE_DOUBLE, handle.AddrOfPinnedObject()) < 0 ? null : values;
                }
                finally
                {
                    handle.Free();
                }
            }
            finally
            {
                H5S.close(space);
                H5A.close(attr);
            }
        }

        /// <summary>Integer dataset (scalar or 1-D) as longs, exactly, or null.</summary>
        public static long[]? IntegerDataset(long loc, string path)
        {
            if (!Exists(loc, path)) { return null; }
            long dset = H5D.open(loc, path, H5P.DEFAULT);
            if (dset < 0) { return null; }
            long space = H5D.get_space(dset);
            try
            {
                var values = new long[H5S.get_simple_extent_npoints(space)];
                GCHandle handle = GCHandle.Alloc(values, GCHandleType.Pinned);
                try
                {
                    return H5D.read(dset, H5T.NATIVE_INT64, H5S.ALL, H5S.ALL, H5P.DEFAULT, handle.AddrOfPinnedObject()) < 0 ? null : values;
                }
                finally
                {
                    handle.Free();
                }
            }
            finally
            {
                H5S.close(space);
                H5D.close(dset);
            }
        }

        /// <summary>Object reference attribute to the object at <paramref name="target"/> (absolute path).</summary>
        public static void ReferenceAttribute(long file, long obj, string name, string target)
        {
            var reference = new ulong[1];
            GCHandle handle = GCHandle.Alloc(reference, GCHandleType.Pinned);
            long space = H5S.create(H5S.class_t.SCALAR);
            long attr = -1;
            try
            {
                Check(H5R.create(handle.AddrOfPinnedObject(), file, target, H5R.type_t.OBJECT, -1), target);
                attr = H5A.create(obj, name, H5T.STD_REF_OBJ, space, H5P.DEFAULT, H5P.DEFAULT);
                Check(attr, name);
                Check(H5A.write(attr, H5T.STD_REF_OBJ, handle.AddrOfPinnedObject()), name);
            }
            finally
            {
                if (attr >= 0) { H5A.close(attr); }
                H5S.close(space);
                handle.Free();
            }
        }

        /// <summary>Text dataset: one string, or an array when <paramref name="array"/>.</summary>
        public static long Text(long loc, string name, string[] values, bool array, bool keepOpen = false)
        {
            long result = -1;
            WriteText(values, array, (type, space) => H5D.create(loc, name, type, space, H5P.DEFAULT, H5P.DEFAULT, H5P.DEFAULT),
                (id, type, buf) => H5D.write(id, type, H5S.ALL, H5S.ALL, H5P.DEFAULT, buf),
                id => { if (keepOpen) { result = id; } else { H5D.close(id); } }, name);
            return result;
        }

        public static void Text(long loc, string name, string value) => Text(loc, name, new[] { value }, false);

        /// <summary>Numeric dataset, 1-D or scalar; returns it open when <paramref name="keepOpen"/>.</summary>
        public static long Numbers<T>(long loc, string name, long type, T[] values, bool scalar = false, bool keepOpen = false)
            where T : struct
        {
            long space = Space(scalar ? null : values.Length);
            long dset = H5D.create(loc, name, type, space, H5P.DEFAULT, H5P.DEFAULT, H5P.DEFAULT);
            GCHandle handle = GCHandle.Alloc(values, GCHandleType.Pinned);
            try
            {
                Check(dset, name);
                Check(H5D.write(dset, type, H5S.ALL, H5S.ALL, H5P.DEFAULT, handle.AddrOfPinnedObject()), name);
            }
            catch
            {
                if (dset >= 0) { H5D.close(dset); }
                throw;
            }
            finally
            {
                handle.Free();
                H5S.close(space);
            }
            if (keepOpen) { return dset; }
            H5D.close(dset);
            return -1;
        }

        /// <summary>Dataset of object references to the objects at <paramref name="targets"/>.</summary>
        public static long References(long file, long loc, string name, string[] targets)
        {
            var references = new ulong[targets.Length];
            GCHandle handle = GCHandle.Alloc(references, GCHandleType.Pinned);
            long space = H5S.create_simple(1, new[] { (ulong)targets.Length }, null);
            long dset = -1;
            try
            {
                for (int i = 0; i < targets.Length; ++i)
                {
                    Check(H5R.create(handle.AddrOfPinnedObject() + 8 * i, file, targets[i], H5R.type_t.OBJECT, -1), targets[i]);
                }
                dset = H5D.create(loc, name, H5T.STD_REF_OBJ, space, H5P.DEFAULT, H5P.DEFAULT, H5P.DEFAULT);
                Check(dset, name);
                Check(H5D.write(dset, H5T.STD_REF_OBJ, H5S.ALL, H5S.ALL, H5P.DEFAULT, handle.AddrOfPinnedObject()), name);
                return dset;
            }
            catch
            {
                if (dset >= 0) { H5D.close(dset); }
                throw;
            }
            finally
            {
                H5S.close(space);
                handle.Free();
            }
        }

        private static void Scalar<T>(long obj, string name, long type, T[] value, bool attribute) where T : struct
        {
            long space = H5S.create(H5S.class_t.SCALAR);
            long attr = H5A.create(obj, name, type, space, H5P.DEFAULT, H5P.DEFAULT);
            GCHandle handle = GCHandle.Alloc(value, GCHandleType.Pinned);
            try
            {
                Check(attr, name);
                Check(H5A.write(attr, type, handle.AddrOfPinnedObject()), name);
            }
            finally
            {
                handle.Free();
                if (attr >= 0) { H5A.close(attr); }
                H5S.close(space);
            }
        }

        private static void WriteText(string[] values, bool array, Func<long, long, long> create, Func<long, long, IntPtr, int> write,
            Action<long> close, string what)
        {
            if (!array && values.Length != 1) { throw new ArgumentException("One value for a scalar.", nameof(values)); }
            long type = TextType();
            long space = Space(array ? values.Length : null);
            var pointers = new IntPtr[values.Length];
            GCHandle handle = default;
            long id = -1;
            try
            {
                for (int i = 0; i < values.Length; ++i) { pointers[i] = Marshal.StringToCoTaskMemUTF8(values[i] ?? ""); }
                handle = GCHandle.Alloc(pointers, GCHandleType.Pinned);
                id = create(type, space);
                Check(id, what);
                Check(write(id, type, handle.AddrOfPinnedObject()), what);
                close(id);
                id = -1;
            }
            finally
            {
                if (id >= 0) { close(id); }
                if (handle.IsAllocated) { handle.Free(); }
                foreach (IntPtr p in pointers) { if (p != IntPtr.Zero) { Marshal.FreeCoTaskMem(p); } }
                H5S.close(space);
                H5T.close(type);
            }
        }

        // ---- reading ----

        public static bool Exists(long loc, string path)
        {
            // Each part of the path must exist before the next is asked for.
            string current = path.StartsWith('/') ? "" : ".";
            foreach (string part in path.Split('/', StringSplitOptions.RemoveEmptyEntries))
            {
                current = current == "." ? part : current + "/" + part;
                if (H5L.exists(loc, current, H5P.DEFAULT) <= 0) { return false; }
            }
            return true;
        }

        /// <summary>Names of the links of a group, in name order.</summary>
        public static List<string> Children(long loc, string group)
        {
            var names = new List<string>();
            if (!Exists(loc, group)) { return names; }
            long g = H5G.open(loc, group, H5P.DEFAULT);
            if (g < 0) { return names; }
            try
            {
                ulong index = 0;
                H5L.iterate(g, HDF.PInvoke.H5.index_t.NAME, HDF.PInvoke.H5.iter_order_t.INC, ref index, (long id, IntPtr name, ref H5L.info_t info, IntPtr data) =>
                {
                    names.Add(Marshal.PtrToStringUTF8(name) ?? "");
                    return 0;
                }, IntPtr.Zero);
            }
            finally
            {
                H5G.close(g);
            }
            return names;
        }


        /// <summary>Text attribute of an object, or null when it has none.</summary>
        public static string? TextAttribute(long loc, string path, string name)
        {
            string[]? values = TextAttributes(loc, path, name);
            return values == null || values.Length == 0 ? null : values[0];
        }

        public static string[]? TextAttributes(long loc, string path, string name)
        {
            if (!Exists(loc, path) || H5A.exists_by_name(loc, path, name, H5P.DEFAULT) <= 0) { return null; }
            long attr = H5A.open_by_name(loc, path, name, H5P.DEFAULT, H5P.DEFAULT);
            if (attr < 0) { return null; }
            try
            {
                return ReadText(attr, H5A.get_type(attr), H5A.get_space(attr),
                    (memType, buf) => H5A.read(attr, memType, buf));
            }
            finally
            {
                H5A.close(attr);
            }
        }

        public static double? NumberAttribute(long loc, string path, string name)
        {
            if (!Exists(loc, path) || H5A.exists_by_name(loc, path, name, H5P.DEFAULT) <= 0) { return null; }
            long attr = H5A.open_by_name(loc, path, name, H5P.DEFAULT, H5P.DEFAULT);
            if (attr < 0) { return null; }
            var value = new double[1];
            GCHandle handle = GCHandle.Alloc(value, GCHandleType.Pinned);
            try
            {
                return H5A.read(attr, H5T.NATIVE_DOUBLE, handle.AddrOfPinnedObject()) < 0 ? null : value[0];
            }
            finally
            {
                handle.Free();
                H5A.close(attr);
            }
        }

        /// <summary>Text dataset (scalar or 1-D), or null when there is none.</summary>
        public static string[]? TextDataset(long loc, string path)
        {
            if (!Exists(loc, path)) { return null; }
            long dset = H5D.open(loc, path, H5P.DEFAULT);
            if (dset < 0) { return null; }
            try
            {
                return ReadText(dset, H5D.get_type(dset), H5D.get_space(dset),
                    (memType, buf) => H5D.read(dset, memType, H5S.ALL, H5S.ALL, H5P.DEFAULT, buf));
            }
            finally
            {
                H5D.close(dset);
            }
        }

        /// <summary>Numeric dataset (scalar or 1-D) as doubles, or null.</summary>
        public static double[]? NumberDataset(long loc, string path)
        {
            if (!Exists(loc, path)) { return null; }
            long dset = H5D.open(loc, path, H5P.DEFAULT);
            if (dset < 0) { return null; }
            long space = H5D.get_space(dset);
            try
            {
                long n = H5S.get_simple_extent_npoints(space);
                var values = new double[n];
                GCHandle handle = GCHandle.Alloc(values, GCHandleType.Pinned);
                try
                {
                    return H5D.read(dset, H5T.NATIVE_DOUBLE, H5S.ALL, H5S.ALL, H5P.DEFAULT, handle.AddrOfPinnedObject()) < 0 ? null : values;
                }
                finally
                {
                    handle.Free();
                }
            }
            finally
            {
                H5S.close(space);
                H5D.close(dset);
            }
        }

        /// <summary>Dimensions of a dataset.</summary>
        public static ulong[] Dimensions(long dset)
        {
            long space = H5D.get_space(dset);
            try
            {
                int rank = H5S.get_simple_extent_ndims(space);
                var dims = new ulong[Math.Max(0, rank)];
                if (rank > 0) { H5S.get_simple_extent_dims(space, dims, null); }
                return dims;
            }
            finally
            {
                H5S.close(space);
            }
        }

        /// <summary>Reads strings of either variable or fixed length; closes the type and space.</summary>
        private static string[]? ReadText(long id, long fileType, long space, Func<long, IntPtr, int> read)
        {
            try
            {
                if (H5T.get_class(fileType) != H5T.class_t.STRING) { return null; }
                long n = Math.Max(1, H5S.get_simple_extent_npoints(space));
                var result = new string[n];
                if (H5T.is_variable_str(fileType) > 0)
                {
                    long memType = TextType();
                    var pointers = new IntPtr[n];
                    GCHandle handle = GCHandle.Alloc(pointers, GCHandleType.Pinned);
                    try
                    {
                        if (read(memType, handle.AddrOfPinnedObject()) < 0) { return null; }
                        for (int i = 0; i < n; ++i) { result[i] = Marshal.PtrToStringUTF8(pointers[i]) ?? ""; }
                        H5D.vlen_reclaim(memType, space, H5P.DEFAULT, handle.AddrOfPinnedObject());
                    }
                    finally
                    {
                        handle.Free();
                        H5T.close(memType);
                    }
                }
                else
                {
                    int size = (int)H5T.get_size(fileType);
                    var bytes = new byte[n * size];
                    GCHandle handle = GCHandle.Alloc(bytes, GCHandleType.Pinned);
                    try
                    {
                        if (read(fileType, handle.AddrOfPinnedObject()) < 0) { return null; }
                    }
                    finally
                    {
                        handle.Free();
                    }
                    for (int i = 0; i < n; ++i)
                    {
                        int length = Array.IndexOf(bytes, (byte)0, i * size, size) is int z and >= 0 ? z - i * size : size;
                        result[i] = Encoding.UTF8.GetString(bytes, i * size, length);
                    }
                }
                return result;
            }
            finally
            {
                H5T.close(fileType);
                H5S.close(space);
            }
        }
    }
}
