using System.Buffers.Binary;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;

namespace Notes;

// WPF normally draws just the outline. Read the default palette and backwards-
// compatible layer records supplied by Windows, leaving shaping to the font.
internal sealed class EmojiFont
{
    private readonly GlyphTypeface face;
    private readonly Dictionary<ushort,(int First,int Count)> layers = [];
    private readonly byte[] records, palette;
    private readonly Dictionary<string,DrawingImage?> cache = [];
    private static readonly Typeface Emoji = new("Segoe UI Emoji");
    internal static readonly Lazy<EmojiFont?> SystemFont = new(() =>
    {
        try { return Emoji.TryGetGlyphTypeface(out var face) ? new EmojiFont(face) : null; }
        catch (Exception ex) when (ex is IOException or ArgumentException or InvalidOperationException
            or NotSupportedException or UnauthorizedAccessException or OverflowException or InvalidDataException) { return null; }
    });

    private static ushort U16(byte[] b,int at) => BinaryPrimitives.ReadUInt16BigEndian(b.AsSpan(at,2));
    private static int I32(byte[] b,int at) => BinaryPrimitives.ReadInt32BigEndian(b.AsSpan(at,4));

    private EmojiFont(GlyphTypeface typeface)
    {
        face = typeface;
        using var stream = face.GetFontStream();
        byte[] Read(long at,int count)
        {
            if (at < 0 || count < 0 || at + count > stream.Length) throw new InvalidDataException();
            stream.Position = at;
            byte[] data = new byte[count];
            stream.ReadExactly(data);
            return data;
        }
        var tables = Read(12,16 * U16(Read(0,12),4));
        int Table(string name)
        {
            for (int i = 0; i < tables.Length; i += 16)
                if (Encoding.ASCII.GetString(tables,i,4) == name) return I32(tables,i+8);
            throw new NotSupportedException();
        }
        long colr = Table("COLR"), cpal = Table("CPAL");
        var h = Read(colr,14);
        var glyphs = Read(colr + I32(h,4),6 * U16(h,2));
        records = Read(colr + I32(h,8),4 * U16(h,12));
        for (int i=0; i<glyphs.Length; i+=6)
            layers[U16(glyphs,i)] = (U16(glyphs,i+2),U16(glyphs,i+4));
        var p = Read(cpal,14);
        palette = Read(cpal + I32(p,8) + U16(p,12)*4,4 * U16(p,2));
    }

    internal static IEnumerable<(int At,int Length,DrawingImage Image)> Find(string value)
    {
        for (int at=0; at<value.Length;)
        {
            if (value[at] < 0x2000 && (at+1 == value.Length || value[at+1] != '\uFE0F')) { at++; continue; }
            int length = StringInfo.GetNextTextElementLength(value.AsSpan(at));
            if ((char.IsHighSurrogate(value[at]) || length>1 || value[at] is >= '\u2190' and <= '\u2BFF') &&
                SystemFont.Value?.Glyph(value.Substring(at,length)) is { } image)
                yield return (at,length,image);
            at += length;
        }
    }

    private ushort Shape(string element)
    {
        if (!Rune.TryGetRuneAt(element,0,out var rune)) return 0;
        if (element.Length == rune.Utf16SequenceLength || element.AsSpan(rune.Utf16SequenceLength).SequenceEqual("\uFE0F"))
            return face.CharacterToGlyphMap.TryGetValue(rune.Value,out var glyph) ? glyph : (ushort)0;
        // Use the shaped ligature for skin tones, ZWJ sequences and flags.
        var drawing = new DrawingGroup();
        using (var dc = drawing.Open())
            dc.DrawText(new FormattedText(element,CultureInfo.InvariantCulture,FlowDirection.LeftToRight,
                Emoji,32,Brushes.White,1),new Point());
        var runs = drawing.Children.OfType<GlyphRunDrawing>().ToArray();
        return runs.Length == 1 && runs[0].GlyphRun.GlyphIndices.Count == 1
            ? runs[0].GlyphRun.GlyphIndices[0] : (ushort)0;
    }

    public DrawingImage? Glyph(string element)
    {
        if (cache.TryGetValue(element,out var cached)) return cached;
        if (element.Length > 64) return null;
        if (cache.Count >= 512) cache.Clear();
        cache[element] = null;
        try { return cache[element] = DrawGlyph(element); }
        catch (Exception ex) when (ex is IOException or ArgumentException or InvalidOperationException
            or NotSupportedException or OverflowException) { return null; }
    }

