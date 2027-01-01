using System.Windows;
using System.Windows.Media;

namespace Notes;

// The window mark and the generated multi-resolution Windows icon share this drawing.
public sealed class Pad : FrameworkElement
{
    protected override void OnRender(DrawingContext context) =>
        Draw(context, Math.Min(ActualWidth, ActualHeight));

    public static void Draw(DrawingContext context, double size)
    {
        context.PushTransform(new ScaleTransform(size / 24, size / 24));
        void Box(double x, double y, double w, double h, double r, uint rgb)
        {
            var color = Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
            context.DrawRoundedRectangle(new SolidColorBrush(color), null, new Rect(x, y, w, h), r, r);
        }
        Box(2, 2, 20, 21, 4, 0x4994DF);
        Box(2, 5, 20, 16, 2, 0xB6DCFF);
        for (var j = 0; j < 4; j++) Box(5 + 4 * j, .5, 2, 6, 1, 0x3869AA);
        for (var j = 0; j < 3; j++) Box(5, 9 + 4 * j, j == 2 ? 8 : 14, 1.25, .5, 0x4A7ABA);
        context.Pop();
    }
}
