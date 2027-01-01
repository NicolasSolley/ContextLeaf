using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace Notes;

public enum ParagraphKind { Text, Heading, Task, Done, Bullet, Code }

// Every line is a native, selectable paragraph. A paragraph's WPF style carries its
// Markdown meaning so ordinary editor undo/redo also restores the check mark.
public sealed class NoteEditor : RichTextBox
{
    // Undo can recreate paragraphs. Keep the source on the text element so WPF
    // restores it along with each paragraph, including its original line break.
    private sealed record SourceLine(ParagraphKind Kind, string Prefix, string Text, string Separator,
        string? Rendered = null, bool FenceEnd = false)
    {
        public int Indent => IsList(Kind) ? Math.Min(20, Prefix.Length - Prefix.TrimStart().Length) : 0;
    }
    private static readonly DependencyProperty SourceLineProperty =
        DependencyProperty.RegisterAttached("SourceLine", typeof(SourceLine), typeof(NoteEditor));
    private static SourceLine? Source(Paragraph p) => (SourceLine?)p.GetValue(SourceLineProperty);
    private readonly Dictionary<(ParagraphKind, bool, int), Style> styles = [];
    private readonly Dictionary<Paragraph, FrameworkElement> markers = [];
    private Canvas? margin;
    private bool needsLayout = true;
    private static readonly Regex BlockMarker = new(
        @"^[ \t]*(?:(?<heading>#{1,6})(?:[ \t]+|$)|[-+*][ \t]+(?:\[(?<check>[ xX])\](?:[ \t]+|$))?)",
        RegexOptions.CultureInvariant);
    // Skip escaped punctuation and code spans before looking for emphasis.
    private sealed record InlineSource(string Open,string Close,string? Destination=null);
    internal event Action<string>? LinkClicked;
    private (string Url,Point Point)? pressedLink;
    private static readonly Regex InlineMarkup = new(
        @"\\.|(?<ticks>`+).*?\k<ticks>|(?<!!)(?<link>\[(?<label>[^\[\]]+)\]\((?<url><[^>]+>|[^()\s]+)\))|(?<mark>\*{1,3}|(?<!\w)_{1,3})(?=\S).*?(?<=\S)(?<!\\)\k<mark>(?!(?<=_)\w)",
        RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));

    public NoteEditor()
    {
        DataObject.AddPastingHandler(this, PastePlainText);
        LayoutUpdated += (_, _) => PositionMarkers();
        SizeChanged += (_, _) => needsLayout = true;
        // The document is intentionally a flat sequence of paragraphs.
        foreach (var command in new RoutedCommand[] { EditingCommands.ToggleBullets,
            EditingCommands.ToggleNumbering, EditingCommands.IncreaseIndentation, EditingCommands.DecreaseIndentation,
            EditingCommands.AlignCenter, EditingCommands.AlignRight, EditingCommands.AlignLeft, EditingCommands.AlignJustify,
            EditingCommands.IncreaseFontSize, EditingCommands.DecreaseFontSize, EditingCommands.ToggleSubscript,
            EditingCommands.ToggleSuperscript, EditingCommands.ToggleUnderline })
            CommandBindings.Add(new CommandBinding(command, (_, e) => e.Handled = true));
    }

    private static Style CreateStyle(ParagraphKind kind, bool first, int indent)
    {
        bool heading = kind == ParagraphKind.Heading;
        bool list = IsList(kind);
        bool code = kind == ParagraphKind.Code;
        var style = new Style(typeof(Paragraph));
        var foreground = heading ? Palette.Heading : Palette.Prose;
        style.Setters.Add(new Setter(FrameworkContentElement.TagProperty, kind));
        style.Setters.Add(new Setter(TextElement.ForegroundProperty, foreground));
        if (code) style.Setters.Add(new Setter(TextElement.FontFamilyProperty, new FontFamily("Consolas")));
        style.Setters.Add(new Setter(TextElement.FontSizeProperty, heading ? 20d : code ? 15d : 16d));
        style.Setters.Add(new Setter(TextElement.FontWeightProperty, heading ? FontWeights.SemiBold : FontWeights.Normal));
        style.Setters.Add(new Setter(Block.LineStackingStrategyProperty, LineStackingStrategy.BlockLineHeight));
        style.Setters.Add(new Setter(Block.LineHeightProperty, heading ? 28d : list ? 22d : 24d));
        style.Setters.Add(new Setter(Block.MarginProperty, new Thickness(
            list ? 30 + indent * 10 : 0,
            first || code ? 0 : heading ? 32 : kind == ParagraphKind.Bullet ? 4 : list ? 6 : 10,
            0, heading ? 8 : 0)));
        return style;
    }

    public void AttachMargin(Canvas canvas) => margin = canvas;

    private static bool IsList(ParagraphKind kind) =>
        kind is ParagraphKind.Task or ParagraphKind.Done or ParagraphKind.Bullet;

    private static ParagraphKind Kind(Paragraph? paragraph) =>
        paragraph?.Tag is ParagraphKind kind ? kind : ParagraphKind.Text;

    private void SetKind(Paragraph paragraph, ParagraphKind kind)
    {
        int indent = IsList(kind) ? Source(paragraph)?.Indent ?? 0 : 0;
        bool first = paragraph.PreviousBlock == null;
        var key = (kind, first, indent);
        if (!styles.TryGetValue(key, out var style))
            styles[key] = style = CreateStyle(kind, first, indent);
        paragraph.Style = style;
    }

    private static SourceLine Decode(string line, string separator, ref string? fence)
    {
        var trimmed = line.AsSpan().TrimStart();
        if (fence != null)
        {
            bool end = trimmed.StartsWith(fence) && trimmed.TrimEnd().TrimEnd(fence[0]).IsEmpty;
            if (end) fence = null;
            return new(ParagraphKind.Code, "", line, separator, FenceEnd: end);
        }
        if (trimmed.StartsWith("```") || trimmed.StartsWith("~~~"))
        {
            fence = trimmed[..(trimmed.Length - trimmed.TrimStart(trimmed[0]).Length)].ToString();
            return new(ParagraphKind.Code, "", line, separator);
        }
        var marker = BlockMarker.Match(line);
        if (!marker.Success) return new(ParagraphKind.Text, "", line, separator);
        var kind = marker.Groups["heading"].Success ? ParagraphKind.Heading :
            marker.Groups["check"].Value switch {
                " " => ParagraphKind.Task, "x" or "X" => ParagraphKind.Done, _ => ParagraphKind.Bullet
            };
        return new(kind, marker.Value, line[marker.Length..], separator);
    }

    public void LoadMarkdown(string markdown)
    {
        var doc = new FlowDocument {
            PagePadding = new Thickness(0), FontFamily = new FontFamily("Segoe UI"),
            FontSize = 16, TextAlignment = TextAlignment.Left
        };
        var lines = markdown.ReplaceLineEndings("\n").Split('\n');
        string? fence = null;
        ParagraphKind previous = ParagraphKind.Text;
        for (int i = 0; i < lines.Length; i++)
        {
            var source = Decode(lines[i], i == 0 ? "" : "\n", ref fence);
            // The vertical margins already show a single blank between blocks.
            // Keep additional blanks, loose list spacing and code lines editable.
            if (i > 0 && lines[i].Length == 0 && i + 1 < lines.Length && fence == null)
            {
                var next = Decode(lines[i + 1], "\n\n", ref fence);
                if (!IsList(previous) || !IsList(next.Kind)) { source = next; i++; }
            }
            var paragraph = new Paragraph();
            doc.Blocks.Add(paragraph);
            if (source.Kind == ParagraphKind.Code)
                paragraph.Inlines.Add(new Run(source.Text));
            else
            {
                AddInlines(paragraph, source.Text);
                // For example, both *word* and _word_ produce the same italic
                // run. Reuse the exact source whenever the rendering is unchanged.
                string formatted = MarkdownText(paragraph);
                if (formatted != source.Text) source = source with { Rendered = formatted };
            }
            paragraph.SetValue(SourceLineProperty, source);
            SetKind(paragraph, source.Kind);
            previous = source.Kind;
        }
        Document = doc;
        CaretPosition = doc.ContentStart.GetInsertionPosition(LogicalDirection.Forward);
        needsLayout = true;
    }

    private static void AddInlines(Paragraph paragraph, string text, bool bold = false, bool italic = false)
    {
        void Add(string value)
        {
            if (value.Length == 0) return;
            var run = new Run(value);
            if (bold) run.FontWeight = FontWeights.Bold;
            if (italic) run.FontStyle = FontStyles.Italic;
            paragraph.Inlines.Add(run);
        }
        if (text.Length > 8192 || bold && italic) { Add(text); return; }
        int cursor = 0;
        try
        {
            foreach (Match match in InlineMarkup.Matches(text))
            {
                Add(text[cursor..match.Index]);
                string span = match.Value;
                int delimiter = match.Groups["mark"].Length;
                if (match.Groups["link"].Success || match.Groups["ticks"].Success)
                {
                    bool code = match.Groups["ticks"].Success;
                    string ticks = match.Groups["ticks"].Value;
                    string value = code ? span[ticks.Length..^ticks.Length] : match.Groups["label"].Value;
                    string destination = match.Groups["url"].Value;
                    var segment = new Span(new Run(value)) {
                        Tag = code ? new InlineSource(ticks,ticks) : new InlineSource("[","]("+destination+")",destination.Trim('<','>')),
                        FontWeight = bold ? FontWeights.Bold : FontWeights.Normal,
                        FontStyle = italic ? FontStyles.Italic : FontStyles.Normal
                    };
                    if (code)
                    {
                        segment.Background = Palette.InlineCode;
                        segment.FontFamily = new FontFamily("Consolas");
                        segment.FontSize = 15;
                    }
                    else
                    {
                        segment.Foreground = Palette.Link;
                        segment.TextDecorations = TextDecorations.Underline;
                        segment.Cursor = Cursors.Hand;
                        segment.ForceCursor = true;
                        segment.ToolTip = destination.Trim('<','>');
                    }
                    paragraph.Inlines.Add(segment);
                }
                else if (delimiter == 3 && !bold && !italic)
                    AddInlines(paragraph, span[3..^3], true, true);
                else if (delimiter == 2 && !bold)
                    AddInlines(paragraph, span[2..^2], true, italic);
                else if (delimiter == 1 && !italic)
                    AddInlines(paragraph, span[1..^1], bold, true);
                else Add(span);
                cursor = match.Index + match.Length;
            }
        }
        catch (RegexMatchTimeoutException) { /* Keep unusually complex lines as plain text. */ }
        Add(text[cursor..]);
    }

    private static void AppendRuns(StringBuilder result, InlineCollection inlines)
    {
        foreach (var inline in inlines)
        {
            if (inline is Span { Tag: InlineSource source } chunk)
            {
                bool strong = chunk.FontWeight == FontWeights.Bold;
                bool emphasis = chunk.FontStyle == FontStyles.Italic;
                if (strong) result.Append("**");
                if (emphasis) result.Append('_');
                result.Append(source.Open);
                result.Append(new TextRange(chunk.ContentStart,chunk.ContentEnd).Text);
                result.Append(source.Close);
                if (emphasis) result.Append('_');
                if (strong) result.Append("**");
                continue;
            }
            if (inline is Span span) AppendRuns(result, span.Inlines);
            if (inline is LineBreak) result.Append("  \n");
            if (inline is not Run run || run.Text.Length == 0) continue;
            bool bold = run.FontWeight == FontWeights.Bold;
            bool italic = run.FontStyle == FontStyles.Italic;
            if (!bold && !italic) { result.Append(run.Text); continue; }
            string text = run.Text.Trim();
            if (text.Length == 0) { result.Append(run.Text); continue; }
            int offset = run.Text.IndexOf(text, StringComparison.Ordinal);
            result.Append(run.Text, 0, offset);
            if (bold) result.Append("**");
            if (italic) result.Append('_');
            result.Append(text);
            if (italic) result.Append('_');
            if (bold) result.Append("**");
            result.Append(run.Text.AsSpan(offset + text.Length));
        }
    }

    private static string MarkdownText(Paragraph paragraph)
    {
        if (Kind(paragraph) == ParagraphKind.Code) return ParagraphText(paragraph).ReplaceLineEndings("\n");
        var text = new StringBuilder();
        AppendRuns(text, paragraph.Inlines);
        return text.ToString();
    }

    private static string Prefix(ParagraphKind kind, SourceLine? source)
    {
        if (source?.Kind == kind) return source.Prefix;
        if (kind == ParagraphKind.Heading) return "## ";
        if (!IsList(kind)) return "";
        string bullet = "- ";
        if (source != null && IsList(source.Kind))
        {
            int check = source.Prefix.IndexOf('[');
            if (check >= 0 && kind != ParagraphKind.Bullet)
                return source.Prefix[..(check + 1)] + (kind == ParagraphKind.Done ? "x" : " ") + source.Prefix[(check + 2)..];
            bullet = check < 0 ? source.Prefix : source.Prefix[..check];
        }
        return kind == ParagraphKind.Bullet ? bullet : bullet + (kind == ParagraphKind.Done ? "[x] " : "[ ] ");
    }

    // A multiline paste clones the same source properties into each paragraph.
    // Count those as single breaks both when saving and when mapping edit marks.
    private static string LineBreak(ParagraphKind previous,ParagraphKind kind,SourceLine? previousSource,SourceLine? source)
    {
        string separator = ReferenceEquals(source, previousSource) ? "\n" : source?.Separator ?? "\n";
        if (separator.Length != 0) return separator;
        return (IsList(previous) && IsList(kind)) || kind == ParagraphKind.Code ? "\n" : "\n\n";
    }

    internal IEnumerable<int> MarkdownLines(int first)
    {
        Paragraph? prior=null;
        foreach(var paragraph in Document.Blocks.OfType<Paragraph>())
        {
            if(prior!=null)
                first+=LineBreak(Kind(prior),Kind(paragraph),Source(prior),Source(paragraph)).Length;
            yield return first;
            prior=paragraph;
        }
    }

    public string ToMarkdown()
    {
        var result = new StringBuilder();
        ParagraphKind? previous = null;
        SourceLine? previousSource = null;
        foreach (var paragraph in Document.Blocks.OfType<Paragraph>())
        {
            var kind = Kind(paragraph);
            var source = Source(paragraph);
            if (previous.HasValue)
                result.Append(LineBreak(previous.Value,kind,previousSource,source));
            string prefix = Prefix(kind, source);
            string text = MarkdownText(paragraph);
            if (source?.Rendered == text) text = source.Text;
            result.Append(prefix);
            if (prefix.Length > 0 && !char.IsWhiteSpace(prefix[^1]) && text.Length > 0) result.Append(' ');
            result.Append(text);
            previous = kind;
            previousSource = source;
        }
        return result.ToString();
    }

    public string PlainText => new TextRange(Document.ContentStart, Document.ContentEnd).Text.TrimEnd('\r','\n');
    // The visible bullets and task boxes live in the gutter, outside the
    // native selection. Include their plain-text equivalents on a page copy.
    internal string SelectedProse()
    {
        var text=new StringBuilder();
        Paragraph? previous=null;
        foreach(var p in Document.Blocks.OfType<Paragraph>())
        {
            if(p.ContentStart.CompareTo(Selection.End)>=0) break;
            if(previous!=null) text.Append(LineBreak(Kind(previous),Kind(p),Source(previous),Source(p)));
            if(IsList(Kind(p)))
            {
                string prefix=Prefix(Kind(p),Source(p));
                text.Append(prefix);
                if(prefix.Length>0 && !char.IsWhiteSpace(prefix[^1])) text.Append(' ');
            }
            var end=p.ContentEnd.CompareTo(Selection.End)>0 ? Selection.End : p.ContentEnd;
            text.Append(new TextRange(p.ContentStart,end).Text);
            previous=p;
        }
        return text.ToString().ReplaceLineEndings("\r\n");
    }

    public ParagraphKind CurrentKind => Kind(CaretPosition.Paragraph);
    public bool IsEmpty => Document.Blocks.Count == 1 && CurrentKind == ParagraphKind.Text &&
                           Document.Blocks.FirstBlock is Paragraph p && ParagraphText(p).Length == 0;

    private static string ParagraphText(Paragraph p) => new TextRange(p.ContentStart, p.ContentEnd).Text;

    public void Format(ParagraphKind kind)
    {
        var start = Selection.Start.Paragraph ?? CaretPosition.Paragraph;
        if (start == null) return;
        BeginChange();
        try
        {
            for (var p = start; p != null; p = p.NextBlock as Paragraph)
            {
                SetKind(p, kind);
                if (p == Selection.End.Paragraph || p.ContentEnd.CompareTo(Selection.End) >= 0) break;
            }
        }
        finally { EndChange(); }
        Focus();
    }

    public void ToggleTask()
    {
        if (CaretPosition.Paragraph is { } p)
        {
            if (!IsList(Kind(p))) Format(ParagraphKind.Task);
            else Toggle(p);
        }
    }

    private void Toggle(Paragraph paragraph)
    {
        BeginChange();
        try { SetKind(paragraph, Kind(paragraph) == ParagraphKind.Done ? ParagraphKind.Task : ParagraphKind.Done); }
        finally { EndChange(); }
    }

    private string? LinkAt(Point point)
    {
        var pointer=GetPositionFromPoint(point,false);
        for(var element=pointer?.Parent as TextElement; element!=null; element=element.Parent as TextElement)
            if(element.Tag is InlineSource { Destination: { } url }) return url;
        return null;
    }

    protected override void OnPreviewMouseDown(MouseButtonEventArgs e)
    {
        pressedLink=null;
        if(e.ChangedButton==MouseButton.Left && e.ClickCount==1 && Keyboard.Modifiers==ModifierKeys.None)
        {
            var point=e.GetPosition(this);
            if(LinkAt(point) is { } url) pressedLink=(url,point);
        }
        base.OnPreviewMouseDown(e);
    }

    protected override void OnPreviewMouseUp(MouseButtonEventArgs e)
    {
        var pressed=pressedLink;
        pressedLink=null;
        base.OnPreviewMouseUp(e);
        if(e.ChangedButton!=MouseButton.Left || pressed is not { } link) return;
        var point=e.GetPosition(this);
        if((point-link.Point).Length<=SystemParameters.MinimumHorizontalDragDistance && LinkAt(point)==link.Url)
            Dispatcher.InvokeAsync(()=>LinkClicked?.Invoke(link.Url));
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        var p = CaretPosition.Paragraph;
        if (e.Key == Key.U && Keyboard.Modifiers == ModifierKeys.Control)
        {
            e.Handled = true;
            return;
        }
        if (p != null && Keyboard.Modifiers == ModifierKeys.None)
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                BeginChange();
                try
                {
                    if (!Selection.IsEmpty) Selection.Text = "";
                    p = CaretPosition.Paragraph ?? p;
                    var kind = Kind(p);
                    if (IsList(kind) && ParagraphText(p).Length == 0)
                    {
                        SetKind(p, ParagraphKind.Text);
                        return;
                    }
                    var next = CaretPosition.InsertParagraphBreak();
                    if (next.Paragraph is { } added)
                    {
                        // WPF copies all local properties when splitting a paragraph.
                        // Continue list indentation and code, without cloning the original text.
                        var source = Source(p);
                        var nextKind = kind == ParagraphKind.Bullet ? kind : IsList(kind) ? ParagraphKind.Task :
                            kind == ParagraphKind.Code && source?.FenceEnd != true ? kind : ParagraphKind.Text;
                        added.SetValue(SourceLineProperty, new SourceLine(nextKind, Prefix(nextKind, source), "", ""));
                        SetKind(added, nextKind);
                    }
                    CaretPosition = next;
                }
                finally { EndChange(); }
                return;
            }
            if (e.Key == Key.Back && Selection.IsEmpty && Kind(p) is not (ParagraphKind.Text or ParagraphKind.Code) &&
                new TextRange(p.ContentStart, CaretPosition).IsEmpty)
            {
                Format(ParagraphKind.Text);
                e.Handled = true;
                return;
            }
        }
        base.OnPreviewKeyDown(e);
    }

    protected override void OnPreviewTextInput(TextCompositionEventArgs e)
    {
        if (e.Text == " " && Selection.IsEmpty && CaretPosition.Paragraph is { } paragraph &&
            Kind(paragraph) != ParagraphKind.Code)
        {
            var prefix = new TextRange(paragraph.ContentStart, CaretPosition);
            ParagraphKind? kind = prefix.Text switch {
                "##" or "#" => ParagraphKind.Heading,
                "[]" or "[ ]" or "- [ ]" => ParagraphKind.Task,
                "[x]" or "[X]" or "- [x]" => ParagraphKind.Done,
                "-" or "*" => ParagraphKind.Bullet,
                _ => null
            };
            if (kind != null)
            {
                BeginChange();
                try
                {
                    prefix.Text = "";
                    SetKind(paragraph, kind.Value);
                    CaretPosition = paragraph.ContentStart.GetInsertionPosition(LogicalDirection.Forward);
                }
                finally { EndChange(); }
                e.Handled = true;
                return;
            }
        }
        base.OnPreviewTextInput(e);
    }

    private static void PastePlainText(object sender, DataObjectPastingEventArgs e)
    {
        if (e.DataObject.GetDataPresent(DataFormats.UnicodeText)) e.FormatToApply = DataFormats.UnicodeText;
        else if (e.DataObject.GetDataPresent(DataFormats.Text)) e.FormatToApply = DataFormats.Text;
        else e.CancelCommand();
    }

    protected override void OnTextChanged(TextChangedEventArgs e)
    {
        needsLayout = true;
        base.OnTextChanged(e);
    }

    // Native CheckBox controls sit in the paragraph gutter. Their locations track
    // text layout, wrapping and zoom without inserting UI objects into copied text.
    private void PositionMarkers()
    {
        if (!needsLayout || margin == null || !IsArrangeValid || ActualWidth <= 0 ||
            !Document.ContentStart.HasValidLayout) return;
        needsLayout = false;
        var inUse = new HashSet<Paragraph>();
        foreach (var p in Document.Blocks.OfType<Paragraph>())
        {
            var kind = Kind(p);
            if (!IsList(kind)) continue;
            var rect = p.ContentStart.GetInsertionPosition(LogicalDirection.Forward).GetCharacterRect(LogicalDirection.Forward);
            if (rect.IsEmpty) continue;
            inUse.Add(p);
            if (!markers.TryGetValue(p, out var mark) || (mark is TextBlock) != (kind == ParagraphKind.Bullet))
            {
                if (mark != null) margin.Children.Remove(mark);
                if (kind == ParagraphKind.Bullet)
                    mark = new TextBlock { Text = (Source(p)?.Indent ?? 0)>0 ? "◦" : "•", Foreground = Foreground, FontSize = 17,
                        Width=26, Height=26, TextAlignment=TextAlignment.Center, IsHitTestVisible = false };
                else
                {
                    var check = new CheckBox { Style = (Style)FindResource("Task") };
                    check.Click += (_, _) => Toggle(p);
                    mark = check;
                }
                markers[p] = mark;
                margin.Children.Add(mark);
            }
            if (mark is CheckBox box)
            {
                box.IsChecked = kind == ParagraphKind.Done;
                AutomationProperties.SetName(box, ParagraphText(p));
            }
            Canvas.SetLeft(mark, 1 + (Source(p)?.Indent ?? 0) * 10);
            Canvas.SetTop(mark, rect.Top + (rect.Height - mark.Height) / 2);
        }
        foreach (var stale in markers.Keys.Where(p => !inUse.Contains(p)).ToList())
        {
            margin.Children.Remove(markers[stale]);
            markers.Remove(stale);
        }
    }
}