    private DrawingImage? DrawGlyph(string element)
    {
        if (element.Contains('\uFE0E') || !layers.TryGetValue(Shape(element),out var layer) ||
            layer.Count == 0 || (layer.First+layer.Count)*4 > records.Length) return null;
        var drawing = new DrawingGroup();
        using (var dc = drawing.Open())
        {
            for (int i=layer.First; i<layer.First+layer.Count; i++)
            {
                var index = U16(records,4*i);
                int p = 4 * U16(records,4*i+2);
                if (index >= face.GlyphCount) return null;
                var brush = p+3 >= palette.Length ? Brushes.White :
                    new SolidColorBrush(Color.FromArgb(palette[p+3],palette[p+2],palette[p+1],palette[p]));
                dc.DrawGeometry(brush,null,face.GetGlyphOutline(index,64,64));
            }
        }
        if (drawing.Bounds.IsEmpty || drawing.Bounds.Width <= 0 || drawing.Bounds.Height <= 0) return null;
        var image = new DrawingImage(drawing);
        image.Freeze();
        return image;
    }
}

// Keep the actual Unicode in a text run so trimming, wrapping and automation
// still see the original label. Only its paint comes from the color font.
internal static class EmojiLabels
{
    internal static TextBlock SetLabel(this TextBlock label,string value,string? match=null)
    {
        if (string.IsNullOrEmpty(match) && label.Text==value) return label;
        label.Text=value;
        int next=0;
        int hit=string.IsNullOrEmpty(match) ? -1 : value.IndexOf(match,StringComparison.OrdinalIgnoreCase);
        void AppendText(int end)
        {
            while (hit>=0 && hit<end)
            {
                if (hit>next)
                {
                    label.Inlines.Add(new Run(value[next..hit]));
                    next=hit;
                }
                int stop=hit+match!.Length;
                if (stop>next)
                {
                    label.Inlines.Add(new Run(value[next..Math.Min(end,stop)]) {
                        Foreground=Palette.TitleInk,Background=Palette.SearchMatch,FontWeight=FontWeights.SemiBold });
                    next=Math.Min(end,stop);
                }
                if (stop>end) return;
                hit=value.IndexOf(match,stop,StringComparison.OrdinalIgnoreCase);
            }
            if (next<end) label.Inlines.Add(new Run(value[next..end]));
        }

        if (hit>=0) label.Inlines.Clear();
        foreach(var (at,length,image) in EmojiFont.Find(value))
        {
            if (next==0 && hit<0) label.Inlines.Clear();
            AppendText(at);
            var brush=new ImageBrush(image) { Stretch=Stretch.Uniform, Viewport=new Rect(.04,.04,.92,.92) };
            brush.Freeze();
            label.Inlines.Add(new Run(value.Substring(at,length)) { Foreground=Brushes.Transparent, Background=brush });
            next=at+length;
        }
        if (next!=0 || hit>=0) AppendText(value.Length);
        return label;
    }
}

// Bind the value separately so building runs never replaces a WPF binding.
public sealed class EmojiLabel : TextBlock
{
    public static readonly DependencyProperty ValueProperty=DependencyProperty.Register(
        nameof(Value),typeof(string),typeof(EmojiLabel),
        new PropertyMetadata("",(d,e)=>((EmojiLabel)d).SetLabel(e.NewValue as string ?? "")));
    public string Value { get=>(string)GetValue(ValueProperty); set=>SetValue(ValueProperty,value); }
}

// A non-interactive paint layer preserves the actual text, caret, undo and selection.
// Never insert UI elements in an editable run or replace characters on the clipboard.
public sealed class ColorEmoji : FrameworkElement
{
    private TextBoxBase editor = null!;
    private Brush surface = null!;
    private readonly List<(TextPointer? Pointer,int At,int Length,int Index,double Size,DrawingImage Image)> glyphs = [];
    private bool dirty = true, waitingForLayout;
    private string layoutText = "";
    private ScrollViewer? viewport;

