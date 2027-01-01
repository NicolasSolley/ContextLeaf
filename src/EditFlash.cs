using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;

namespace Notes;

// Keep review state in the pane, never in the document, clipboard or undo stack.
public sealed class EditFlash : FrameworkElement
{
    private const int SkimMs=1_000, ReadMs=27_000, FadeMs=800;
    private sealed class Edit(int start,int end,string author)
    {
        public readonly int Start=start, End=end;
        public readonly string Author=author;
        public List<Row> Rows=[];
    }
    // A single Markdown line can wrap across several screens.
    private sealed class Row(int start,Rect bounds,string author,long elapsed,int line)
    {
        public readonly int Start=start;
        public readonly int Line=line;
        public bool Reading;
        public readonly Rect Bounds=bounds;
        public readonly string Author=author;
        public long Elapsed=elapsed;
        public bool Done => Elapsed>=ReadMs+FadeMs;
        public double Opacity => Elapsed<=ReadMs ? 1 : .5+.5*Math.Cos(Math.PI*Math.Min(1d,(Elapsed-ReadMs)/(double)FadeMs));
    }

    private readonly DispatcherTimer clock=new(DispatcherPriority.Background);
    private readonly List<Row> visible=[];
    private readonly List<Row> timed=[];
    private readonly List<Row> rows=[];
    private Dictionary<int,Edit> edits=[];
    private string[] previous=[];
    private FrameworkElement? owner;
    private TextBox? title;
    private ScrollViewer scroll=null!;
    private Canvas lane=null!;
    private Window? window;
    private long lastTick;
    private bool queued, reflow;
    private Brush indicator=null!;
    private static readonly Brush Badge=Palette.EditBadge;
    private static readonly Brush Ink=Palette.EditInk;
    internal bool HasVisibleEdit => visible.Count!=0;

    public EditFlash()
    {
        IsHitTestVisible=false;
        ClipToBounds=true;
        Visibility=Visibility.Collapsed;
        clock.Tick+=(_,_)=>Refresh();
        Loaded+=(_,_)=>{
            window=Window.GetWindow(this);
            if(window!=null)
            {
                window.StateChanged+=WindowChanged;
                window.Activated+=WindowChanged;
                window.Deactivated+=WindowChanged;
            }
            Schedule(true);
        };
        Unloaded+=(_,_)=>{
            if(window!=null)
            {
                window.StateChanged-=WindowChanged;
                window.Activated-=WindowChanged;
                window.Deactivated-=WindowChanged;
            }
            window=null;
            Pause();
        };
        IsVisibleChanged+=(_,_)=>Schedule(true);
    }

    internal void Attach(ScrollViewer viewport,Canvas markers)
    {
        scroll=viewport;
        lane=markers;
        lane.Tag=viewport;
        indicator=(Brush)viewport.FindResource("FileChanged");
        scroll.ScrollChanged+=(_,e)=>{
            if(e.OriginalSource!=scroll) return;
            Schedule(e.ExtentHeightChange!=0 || e.ViewportWidthChange!=0 || e.ViewportHeightChange!=0);
        };
        scroll.IsVisibleChanged+=(_,_)=>Schedule(true);
        scroll.SizeChanged+=(_,_)=>Schedule(true);
    }

    private void WindowChanged(object? sender,EventArgs args) => Schedule(true);

    private bool CanRead => IsLoaded && IsVisible && owner?.IsVisible==true && scroll.IsVisible &&
        window is { WindowState:not WindowState.Minimized };

    private void Pause()
    {
        if(clock.IsEnabled)
        {
            clock.Stop();
            long delta=Environment.TickCount64-lastTick;
            foreach(var row in timed) row.Elapsed+=delta;
        }
        timed.Clear();
        visible.Clear();
    }

    internal void Clear()
    {
        Pause();
        edits.Clear();
        rows.Clear();
        previous=[];
        owner=title=null;
        lane.Children.Clear();
        Visibility=Visibility.Collapsed;
    }

