using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Notes;

// One mouse capture at a time. Scrolling stays with the viewport where
// the wheel was pressed even if the pointer crosses a pane boundary.
internal sealed class WheelScroll : Adorner
{
    private static bool installed;
    private static WheelScroll? current;
    private static readonly Dictionary<ScrollViewer,double> wheelOffsets = [];
    private readonly ScrollViewer view;
    private readonly Point origin;
    private readonly Window? window;
    private readonly AdornerLayer? layer;
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private const int HoldMilliseconds = 400;
    private int direction;
    private int? pressedAt;
    private bool movedWhilePressed;
    private double offset;

    internal static void Install()
    {
        if(installed) return;
        installed=true;
        // One preview event tunnels through every nested viewer in a text editor.
        // Handle it once, before a child can acquire the mouse or cancel the gesture.
        EventManager.RegisterClassHandler(typeof(Window),Mouse.PreviewMouseDownEvent,
            new MouseButtonEventHandler(OnPress),true);
        EventManager.RegisterClassHandler(typeof(Window),Mouse.PreviewMouseWheelEvent,
            new MouseWheelEventHandler(OnWheel));
        EventManager.RegisterClassHandler(typeof(Window),Keyboard.PreviewKeyDownEvent,
            new KeyEventHandler((_,e)=>{
                if(current==null) return;
                current.Stop();
                if(e.Key==Key.Escape) e.Handled=true;
            }),true);
    }

    private static ScrollViewer? ScrollTarget(DependencyObject? node)
    {
        while (node != null)
        {
            // The narrow edit marker lane sits beside the track, above the viewer.
            if (node is Canvas { Tag: ScrollViewer viewport }) return viewport;
            if (node is ScrollViewer { ScrollableHeight: > 0,
                VerticalScrollBarVisibility: ScrollBarVisibility.Auto or ScrollBarVisibility.Visible } scroll)
                return scroll;
            node = node switch
            {
                FrameworkContentElement content => content.Parent ?? ContentOperations.GetParent(content),
                Visual visual => VisualTreeHelper.GetParent(visual),
                _ => LogicalTreeHelper.GetParent(node)
            };
        }
        return null;
    }