    internal void Attach(TextBoxBase input, Brush background, ScrollViewer? scroll=null)
    {
        editor = input;
        TextGeometry.Register(input,this);
        viewport=scroll;
        if(scroll!=null) scroll.ScrollChanged+=(_,_)=>{
            if(IsVisible && glyphs.Count>0 && layoutText.Length>TextGeometry.WindowThreshold) InvalidateVisual();
        };
        surface = background;
        input.TextChanged += (_,_) => { dirty = true; RequestLayoutPaint(); };
        input.SizeChanged += (_,_) => RequestLayoutPaint();
        input.IsVisibleChanged += (_,_) => RequestLayoutPaint();
        input.LayoutUpdated += (_,_) =>
        {
            // FlowDocument can finish reflow after the overlay's render pass,
            // even if the text still occupies exactly the same amount of space.
            if (!waitingForLayout || !input.IsVisible || !input.IsArrangeValid ||
                input is RichTextBox rich && !rich.Document.ContentStart.HasValidLayout) return;
            waitingForLayout = false;
            InvalidateVisual();
        };
        input.AddHandler(ScrollViewer.ScrollChangedEvent,new ScrollChangedEventHandler((_,_) => InvalidateVisual()));
        input.SelectionChanged += (_,_) => { if (glyphs.Count != 0) InvalidateVisual(); };
    }

    private void RequestLayoutPaint()
    {
        waitingForLayout = true;
        InvalidateVisual();
    }

    private void Scan(string value, TextPointer? start, double size, int offset=0)
    {
        foreach (var (at,length,image) in EmojiFont.Find(value))
            glyphs.Add((start,at,length,offset+at,size,image));
    }

    private void Collect()
    {
        glyphs.Clear();
        if (editor is TextBox box) Scan(layoutText=box.Text,null,box.FontSize);
        else if (editor is RichTextBox rich)
        {
            var all = new StringBuilder();
            for (var p = rich.Document.ContentStart; p != null; p = p.GetNextContextPosition(LogicalDirection.Forward))
                if (p.GetPointerContext(LogicalDirection.Forward) == TextPointerContext.Text)
                {
                    string value=p.GetTextInRun(LogicalDirection.Forward);
                    Scan(value,p,(p.Parent as TextElement)?.FontSize ?? rich.FontSize,all.Length);
                    all.Append(value);
                }
            layoutText=glyphs.Count>0 ? all.ToString() : "";
        }
        dirty = false;
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (editor == null || !editor.IsVisible || ActualWidth <= 0) return;
        if (!editor.IsArrangeValid || editor is RichTextBox document && !document.Document.ContentStart.HasValidLayout)
        {
            waitingForLayout = true;
            return;
        }
        waitingForLayout = false;
        if (dirty) Collect();
        if (glyphs.Count == 0) return;
        var offset = editor.TranslatePoint(new Point(),this);
        var geometry=TextGeometry.Get(editor,layoutText,viewport);
        int selectionStart=0, selectionEnd=0;
        if(editor is TextBox source)
        {
            selectionStart=source.SelectionStart;
            selectionEnd=selectionStart+source.SelectionLength;
        }
        foreach (var (pointer,at,length,index,size,image) in glyphs)
        {
            Rect first, last;
            bool selected;
            if (editor is TextBox box)
            {
                if(at<geometry.Start) continue;
                if(at>=geometry.End) break;
                first = geometry.Position(box,at);
                last = geometry.Position(box,at+length-1,true);
                selected = selectionStart<=at && at<selectionEnd;
            }
            else
            {
                var rich = (RichTextBox)editor;
                if (rich.Selection.IsEmpty && geometry.TryRect(index,false,out first) &&
                    geometry.TryRect(index+length-1,true,out last)) selected=false;
                else
                {
                    var start = pointer!.GetPositionAtOffset(at);
                    var end = start?.GetPositionAtOffset(length);
                    if (start == null || end == null || !start.HasValidLayout) continue;
                    first = start.GetCharacterRect(LogicalDirection.Forward);
                    last = end.GetCharacterRect(LogicalDirection.Backward);
                    selected = rich.Selection.Start.CompareTo(start)<=0 && rich.Selection.End.CompareTo(start)>0;
                }
            }
            if (first.IsEmpty || last.IsEmpty || Math.Abs(first.Y-last.Y)>2) continue;
            double width = Math.Abs(last.X-first.X);
            if (width < 2) continue;
            var cell = new Rect(offset.X+Math.Min(first.X,last.X),offset.Y+first.Y,width,first.Height);
            dc.DrawRectangle(surface,null,cell);
            if (selected) dc.DrawRectangle(SystemColors.HighlightBrush,null,cell);
            double scale = Math.Min(Math.Min(width,size)/image.Width,Math.Min(cell.Height,size)/image.Height);
            double w = image.Width*scale, h = image.Height*scale;
            dc.DrawImage(image,new Rect(cell.X+(width-w)/2,cell.Y+(cell.Height-h)/2,w,h));
        }
    }
}
