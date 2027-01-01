using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace Notes;

// TextBox.GetRectFromCharacterIndex can reformat a wrapped line on every call.
// Read the glyph placements WPF has already laid out once, then share the result
// across the gutter, Markdown colors and emoji. Never estimate a caret or edit text.
internal sealed class TextGeometry
{
    private readonly record struct Cell(float X,float Right,float Y,float Height);
    private static readonly ConditionalWeakTable<TextBoxBase,TextGeometry> maps=new();
    private Cell[] cells=[];
    private readonly List<(int Index,double Y)> starts=[];
    private bool dirty=true, retried;
    private readonly List<FrameworkElement> layers=[];
    internal static void Register(TextBoxBase editor,FrameworkElement layer) =>
        maps.GetValue(editor,static input=>new TextGeometry(input)).layers.Add(layer);
    private Size size;
    private double dpi;
    private double from, to;
    internal int Start { get; private set; }
    internal int End { get; private set; }
    internal const int WindowThreshold = 8192;

    private TextGeometry(TextBoxBase editor)
    {
        editor.TextChanged+=(_,_)=>{ dirty=true; retried=false; };
    }

    internal static TextGeometry Get(TextBoxBase editor,string text,ScrollViewer? scroll=null)
    {
        var map=maps.GetValue(editor,static input=>new TextGeometry(input));
        var dpi=VisualTreeHelper.GetDpi(editor).PixelsPerDip;
        bool windowed=editor is TextBox && scroll!=null && text.Length>WindowThreshold;
        double top=windowed ? scroll!.TranslatePoint(new Point(),editor).Y : 0;
        double bottom=windowed ? scroll!.TranslatePoint(new Point(0,scroll.ActualHeight),editor).Y : editor.ActualHeight;
        if(!map.dirty && map.size==editor.RenderSize && map.dpi==dpi &&
           top-48>=map.from && bottom+48<=map.to) return map;
        // Keep a screen of overscan so ordinary wheel ticks reuse the last layout.
        double extra=Math.Max(128,bottom-top);
        map.from=windowed ? top-extra : double.NegativeInfinity;
        map.to=windowed ? bottom+extra : double.PositiveInfinity;
        map.Start=0;
        map.End=text.Length;
        if(map.size!=editor.RenderSize) map.retried=false;
        map.size=editor.RenderSize;
        map.dpi=dpi;
        map.dirty=false;
        map.starts.Clear();
        if(map.cells.Length==text.Length) Array.Clear(map.cells);
        else map.cells=new Cell[text.Length];
        int at=0;
        bool source=editor is TextBox;
        double lineHeight=editor.FontFamily.LineSpacing*editor.FontSize;
        // Fall back to native positions for IME, bidi or incompletely laid out text.
        bool Append(GlyphRun run,Point origin)
        {
            var chars=run.Characters;
            if(chars==null || chars.Count==0 || run.IsSideways || (run.BidiLevel&1)!=0) return false;
            while(at<text.Length && text[at]!=chars[0] && char.IsWhiteSpace(text[at])) at++;
            if(at+chars.Count>text.Length) return false;
            var cluster=run.ClusterMap;
            bool oneToOne=cluster==null || cluster.Count==0;
            if(oneToOne ? chars.Count!=run.AdvanceWidths.Count : cluster!.Count!=chars.Count) return false;
            double x=origin.X+run.BaselineOrigin.X;
            double y=origin.Y;
            double h=lineHeight;
            if(!source)
            {
                var bounds=run.ComputeAlignmentBox();
                y+=run.BaselineOrigin.Y+bounds.Top;
                h=bounds.Height;
            }
            if(source && (map.starts.Count==0 || y>map.starts[^1].Y+.5)) map.starts.Add((at,y));
            for(int i=0;i<chars.Count;)
            {
                int end=i+1;
                if(!oneToOne) while(end<chars.Count && cluster![end]==cluster[i]) end++;
                int g=oneToOne ? i : cluster![i];
                int limit=end==chars.Count ? run.AdvanceWidths.Count : oneToOne ? end : cluster![end];
                if(g>=limit || limit>run.AdvanceWidths.Count) return false;
                double left=x;
                for(;g<limit;g++) x+=run.AdvanceWidths[g];
                var cell=new Cell((float)left,(float)x,(float)y,(float)h);
                for(;i<end;i++)
                {
                    if(text[at]!=chars[i]) return false;
                    map.cells[at++]=cell;
                }
            }
            return true;
        }
        // WPF may replace one edited line's visual at the end of the collection.
        // Re-establish reading order before associating glyphs with source offsets.
        var groups=new List<(Point Origin,DrawingGroup Group)>();
        void Collect(Visual visual)
        {
            int count=VisualTreeHelper.GetChildrenCount(visual);
            if(count==0)
            {
                var point=visual.TransformToAncestor(editor).Transform(new Point());
                if(point.Y>=map.from && point.Y<=map.to && VisualTreeHelper.GetDrawing(visual) is { } group)
                    groups.Add((point,group));
                return;
            }
            for(int i=0;i<count;i++)
                if(VisualTreeHelper.GetChild(visual,i) is Visual child) Collect(child);
        }
        bool Read(DrawingGroup group,Point origin)
        {
            foreach(var drawing in group.Children)
            {
                if(drawing is DrawingGroup nested)
                {
                    if(!Read(nested,origin)) return false;
                }
                else if(drawing is GlyphRunDrawing { GlyphRun: { } run })
                {
                    if(windowed && at==0 && origin.Y>0 && editor is TextBox box)
                        at=map.Start=Math.Max(0,box.GetCharacterIndexFromPoint(new Point(0,origin.Y+2),true));
                    if(!Append(run,origin)) return false;
                }
            }
            return true;
        }
        if(text.Length>0) Collect(editor);
        if(source) groups.Sort(static (a,b)=>a.Origin.Y.CompareTo(b.Origin.Y));
        if(!groups.All(g=>Read(g.Group,g.Origin)) || (!windowed && !text.AsSpan(at).Trim().IsEmpty)
            || (windowed && at==0))
        {
            // The editor and its overlays may arrange in separate passes after an
            // in-place edit. Retry once with the committed visuals, then use native
            // character positions for layouts we cannot map.
            if(!map.retried)
            {
                map.retried=true;
                editor.Dispatcher.InvokeAsync(()=>{
                    map.dirty=true;
                    foreach(var layer in map.layers) layer.InvalidateVisual();
                },System.Windows.Threading.DispatcherPriority.Loaded);
            }
            map.cells=[];
            map.starts.Clear();
            if(windowed && editor is TextBox box)
            {
                map.Start=Math.Max(0,box.GetCharacterIndexFromPoint(new Point(0,Math.Max(0,map.from)),true));
                map.End=box.GetCharacterIndexFromPoint(new Point(box.ActualWidth,map.to+24),true);
                if(map.End<map.Start) map.End=text.Length;
            }
        }
        else if(windowed) map.End=at;
        return map;
    }

    internal bool TryRect(int at,bool trailing,out Rect rect)
    {
        if((uint)at<(uint)cells.Length && cells[at].Height>0)
        {
            var c=cells[at];
            rect=new Rect(trailing ? c.Right : c.X,c.Y,0,c.Height);
            return true;
        }
        rect=Rect.Empty;
        return false;
    }

    internal Rect Position(TextBox box,int at,bool trailing=false) =>
        TryRect(at,trailing,out var rect) ? rect : box.GetRectFromCharacterIndex(at,trailing);

    internal int First(TextBox box,double top)
    {
        if(top<=0) return 0;
        if(starts.Count==0) return Math.Max(0,box.GetCharacterIndexFromPoint(new Point(0,top),true));
        int lo=0, hi=starts.Count;
        while(lo+1<hi)
        {
            int mid=(lo+hi)/2;
            if(starts[mid].Y<=top) lo=mid; else hi=mid;
        }
        return starts[lo].Index;
    }
}
