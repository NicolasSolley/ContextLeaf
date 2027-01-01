using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

class BuildIcon
{
    [STAThread]
    static void Main(string[] args)
    {
        int[] sizes = [16, 20, 24, 32, 40, 48, 64, 80, 96, 128, 256];
        using var file = new BinaryWriter(File.Create(args.Single()));
        file.Write((short)0);
        file.Write((short)1);
        file.Write((short)sizes.Length);
        using var images = new MemoryStream();
        foreach (int size in sizes)
        {
            var visual = new DrawingVisual();
            using (var context = visual.RenderOpen()) Notes.Pad.Draw(context, size);
            var bitmap = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(bitmap));
            using var frame = new MemoryStream();
            png.Save(frame);
            file.Write((byte)size);
            file.Write((byte)size);
            file.Write((short)0);
            file.Write((short)1);
            file.Write((short)32);
            file.Write((int)frame.Length);
            file.Write(6 + 16 * sizes.Length + (int)images.Length);
            frame.WriteTo(images);
        }
        images.WriteTo(file.BaseStream);
    }
}