    private static void OnWheel(object sender,MouseWheelEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.None || e.Delta == 0 ||
            ScrollTarget(e.OriginalSource as DependencyObject) is not { CanContentScroll:false } view) return;
        current?.Stop();
        e.Handled = true;
        int lines = SystemParameters.WheelScrollLines;
        if (lines == 0) return;
        double step = lines < 0 ? view.ViewportHeight : Math.Min(view.ViewportHeight,lines*32d);
        // WPF applies offsets during layout. Accumulate each wheel delta against
        // the pending position so fast turns and fractional ticks aren't lost.
        if (!wheelOffsets.TryGetValue(view,out double offset))
        {
            offset = view.VerticalOffset;
            view.Dispatcher.InvokeAsync(() => wheelOffsets.Remove(view),DispatcherPriority.Loaded);
        }
        var next = Math.Clamp(offset - e.Delta / 120d * step,0,view.ScrollableHeight);
        wheelOffsets[view] = next;
        view.ScrollToVerticalOffset(next);
    }

    private static void OnPress(object sender,MouseButtonEventArgs e)
    {
        if(current!=null)
        {
            current.Stop();
            e.Handled=true;
            return;
        }
        if(e.Handled || e.ChangedButton!=MouseButton.Middle || Mouse.Captured!=null ||
            ScrollTarget(e.OriginalSource as DependencyObject) is not { } scroll) return;
        var anchor=e.GetPosition(scroll);
        if(!scroll.CaptureMouse()) return;
        current=new WheelScroll(scroll,anchor,e.Timestamp);
        e.Handled=true;
    }

    private WheelScroll(ScrollViewer view,Point origin,int timestamp) : base(view)
    {
        this.view=view;
        this.origin=origin;
        pressedAt=timestamp;
        offset=view.VerticalOffset;
        window=Window.GetWindow(view);
        layer=AdornerLayer.GetAdornerLayer(view);
        IsHitTestVisible=false;
        layer?.Add(this);
        if(window!=null) window.Deactivated+=Cancel;
        view.Unloaded+=Cancel;
        view.LostMouseCapture+=Cancel;
        view.PreviewMouseWheel+=Cancel;
        view.PreviewMouseUp+=Release;
        view.PreviewMouseMove+=PointerMoved;
        view.QueryCursor+=CursorForPan;
        CompositionTarget.Rendering+=Frame;
        Mouse.UpdateCursor();
    }

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out System.Drawing.Point point);

    private double PointerDistance()
    {
        // Rendering a long note can get ahead of queued WPF mouse moves.
        // Sample the current cursor and convert screen pixels to the same
        // viewport units as the original click, including on scaled displays.
        double y=GetCursorPos(out var point) && PresentationSource.FromVisual(view)!=null
            ? view.PointFromScreen(new Point(point.X,point.Y)).Y
            : Mouse.GetPosition(view).Y;
        return Math.Round(y-origin.Y,3);
    }

    private void CursorForPan(object sender,QueryCursorEventArgs e)
    {
        double distance=PointerDistance();
        e.Cursor=distance < 0 ? Cursors.ScrollN : distance>0 ? Cursors.ScrollS : Cursors.ScrollNS;
        e.Handled=true;
    }

    private void Release(object sender,MouseButtonEventArgs e)
    {
        if(e.ChangedButton!=MouseButton.Middle || pressedAt is not int start) return;
        pressedAt=null;
        // A quick click latches auto-scroll even if the pointer is already moving.
        // Only a deliberate hold and drag ends when the button comes back up.
        if(unchecked(e.Timestamp-start) >= HoldMilliseconds &&
            (movedWhilePressed || PointerDistance()!=0)) Stop();
        e.Handled=true;
    }

    internal static double Advance(double offset,double distance,double seconds,double limit)
    {
        double amount=Math.Abs(distance);
        // Start at a visible crawl, then accelerate up to the same maximum speed.
        double speed=Math.Min(4200,32+amount*(5+amount*.05));
        return Math.Clamp(offset+Math.Sign(distance)*speed*Math.Min(.05,seconds),0,limit);
    }

    private void PointerMoved(object sender,MouseEventArgs e) =>
        UpdateMotion(PointerDistance(),false);

    private void Frame(object? sender,EventArgs e)
    {
        if(!view.IsVisible || view.ScrollableHeight<=0 || !view.IsMouseCaptured) { Stop(); return; }
        UpdateMotion(PointerDistance(),true);
    }

    private void UpdateMotion(double distance,bool frame)
    {
        int nextDirection=Math.Sign(distance);
        double next;
        if(nextDirection!=direction)
        {
            direction=nextDirection;
            if(frame) Mouse.UpdateCursor();
            if(direction==0) return;
            if(pressedAt.HasValue) movedWhilePressed=true;
            // Queue one visible step before layout on start or reversal. Further
            // movement uses elapsed time, independent of mouse polling frequency.
            next=Math.Clamp(offset+direction,0,view.ScrollableHeight);
        }
        else
        {
            if(!frame || direction==0) return;
            next=Advance(offset,distance,clock.Elapsed.TotalSeconds,view.ScrollableHeight);
        }
        clock.Restart();
        if(next!=offset) view.ScrollToVerticalOffset(offset=next);
    }

    private void Cancel(object? sender,EventArgs e)=>Stop();

    private void Stop()
    {
        if(current!=this) return;
        current=null;
        CompositionTarget.Rendering-=Frame;
        view.Unloaded-=Cancel;
        view.LostMouseCapture-=Cancel;
        view.PreviewMouseWheel-=Cancel;
        view.PreviewMouseUp-=Release;
        view.PreviewMouseMove-=PointerMoved;
        view.QueryCursor-=CursorForPan;
        if(window!=null) window.Deactivated-=Cancel;
        layer?.Remove(this);
        if(view.IsMouseCaptured) view.ReleaseMouseCapture();
        Mouse.UpdateCursor();
    }

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(238,36,44,58)),
            new Pen(new SolidColorBrush(Color.FromRgb(147,168,196)),1),origin,15,15);
        dc.DrawEllipse(Brushes.White,null,origin,1.7,1.7);
        var pen=new Pen(Brushes.White,1.4);
        foreach (var d in new[]{-1,1})
        {
            var tip=new Point(origin.X,origin.Y+d*10);
            dc.DrawLine(pen,tip,new Point(origin.X-3.5,origin.Y+d*6.5));
            dc.DrawLine(pen,tip,new Point(origin.X+3.5,origin.Y+d*6.5));
        }
    }
}
