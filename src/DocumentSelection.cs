using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Notes;

public partial class NotePane
{
    // Keep native selection, links and editing within each field. Take over only
    // for a drag from the page margins or one crossing the title/body boundary.
    private readonly record struct Hit(TextBoxBase Field,int Index=0,TextPointer? Position=null);
    private Hit? anchor;
    private Point pressed;
    private bool fromMargin, joined, selecting;
    private readonly DispatcherTimer edgeScroll=new() { Interval=TimeSpan.FromMilliseconds(16) };
    internal Action<string> CopyText { get; set; } = Clipboard.SetText;

    private void InitializeSelection()
    {
        PageScroll.PreviewMouseDown+=BeginSelection;
        PageScroll.PreviewMouseMove+=DragSelection;
        PageScroll.PreviewMouseUp+=(_,e)=>{
            if(e.ChangedButton!=MouseButton.Left) return;
            if(PageScroll.IsMouseCaptured && anchor!=null)
            {
                ExtendSelection(e.GetPosition(PageScroll));
                e.Handled=true;
            }
            StopDrag();
        };
        PageScroll.LostMouseCapture+=(_,e)=>{ if(e.OriginalSource==PageScroll) StopDrag(); };
        Unloaded+=(_,_)=>StopDrag();
        edgeScroll.Tick+=(_,_)=>{
            if(!PageScroll.IsMouseCaptured || Mouse.LeftButton!=MouseButtonState.Pressed) { StopDrag(); return; }
            var point=Mouse.GetPosition(PageScroll);
            double delta=point.Y-Math.Clamp(point.Y,0,PageScroll.ViewportHeight);
            if(delta==0) { edgeScroll.Stop(); return; }
            PageScroll.ScrollToVerticalOffset(PageScroll.VerticalOffset+Math.Clamp(delta*.4,-50,50));
            ExtendSelection(point);
        };
        Editor.SelectionChanged+=(_,_)=>SelectionChangedByUser(Editor);
        NameBox.SelectionChanged+=(_,_)=>SelectionChangedByUser(NameBox);
        NameBox.SizeChanged+=(_,_)=>DrawTitleSelection();
        CommandManager.AddPreviewCanExecuteHandler(PageScroll,(_,e)=>{
            if(joined && e.Command==ApplicationCommands.Copy) { e.CanExecute=true; e.Handled=true; }
        });
        CommandManager.AddPreviewExecutedHandler(PageScroll,(_,e)=>{
            if(joined && e.Command==ApplicationCommands.Copy)
            {
                CopyText(NameBox.SelectedText+"\r\n\r\n"+Editor.SelectedProse());
                e.Handled=true;
            }
            else if(e.Command==ApplicationCommands.SelectAll && e.OriginalSource==Editor && NameBox.Text.Length>0)
            {
                SelectRange(new Hit(NameBox),new Hit(Editor,Position:BodyEnd));
                e.Handled=true;
            }
        });
    }

    private void StopDrag()
    {
        if(anchor==null) return;
        anchor=null;
        edgeScroll.Stop();
        if(PageScroll.IsMouseCaptured) PageScroll.ReleaseMouseCapture();
    }

    private void SelectionChangedByUser(TextBoxBase field)
    {
        if(!joined || selecting) return;
        joined=false;
        TitleSelection.Data=null;
        if(field==Editor) NameBox.Select(NameBox.SelectionStart,0);
        else Editor.Selection.Select(Editor.CaretPosition,Editor.CaretPosition);
    }

    private void BeginSelection(object sender,MouseButtonEventArgs e)
    {
        if(e.ChangedButton!=MouseButton.Left) return;
        StopDrag();
        if(e.ClickCount!=1 || Keyboard.Modifiers!=ModifierKeys.None ||
            Item==null || (!sourceMode && !Editor.IsEnabled)) return;
        if(joined)
        {
            SelectionChangedByUser(Editor);
            Editor.Selection.Select(Editor.CaretPosition,Editor.CaretPosition);
        }
        TextBoxBase? field=null;
        for(var node=e.OriginalSource as DependencyObject;node!=null && node!=PageScroll;)
        {
            if(node is ButtonBase or ScrollBar or Thumb) return;
            if(node is TextBoxBase input) { field=input; break; }
            node=node is FrameworkContentElement content ? content.Parent ?? ContentOperations.GetParent(content)
                : node is Visual visual ? VisualTreeHelper.GetParent(visual) : null;
        }
        pressed=e.GetPosition(PageScroll);
        anchor=HitTestText(pressed);
        fromMargin=field==null;
        if(fromMargin)
        {
            if(!PageScroll.CaptureMouse()) { anchor=null; return; }
            e.Handled=true;
        }
    }