    private void Schedule(bool measure)
    {
        if(edits.Count==0) return;
        if(!CanRead)
        {
            Pause();
            lane.Children.Clear();
            return;
        }
        reflow|=measure;
        if(queued) return;
        queued=true;
        Dispatcher.InvokeAsync(()=>{
            queued=false;
            Refresh();
        },DispatcherPriority.Loaded);
    }

    private void Refresh()
    {
        Pause();
        if(!CanRead || owner==null) return;
        if(reflow)
        {
            if(!owner.IsArrangeValid || !scroll.IsArrangeValid || ActualHeight<=0)
            {
                // WPF can send scroll notifications before the new document has a layout.
                Dispatcher.InvokeAsync(()=>{ if(owner?.IsArrangeValid==true) Schedule(true); },DispatcherPriority.ContextIdle);
                return;
            }
            LayoutRows();
            reflow=false;
        }
        bool expired=rows.RemoveAll(row=>row.Done)>0;
        if(rows.Count==0) { Clear(); return; }
        double top=scroll.VerticalOffset;
        long next=long.MaxValue;
        foreach(var row in rows)
        {
            double shown=Math.Min(row.Bounds.Bottom,top+ActualHeight)-Math.Max(row.Bounds.Top,top);
            if(shown>0) visible.Add(row);
            row.Reading=shown>=.8*Math.Min(row.Bounds.Height,ActualHeight);
            // A brief pass while scrolling doesn't consume the rest of the review.
            // After a second in view, let this row finish even off screen.
            if(!row.Reading && row.Elapsed<SkimMs) continue;
            timed.Add(row);
            long delay=shown<=0 ? ReadMs+FadeMs-row.Elapsed :
                row.Elapsed<ReadMs ? ReadMs-row.Elapsed : 33;
            next=Math.Min(next,delay);
        }
        // Keep changes visible alongside another app, but only charge reading
        // time while the reader is in this window.
        if(next!=long.MaxValue && window?.IsActive==true)
        {
            lastTick=Environment.TickCount64;
            clock.Interval=TimeSpan.FromMilliseconds(Math.Max(1,next));
            clock.Start();
        }
        if(expired || lane.Children.Count==0) BuildMarkers();
        InvalidateVisual();
    }

    // Each mark represents a document position, independent of the current scroll offset.
    // Group only overlapping hit targets. Repeated clicks visit the next screen in a group.
    private void BuildMarkers()
    {
        lane.Children.Clear();
        if(scroll.ScrollableHeight<=0 || ActualHeight<18) return;
        double Y(Row row)=>Math.Clamp(ActualHeight*(row.Bounds.Top+row.Bounds.Height/2)/
            Math.Max(1,scroll.ExtentHeight),9,ActualHeight-9);
        for(int i=0;i<rows.Count;)
        {
            double y=Y(rows[i]);
            int start=i++;
            while(i<rows.Count && Y(rows[i])-y<18) i++;
            var group=rows.GetRange(start,i-start);
            var button=new Button { Style=(Style)FindResource("EditMarker"), Foreground=indicator };
            int cursor=0;
            void Describe()
            {
                var row=group[cursor];
                var text=previous[row.Line].AsSpan(title==null ? 0 : 1).Trim();
                int at=Math.Max(0,Math.Min(row.Start-16,text.Length));
                if(at>0 && at<text.Length && char.IsLowSurrogate(text[at])) at--;
                var preview=text[at..Math.Min(text.Length,at+72)];
                if(preview.Length>0 && char.IsHighSurrogate(preview[^1])) preview=preview[..^1];
                string excerpt=(at>0 ? "…" : "")+preview.ToString()+(at+preview.Length<text.Length ? "…" : "");
                button.ToolTip=excerpt.Length>0 ? row.Author+"  ·  "+excerpt : row.Author;
                AutomationProperties.SetName(button,"Jump to edit · "+button.ToolTip);
            }
            Describe();
            button.Click+=(_,_)=>{
                var target=group[cursor].Bounds;
                var center=target.Top+target.Height/2;
                scroll.ScrollToVerticalOffset(Math.Clamp(center-scroll.ViewportHeight/2,0,scroll.ScrollableHeight));
                cursor=group.FindIndex(r=>r.Bounds.Top>center+scroll.ViewportHeight*.4);
                if(cursor<0) cursor=0;
                Describe();
            };
            Canvas.SetTop(button,y-9);
            lane.Children.Add(button);
        }
    }

