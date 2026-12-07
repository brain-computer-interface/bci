using System.ComponentModel;

namespace BrainComputer.BrainRaw.Nwb
{
    /// <summary>
    /// What an NWB file says about the session, the device and the electrodes. Only what the user
    /// enters is written: empty fields are left out of the file.
    /// </summary>
    internal sealed class NwbInfo
    {
        [Category("Session"), DisplayName("Description"), Description("What was recorded (NWB session_description; required).")]
        public string SessionDescription { get; set; } = "Recording";

        [Category("Session"), DisplayName("Start time"), Description("When the recording started (NWB session_start_time).")]
        public DateTimeOffset SessionStart { get; set; } = DateTimeOffset.Now;

        [Category("Session"), DisplayName("Identifier"), Description("Unique identifier of the file; empty: the recording's own.")]
        public string Identifier { get; set; } = "";

        [Category("Session"), DisplayName("Session id"), Description("Lab-specific id of the session.")]
        public string SessionId { get; set; } = "";

        [Category("Session"), DisplayName("Experimenter"), Description("Who recorded; several names separated by ';'.")]
        public string Experimenter { get; set; } = "";

        [Category("Session"), DisplayName("Lab")]
        public string Lab { get; set; } = "";

        [Category("Session"), DisplayName("Institution")]
        public string Institution { get; set; } = "";

        [Category("Session"), DisplayName("Experiment"), Description("General description of the experiment.")]
        public string ExperimentDescription { get; set; } = "";

        [Category("Device"), DisplayName("Name"), Description("Name of the recording device.")]
        public string DeviceName { get; set; } = "array";

        [Category("Device"), DisplayName("Description")]
        public string DeviceDescription { get; set; } = "";

        [Category("Device"), DisplayName("Manufacturer")]
        public string DeviceManufacturer { get; set; } = "";

        [Category("Electrodes"), DisplayName("Location"), Description("Where the electrodes are: tissue, culture, brain area (required by NWB).")]
        public string Location { get; set; } = "unknown";

        [Category("Electrodes"), DisplayName("Group description")]
        public string GroupDescription { get; set; } = "electrode array";

        [Category("Electrodes"), DisplayName("Pitch, µm"), Description("Distance between neighbouring electrodes; 0: unknown, no positions are written.")]
        public double PitchMicrometers { get; set; }
    }
}