    private void DragSelection(object sender,MouseEventArgs e)
    {
        if(anchor is not { } start) return;
        if(e.LeftButton!=MouseButtonState.Pressed) { StopDrag(); return; }
        var point=e.GetPosition(PageScroll);
        if(!PageScroll.IsMouseCaptured)
        {
            if(!fromMargin && point.Y>=0 && point.Y<=PageScroll.ViewportHeight &&
                (sourceMode || (start.Field==NameBox)==(PageScroll.TranslatePoint(point,NameBox).Y<NameBox.ActualHeight))) return;
            if(!PageScroll.CaptureMouse()) { StopDrag(); return; }
        }
        ExtendSelection(point);
        if(point.Y<0 || point.Y>PageScroll.ViewportHeight) edgeScroll.Start();
        else edgeScroll.Stop();
        e.Handled=true;
    }

    private void ExtendSelection(Point point)
    {
        if(anchor is not { } start) return;
        if(fromMargin && (point-pressed).Length<SystemParameters.MinimumHorizontalDragDistance) return;
        var end=HitTestText(point);
        var target=start.Field==end.Field ? start.Field : Editor;
        if(!target.IsKeyboardFocused) target.Focus();
        SelectRange(start,end);
    }

    private TextPointer BodyStart=>Editor.Document.ContentStart.GetInsertionPosition(LogicalDirection.Forward);
    private TextPointer BodyEnd=>Editor.Document.ContentEnd.GetInsertionPosition(LogicalDirection.Backward);

    private Hit HitTestText(Point point)
    {
        if(sourceMode) return HitBox(Source,PageScroll.TranslatePoint(point,Source));
        var heading=PageScroll.TranslatePoint(point,NameBox);
        if(heading.Y<NameBox.ActualHeight) return HitBox(NameBox,heading);
        var body=PageScroll.TranslatePoint(point,Editor);
        if(body.Y<=0) return new Hit(Editor,Position:BodyStart);
        if(body.Y>=Editor.ActualHeight || body.Y>=BodyEnd.GetCharacterRect(LogicalDirection.Backward).Bottom)
            return new Hit(Editor,Position:BodyEnd);
        var place=Editor.GetPositionFromPoint(new Point(Math.Clamp(body.X,0,Editor.ActualWidth),body.Y),true);
        return new Hit(Editor,Position:place ?? BodyStart);
    }

    private static Hit HitBox(TextBox box,Point point)
    {
        if(point.Y<=0) return new Hit(box);
        if(point.Y>=box.ActualHeight || point.Y>=box.GetRectFromCharacterIndex(box.Text.Length).Bottom)
            return new Hit(box,box.Text.Length);
        int at=Math.Max(0,box.GetCharacterIndexFromPoint(point,true));
        var r=box.GetRectFromCharacterIndex(at,true);
        if(!r.IsEmpty && point.X>=r.Left && at<box.Text.Length) at++;
        if(at<box.Text.Length && char.IsLowSurrogate(box.Text[at])) at++;
        return new Hit(box,at);
    }

    // WPF hides the title's native selection while focus is in the body.
    // Follow the wrapped title lines without changing the editable text.
    private void DrawTitleSelection()
    {
        if(!joined || NameBox.SelectionLength==0) { TitleSelection.Data=null; return; }
        var bands=new GeometryGroup();
        int first=NameBox.SelectionStart;
        for(int line=NameBox.GetLineIndexFromCharacterIndex(first);line>=0 && line<NameBox.LineCount;line++)
        {
            int start=NameBox.GetCharacterIndexFromLineIndex(line);
            int end=start+NameBox.GetLineLength(line);
            if(end<=first) continue;
            var left=NameBox.GetRectFromCharacterIndex(Math.Max(first,start));
            var right=NameBox.GetRectFromCharacterIndex(end-1,true);
            if(left.IsEmpty || right.IsEmpty) continue;
            bands.Children.Add(new RectangleGeometry(new Rect(left.TopLeft,right.BottomRight)));
        }
        TitleSelection.Data=bands;
    }

    private void SelectRange(Hit start,Hit end)
    {
        selecting=true;
        try
        {
            bool across=start.Field!=end.Field;
            if(joined && !across)
            {
                if(start.Field==Editor) NameBox.Select(0,0);
                else Editor.Selection.Select(BodyStart,BodyStart);
            }
            joined=across;
            if(!across) TitleSelection.Data=null;
            if(across)
            {
                var title=start.Field==NameBox ? start : end;
                var body=start.Field==Editor ? start : end;
                NameBox.Select(title.Index,NameBox.Text.Length-title.Index);
                Editor.Selection.Select(BodyStart,body.Position!);
                DrawTitleSelection();
            }
            else if(start.Field is TextBox box)
                box.Select(Math.Min(start.Index,end.Index),Math.Abs(end.Index-start.Index));
            else Editor.Selection.Select(start.Position!,end.Position!);
        }
        finally { selecting=false; }
    }
}
