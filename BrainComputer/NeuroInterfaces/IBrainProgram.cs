namespace NeuroInterfaces
{
    /// <summary>
    /// A program plugin: something run on a culture or with it, e.g. a closed-loop game,
    /// with a window of its own under the Program menu.
    /// </summary>
    public interface IBrainProgram
    {
        /// <summary>Name shown in the menu.</summary>
        string Name { get; }

        /// <summary>Window content; created on first use, on the UI thread.</summary>
        System.Windows.Forms.Control Control { get; }
    }
}