    internal void Show(TextBox box,string before,string? name) =>
        Update(box,null,before.Split('\n'),box.Text.Split('\n'),name);

    internal static string[] Snapshot(NoteEditor editor,TextBox title) =>
        [ "T"+title.Text, ..editor.Document.Blocks.OfType<Paragraph>().Select(p=>
            (char)('A'+(int)(p.Tag is ParagraphKind k?k:ParagraphKind.Text))+
            new TextRange(p.ContentStart,p.ContentEnd).Text) ];

    internal void Show(NoteEditor editor,TextBox nameBox,string[] before,string? name) =>
        Update(editor,nameBox,before,Snapshot(editor,nameBox),name);

    private static int[] MarkdownMap(NoteEditor editor,string[] markdown)
    {
        int first=markdown[0].StartsWith("# ",StringComparison.Ordinal) ?
            (markdown.Length>1 && markdown[1].TrimEnd('\r').Length==0 ? 2 : 1) : 0;
        return [first==0 ? -1 : 0, ..editor.MarkdownLines(first)];
    }

    private static int FormattedLine(int[] map,int line)
    {
        int index=Array.BinarySearch(map,line);
        return index>=0 ? index : Math.Min(~index,map.Length-1);
    }

    // A closed note has no editor to receive the live diff. Recreate its
    // pending marks once the requested view has loaded, with fresh timers.
    internal void Restore(Note note,TextBox box,NoteEditor editor,TextBox nameBox,bool sourceMode)
    {
        if(note.UnreadLines is not { Length:>0 } lines) return;
        var markdown=note.Markdown.ReplaceLineEndings("\n").Split('\n');
        var map=sourceMode ? null : MarkdownMap(editor,markdown);
        var snapshot=sourceMode ? box.Text.Split('\n') : Snapshot(editor,nameBox);
        const string author="External edit";
        foreach(int line in lines)
        {
            if(line<0 || line>=markdown.Length) continue;
            int row=map==null ? line : FormattedLine(map,line);
            if(row<0 || row>=snapshot.Length) continue;
            int end=sourceMode ? snapshot[row].TrimEnd('\r').Length : snapshot[row].Length-1;
            edits[row]=new Edit(0,end,author);
        }
        if(edits.Count==0) return;
        previous=snapshot;
        owner=sourceMode ? box : editor;
        title=sourceMode ? null : nameBox;
        AutomationProperties.SetName(this,author);
        Visibility=Visibility.Visible;
        Schedule(true);
    }

    internal void SwitchView(TextBox box,NoteEditor editor,TextBox nameBox,bool sourceMode)
    {
        if(edits.Count==0) return;
        Pause();
        var markdown=box.Text.Split('\n');
        // Formatted paragraphs can absorb a blank line and hide Markdown syntax.
        // Use the rendered line if the exact fragment is only present in one view.
        var map=MarkdownMap(editor,markdown);
        var next=sourceMode ? markdown : Snapshot(editor,nameBox);
        var moved=new Dictionary<int,Edit>();
        foreach(var (line,edit) in edits)
        {
            if(edit.Rows.Count!=0 && edit.Rows.All(r=>r.Done)) continue;
            int to=sourceMode ? (line<map.Length ? map[line] : -1) : FormattedLine(map,line);
            if(to<0 || to>=next.Length) continue;
            string fromText=sourceMode ? previous[line][1..] : previous[line];
            string toText=sourceMode ? next[to].TrimEnd('\r') : next[to][1..];
            var fragment=fromText[edit.Start..edit.End];
            int at=fragment.Length>0 ? toText.IndexOf(fragment,StringComparison.Ordinal) : -1;
            if(at>=0 && toText.LastIndexOf(fragment,StringComparison.Ordinal)!=at) at=-1;
            var translated=at<0 ? new Edit(0,toText.Length,edit.Author) : new Edit(at,at+fragment.Length,edit.Author);
            translated.Rows=edit.Rows;
            moved[to]=translated;
        }
        if(moved.Count==0) { Clear(); return; }
        lane.Children.Clear();
        edits=moved;
        previous=next;
        owner=sourceMode ? box : editor;
        title=sourceMode ? null : nameBox;
        Schedule(true);
    }

