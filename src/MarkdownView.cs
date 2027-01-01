using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace Notes;

public partial class MainWindow
{
    private bool sourceMode => focusedPane.IsSource;
    private NoteEditor Editor => focusedPane.Editor;
    private TextBox Source => focusedPane.Source;
    private void ReadClick(object sender, RoutedEventArgs e) => SetSourceMode(false);
    private void CodeClick(object sender, RoutedEventArgs e) => SetSourceMode(true);
    private void FocusDocument() => focusedPane.FocusDocument();

    private void UpdateViewButtons()
    {
        UpdateZoomBar();
        ViewPicker.Visibility = Active != null ? Visibility.Visible : Visibility.Collapsed;
        CopyPath.Visibility = Details.Visibility = Active is { IsNew:false } ? Visibility.Visible : Visibility.Collapsed;
        ReadMode.Tag = sourceMode ? null : "Selected";
        CodeMode.Tag = sourceMode ? "Selected" : null;
        AutomationProperties.SetItemStatus(ReadMode, sourceMode ? "" : "Selected");
        AutomationProperties.SetItemStatus(CodeMode, sourceMode ? "Selected" : "");
    }

    private void SetSourceMode(bool value)
    {
        if (Active == null || !SaveCurrent()) return;
        focusedPane.SetSourceMode(value);
        UpdateViewButtons();
    }
}

// The gutter is a separate drawing. Its line numbers never enter the document,
// the clipboard, search results or the Markdown file. Soft wraps share a number.
public sealed class MarkdownMargin : FrameworkElement
{
    private TextBox? editor;
    private ScrollViewer? scroll;
    private readonly List<int> lines = [0];
    private static readonly Brush Label = Palette.LineNumber;
    private static readonly Brush Highlight = Palette.LineFocus;
    private static readonly Brush ActiveLine = new SolidColorBrush(Color.FromArgb(17,127,174,239));
    private static readonly Pen Separator = new(Palette.LineEdge,1);

    internal void Attach(TextBox source, ScrollViewer viewport)
    {
        editor = source;
        TextGeometry.Register(source,this);
        scroll = viewport;
        source.TextChanged += (_,_) =>
        {
            lines.Clear();
            lines.Add(0);
            string value = source.Text;
            for(int i=0; i<value.Length; i++)
                if(value[i]=='\n') lines.Add(i+1);
            InvalidateVisual();
        };
        source.SizeChanged += (_,_) => InvalidateVisual();
        source.SelectionChanged += (_,_) => InvalidateVisual();
        source.IsKeyboardFocusedChanged += (_,_) => InvalidateVisual();
        viewport.ScrollChanged += (_,_) => { if(IsVisible) InvalidateVisual(); };
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (editor is not { IsVisible:true, IsArrangeValid:true } || scroll == null ||
            !IsVisible || ActualHeight <= 0) return;
        var scale = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var face = new Typeface(editor.FontFamily, FontStyles.Normal,FontWeights.Normal,FontStretches.Normal);
        int cursor = lines.BinarySearch(editor.CaretIndex);
        if (cursor < 0) cursor = ~cursor-1;
        var visibleTop = scroll.TranslatePoint(new Point(0,0),this).Y;
        var visibleBottom = scroll.TranslatePoint(new Point(0,scroll.ActualHeight),this).Y;
        var geometry = TextGeometry.Get(editor,editor.Text,scroll);
        var first = geometry.First(editor,visibleTop-40);
        var start = lines.BinarySearch(Math.Max(0,first));
        if(start<0) start = ~start-1;
        dc.DrawLine(Separator,new Point(38.5,0),new Point(38.5,ActualHeight));
        for(int i=Math.Max(0,start); i<lines.Count; i++)
        {
            var rect = geometry.Position(editor,lines[i]);
            if (rect.IsEmpty || rect.Bottom < visibleTop-20) continue;
            if (rect.Top > visibleBottom+20) break;
            bool active = i==cursor && editor.IsKeyboardFocused;
            if(active && editor.SelectionLength==0)
            {
                var caret = geometry.Position(editor,editor.CaretIndex);
                if(!caret.IsEmpty) dc.DrawRoundedRectangle(ActiveLine,null,
                    new Rect(45,caret.Y,Math.Max(1,ActualWidth-45),caret.Height),4,4);
            }
            var label = new FormattedText((i+1).ToString(CultureInfo.InvariantCulture),
                CultureInfo.InvariantCulture,FlowDirection.LeftToRight,face,14,active?Highlight:Label,scale);
            dc.DrawText(label,new Point(26-label.Width,rect.Y+(rect.Height-label.Height)/2));
        }
    }
}
