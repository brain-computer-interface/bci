using Xunit;

namespace BrainComputer.Tests
{
    public class AppIconTests
    {
        [Fact]
        public void Logo_IsEmbeddedWithItsSizes()
        {
            var icon = ControlsUI.AppIcon.Icon;
            Assert.Same(icon, ControlsUI.AppIcon.Icon);
            using var small = new System.Drawing.Icon(icon, 16, 16);
            Assert.Equal(16, small.Width);

            // The ICO directory: 16 to 256 px (256 is written as 0).
            using var stream = typeof(ControlsUI.AppIcon).Assembly.GetManifestResourceStream("ControlsUI.logo.ico")!;
            using var reader = new BinaryReader(stream);
            reader.ReadUInt16();
            Assert.Equal(1, reader.ReadUInt16());
            int count = reader.ReadUInt16();
            var sizes = new List<int>();
            for (int i = 0; i < count; ++i)
            {
                int w = reader.ReadByte();
                sizes.Add(w == 0 ? 256 : w);
                reader.ReadBytes(15);
            }
            Assert.Equal(new[] { 16, 24, 32, 48, 64, 128, 256 }, sizes.OrderBy(s => s));
        }
    }
}
