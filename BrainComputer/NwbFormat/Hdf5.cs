namespace NwbFormat
{
    /// <summary>
    /// The HDF5 library may be built without thread safety: every HDF5 call of the application
    /// and its plugins is made under this lock.
    /// </summary>
    public static class Hdf5
    {
        /// <summary>The lock.</summary>
        public static readonly object Sync = new();
    }
}