    internal void LocalEdit()
    {
        // Typing removes the tint on the line being edited. Unrelated edits stay marked.
        if(owner is TextBox box) Update(box,null,previous,box.Text.Split('\n'),null);
        else if(owner is NoteEditor editor && title!=null) Update(editor,title,previous,Snapshot(editor,title),null);
    }

    private void Update(FrameworkElement target,TextBox? nameBox,string[] before,string[] after,string? author)
    {
        Pause();
        var carry=new int[after.Length];
        Array.Fill(carry,-1);
        var updated=new Dictionary<int,Edit>();
        foreach(var change in TextMerge.CompareLines(before,after,carry))
        {
            if(author==null) continue;
            int start=change.Start, end=change.End;
            if(nameBox!=null)
            {
                // The first character in a formatted snapshot is the block type.
                end=start==0 ? after[change.Line].Length-1 : end-1;
                start=Math.Max(0,start-1);
            }
            updated[change.Line]=new Edit(start,end,author);
        }
        // Rebind surviving marks to the new document, even after lines were inserted
        // above them. Never attribute an earlier edit to the most recent writer.
        if(target==owner)
            for(int line=0;line<carry.Length;line++)
                if(edits.TryGetValue(carry[line],out var prior) &&
                    (prior.Rows.Count==0 || prior.Rows.Any(row=>!row.Done)))
                    updated[line]=prior;
        if(updated.Count==0) { Clear(); return; }
        lane.Children.Clear();
        owner=target;
        title=nameBox;
        edits=updated;
        previous=after;
        AutomationProperties.SetName(this,author ?? updated.First().Value.Author);
        Visibility=Visibility.Visible;
        Schedule(true);
    }

    private void LayoutRows()
    {
        rows.Clear();
        lane.Children.Clear();
        if(owner is TextBox box)
        {
            int offset=0;
            for(int line=0;line<previous.Length;line++)
            {
                if(edits.TryGetValue(line,out var edit)) LayoutText(box,offset,edit,line);
                offset+=previous[line].Length+1;
            }
        }
        else if(owner is NoteEditor editor && title!=null)
        {
            if(edits.TryGetValue(0,out var heading)) LayoutText(title,0,heading,0);
            int line=0;
            foreach(var p in editor.Document.Blocks.OfType<Paragraph>())
                if(edits.TryGetValue(++line,out var edit)) LayoutSpan(editor,edit,line,(i,t)=>Position(p,i,t));
        }
    }

    private void LayoutText(TextBox box,int offset,Edit edit,int line)
    {
        int length=box.Text.Length;
        LayoutSpan(box,edit,line,(i,t)=>box.GetRectFromCharacterIndex(Math.Min(offset+i,length),t));
    }

    private void LayoutSpan(FrameworkElement target,Edit edit,int line,Func<int,bool,Rect> locate)
    {
        if(edit.Rows.Count!=0 && edit.Rows.All(row=>row.Done)) return;
        var transform=target.TransformToVisual(this);
        Rect PointAt(int i,bool trailing=false)
        {
            var r=locate(i,trailing);
            if(r.IsEmpty) return r;
            r=transform.TransformBounds(r);
            r.Offset(0,scroll.VerticalOffset);
            return r;
        }
        var pieces=new List<Row>();
        int at=edit.Start, old=0;
        do
        {
            var r=PointAt(at);
            if(r.IsEmpty) break;
            int limit=edit.End;
            if(limit>at+1 && PointAt(limit-1).Y>r.Y+r.Height*.6)
            {
                int lo=at;
                while(lo+1<limit)
                {
                    int mid=lo+(limit-lo)/2;
                    if(PointAt(mid).Y>r.Y+r.Height*.6) limit=mid;
                    else lo=mid;
                }
            }
            var end=limit>at ? PointAt(limit-1,true) : r;
            if(!end.IsEmpty)
            {
                var rect=new Rect(Math.Min(r.X,end.X)-2,r.Y,Math.Max(6,Math.Abs(end.X-r.X)+4),r.Height);
                while(old+1<edit.Rows.Count && edit.Rows[old+1].Start<=at) old++;
                long elapsed=edit.Rows.Count==0 ? 0 : edit.Rows[old].Elapsed;
                var row=new Row(at,rect,edit.Author,elapsed,line);
                pieces.Add(row);
                if(!row.Done) rows.Add(row);
            }
            at=limit;
        } while(at<edit.End);
        edit.Rows=pieces;
    }

