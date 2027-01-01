using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Notes;

// Paint only syntax spans. Native TextBox layout remains authoritative for wraps,
// caret positions, selection, IME, undo and the exact Markdown on the clipboard.
public sealed class MarkdownInk : FrameworkElement
{
    private TextBox? box;
    private ScrollViewer? viewport;
    private readonly List<(int start,int end,Brush color)> spans = [];
    private static readonly Brush Blue = Palette.SyntaxBlue, Green = Palette.SyntaxGreen,
        Pink = Palette.SyntaxPink, Cyan = Palette.SyntaxCyan, Gold = Palette.SyntaxGold,
        Muted = Palette.SyntaxMuted, Purple = Palette.SyntaxPurple;

    private static readonly Regex Components = new(
        @"(?<code>\x60+[^\x60\n]+\x60+)|!?\[(?<label>[^\]\n]*)\]\((?<target>[^)\n]+)\)|(?<url>https?://[^\s)]+)|(?<strong>\*\*[^*\n]+\*\*|__[^_\n]+__)|(?<em>\*[^*\n]+\*|~~[^~\n]+~~)|(?<bar>\|)",
        RegexOptions.NonBacktracking | RegexOptions.CultureInvariant);
    private static readonly Regex Marker = new(
        @"^\s*(?<marker>[-*+]|\d+[.)])\s+(?<task>\[[ xX]\])?", RegexOptions.NonBacktracking);
    private static readonly Regex Snippet = new(
        @"(?<comment>//.*|# .*)|(?<literal>""[^""]*""|'[^']*')|(?<value>\b(?:true|false|null|None|\d+\.?\d*)\b)|(?<keyword>\b(?:return|class|let|const|import|from|def|function|if|else|var|public|private|new|async|await|for|while|void|using|in|int|string|bool|static|export|type|interface|try|catch|throw)\b)",
        RegexOptions.NonBacktracking | RegexOptions.CultureInvariant);

    internal void Attach(TextBox editor, ScrollViewer scroll)
    {
        box = editor;
        TextGeometry.Register(editor,this);
        viewport = scroll;
        editor.TextChanged += (_,_) => Parse(editor.Text);
        editor.SizeChanged += (_,_) => InvalidateVisual();
        editor.IsVisibleChanged += (_,_) => InvalidateVisual();
        scroll.ScrollChanged += (_,_) => { if (IsVisible) InvalidateVisual(); };
        Parse(editor.Text);
    }

    private void Parse(string text)
    {
        spans.Clear();
        string? fence = null;
        int pos = 0;
        while (pos < text.Length)
        {
            int nl = text.IndexOf('\n',pos);
            if (nl < 0) nl = text.Length;
            string line = text[pos..nl].TrimEnd('\r');
            string trimmed = line.TrimStart();
            int offset = pos;
            pos = nl + 1;
            if (trimmed.Length == 0) continue;
            void Range(int start,int length,Brush color)
            {
                if (length > 0) spans.Add((offset+start,offset+start+length,color));
            }
            if (fence != null)
            {
                if (trimmed.StartsWith(fence,StringComparison.Ordinal) && trimmed.TrimEnd(fence[0],' ','\t').Length==0)
                { fence = null; Range(0,line.Length,Muted); }
                else foreach (Match token in Snippet.Matches(line))
                    Range(token.Index,token.Length, token.Groups["literal"].Success ? Green :
                        token.Groups["comment"].Success ? Muted : token.Groups["value"].Success ? Gold : Purple);
                continue;
            }
            if (trimmed.StartsWith("\x60\x60\x60") || trimmed.StartsWith("~~~"))
            {
                fence = new string(trimmed[0],trimmed.Length-trimmed.TrimStart(trimmed[0]).Length);
                Range(0,line.Length,Muted);
                continue;
            }
            int hashes = trimmed.Length-trimmed.TrimStart('#').Length;
            if (hashes is >= 1 and <= 6 && (hashes==trimmed.Length || char.IsWhiteSpace(trimmed[hashes])))
            { Range(0,line.Length,Blue); continue; }
            if (trimmed.StartsWith('>') || trimmed.StartsWith("<!--"))
            { Range(0,line.Length,Muted); continue; }
            var bullet = Marker.Match(line);
            if (bullet.Success)
            {
                var prefix = bullet.Groups["marker"];
                var task = bullet.Groups["task"];
                Range(prefix.Index,prefix.Length,Pink);
                if (task.Success) Range(task.Index,task.Length, task.Value=="[ ]" ? Purple : Green);
            }
            foreach (Match m in Components.Matches(line,bullet.Length))
            {
                if (m.Groups["target"].Success)
                {
                    var label = m.Groups["label"];
                    var target = m.Groups["target"];
                    Range(label.Index-1,label.Length+2,Green);
                    Range(target.Index,target.Length,Cyan);
                }
                else Range(m.Index,m.Length,m.Groups["code"].Success ? Green : m.Groups["url"].Success ? Cyan :
                    m.Groups["strong"].Success ? Gold : m.Groups["bar"].Success ? Muted : Pink);
            }
        }
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (box is not {IsVisible:true,IsArrangeValid:true} || viewport==null || !IsVisible ||
            ActualWidth<=0 || ActualHeight<=0 || spans.Count==0) return;
        double top = viewport.TranslatePoint(new Point(),box).Y;
        double bottom = viewport.TranslatePoint(new Point(0,viewport.ActualHeight),box).Y;
        var geometry = TextGeometry.Get(box,box.Text,viewport);
        int first = geometry.First(box,top-40);
        int low = 0, high = spans.Count;
        while(low<high)
        {
            int mid = (low+high)/2;
            if (spans[mid].end <= first) low = mid+1; else high = mid;
        }
        var face = new Typeface(box.FontFamily,box.FontStyle,box.FontWeight,box.FontStretch);
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        string text = box.Text;
        for (int i=low; i<spans.Count; i++)
        {
            var (start,end,color) = spans[i];
            int at = Math.Max(first,start);
            while(at<end && end<=text.Length)
            {
                var rect = geometry.Position(box,at);
                if (rect.IsEmpty || rect.Top>bottom+32) return;
                // WPF's line APIs round-trip through line height and can disagree
                // when wrapping with a custom line height. Split at the actual visual edge.
                int limit = end;
                if (end>at+1 && geometry.Position(box,end-1).Top>rect.Top+.5)
                {
                    int last=at;
                    while (last+1<limit)
                    {
                        int mid=(last+limit)/2;
                        if (geometry.Position(box,mid).Top>rect.Top+.5) limit=mid;
                        else last=mid;
                    }
                }
                int tab = text.IndexOf('\t',at,limit-at);
                if (tab>=0) limit=tab;
                if (rect.Bottom>=top-32 && limit>at)
                {
                    var run = new FormattedText(text[at..limit],CultureInfo.InvariantCulture,
                        FlowDirection.LeftToRight,face,box.FontSize,color,dpi);
                    dc.DrawText(run,new Point(rect.X,rect.Y+(rect.Height-run.Height)*.5));
                }
                at = limit+(tab>=0 ? 1 : 0);
            }
        }
    }
}