    private static Rect Position(Paragraph block,int index,bool trailing)
    {
        var forward=LogicalDirection.Forward;
        var pointer=block.ContentStart;
        int offset=index+(trailing?1:0);
        while(pointer!=null && pointer.CompareTo(block.ContentEnd)<0)
        {
            int count=pointer.GetTextRunLength(forward);
            if(count>offset || (count>0 && count==offset && trailing))
            {
                var place=pointer.GetPositionAtOffset(offset,forward);
                return place.GetCharacterRect(trailing?LogicalDirection.Backward:forward);
            }
            offset-=count;
            pointer=pointer.GetNextContextPosition(forward);
        }
        return block.ContentEnd.GetCharacterRect(LogicalDirection.Backward);
    }

    protected override void OnRender(DrawingContext dc)
    {
        if(!CanRead || owner==null || visible.Count==0 || ActualWidth<5) return;
        foreach(var row in visible)
        {
            var rect=row.Bounds;
            rect.Offset(0,-scroll.VerticalOffset);
            dc.PushOpacity(row.Opacity);
            dc.DrawRoundedRectangle(Palette.EditTint,null,rect,3,3);
            dc.Pop();
        }
        var first=visible.FirstOrDefault(row=>row.Reading);
        if(first==null) return;
        var anchor=first.Bounds;
        anchor.Offset(0,-scroll.VerticalOffset);
        var label=new FormattedText(first.Author,CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight,new Typeface(new FontFamily("Segoe UI"),FontStyles.Normal,FontWeights.SemiBold,
            FontStretches.Normal),11.5,Ink,VisualTreeHelper.GetDpi(this).PixelsPerDip) {
                MaxTextWidth=Math.Max(12,Math.Min(165,ActualWidth-16)),MaxLineCount=1,Trimming=TextTrimming.CharacterEllipsis
            };
        double w=label.Width+14,h=label.Height+4;
        double center=anchor.Top+anchor.Height/2;
        // Use the page margin or empty space after the row. The badge must never
        // cover the previous line while the reader is inspecting a long-lived change.
        FrameworkElement target=title!=null && first.Line==0 ? title : owner;
        var transform=target.TransformToVisual(this);
        double left=transform.Transform(new Point()).X;
        double x=left-w-10;
        if(x<4 || owner is TextBox)
        {
            if(transform.Inverse is not { } inverse) return;
            double y=inverse.Transform(new Point(anchor.X,center)).Y;
            var right=new Point(Math.Max(1,target.ActualWidth-2),y);
            Rect last=Rect.Empty;
            if(target is TextBox box)
            {
                int index=box.GetCharacterIndexFromPoint(right,true);
                if(index>=0) last=box.GetRectFromCharacterIndex(index,true);
            }
            else if(target is NoteEditor editor && editor.GetPositionFromPoint(right,true) is { } end)
                last=end.GetCharacterRect(LogicalDirection.Backward);
            if(last.IsEmpty) return;
            var edge=transform.TransformBounds(last);
            if(center<edge.Top-2 || center>edge.Bottom+2) return;
            x=Math.Max(anchor.Right,edge.Right)+12;
            if(x+w>ActualWidth-32) return;
        }
        dc.PushOpacity(first.Opacity);
        dc.DrawRoundedRectangle(Badge,null,new Rect(x,center-h/2,w,h),5,5);
        dc.DrawText(label,new Point(x+7,center-label.Height/2));
        dc.Pop();
    }
}
