using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace Notes;

public partial class NotePane : UserControl
{
    private bool loading = true, dirty, bodyDirty;
    private string titleAtFocus = "";
    private Note? displayed;
    private string? sourceVersion, formattedVersion;
    private bool sourceMode;
    internal Note? Item { get; private set; }
    internal bool IsSource => sourceMode;
    internal void StartInSource() => sourceMode = true;
    internal void AcceptMerge()
    {
        dirty = bodyDirty = false;
        sourceVersion = formattedVersion = null;
        RefreshFromDisk();
    }
    internal bool HasEdits => dirty;
    internal string SearchText => bodyDirty ? (sourceMode ? Source.Text : Editor.PlainText) : Item?.Body ?? "";
    internal event Action? Changed;
    internal event Action? TitleChanged;

    public NotePane()
    {
        InitializeComponent();
        InitializeSelection();
        Changes.Attach(PageScroll,ChangeMarkers);
        Gutter.Attach(Source, PageScroll);
        Syntax.Attach(Source, PageScroll);
        Editor.AttachMargin(Marks);
        BodyEmoji.Attach(Editor,Palette.Paper);
        SourceEmoji.Attach(Source,Palette.EmptyPane,PageScroll);
        TitleEmoji.Attach(NameBox,Palette.Paper);
        NameBox.GotKeyboardFocus += (_, _) => titleAtFocus = NameBox.Text;
    }

    internal void FocusDocument()
    {
        if (ViewingPicture) SelectPicture(false);
        if (Item?.NeedsTitle == true) Rename();
        else if (sourceMode) Source.Focus();
        else Editor.Focus();
    }

    internal void SetZoom(double scale)
    {
        if (Zoom.ScaleX == scale) return;
        // Zoom where the user is reading, even if the caret is far off screen.
        double fraction = PageScroll.VerticalOffset / Math.Max(1, PageScroll.ScrollableHeight);
        Zoom.ScaleX = Zoom.ScaleY = SourceZoom.ScaleX = SourceZoom.ScaleY = scale;
        if (!PageScroll.IsVisible || fraction <= 0) return;
        var note = Item;
        Dispatcher.InvokeAsync(() =>
        {
            if (Item == note && Zoom.ScaleX == scale && PageScroll.IsVisible)
                PageScroll.ScrollToVerticalOffset(fraction * PageScroll.ScrollableHeight);
        }, DispatcherPriority.Loaded);
    }

    internal void UpdateTitle()
    {
        PaneTitle.SetLabel(Item?.DisplayTitle ?? "");
        AutomationProperties.SetName(Handle, PaneTitle.Text);
        AutomationProperties.SetName(ClosePane, "Close pane " + PaneTitle.Text);
    }

    internal void ContinueDraft(Note draft)
    {
        // Keep the editor, undo stack, caret and keyboard focus attached to the local work.
        Item = displayed = draft;
        sourceVersion = sourceMode ? draft.Markdown : null;
        formattedVersion = sourceMode ? null : draft.Markdown;
        dirty = bodyDirty = false;
        UpdateTitle();
    }

    internal void RefreshFromDisk(string? author="External edit")
    {
        if (dirty || Item is not { } note) return;
        StopDrag();
        double offset = PageScroll.VerticalOffset;
        bool atEnd = offset > 0 && PageScroll.ScrollableHeight - offset < 2;
        int titleStart = NameBox.SelectionStart, titleLength = NameBox.SelectionLength;
        int start = Source.SelectionStart, length = Source.SelectionLength;
        var origin = Editor.Document.ContentStart;
        int first = origin.GetOffsetToPosition(Editor.Selection.Start);
        int last = origin.GetOffsetToPosition(Editor.Selection.End);
        string before = Source.Text;
        string[] rows = sourceMode ? [] : EditFlash.Snapshot(Editor,NameBox);
        ShowNote(note);
        if (sourceMode)
        {
            var delta = TextMerge.Difference(before,Source.Text);
            int firstIndex = delta.Map(start);
            Source.Select(firstIndex,delta.Map(start+length)-firstIndex);
            Changes.Show(Source,before,author);
        }
        else
        {
            NameBox.Select(Math.Min(titleStart,NameBox.Text.Length),titleLength);
            titleAtFocus = note.Title;
            var doc = Editor.Document;
            var end = doc.ContentEnd.GetInsertionPosition(System.Windows.Documents.LogicalDirection.Backward);
            Editor.Selection.Select(doc.ContentStart.GetPositionAtOffset(first) ?? end,
                                    doc.ContentStart.GetPositionAtOffset(last) ?? end);
            Changes.Show(Editor,NameBox,rows,author);
        }
        Dispatcher.InvokeAsync(() =>
        {
            if (Item != note || dirty) return;
            if (atEnd) PageScroll.ScrollToBottom(); else PageScroll.ScrollToVerticalOffset(offset);
            Changes.InvalidateVisual();
            if (sourceMode) { Gutter.InvalidateVisual(); Syntax.InvalidateVisual(); }
        }, DispatcherPriority.ContextIdle);
    }

    internal void ShowNote(Note note)
    {
        loading = true;
        try
        {
            bool opening = Item != note;
            if (opening) { ClosePicture(); Changes.Clear(); PageScroll.ScrollToTop(); }
            Item = note;
            UpdateTitle();
            Page.Visibility = sourceMode ? Visibility.Collapsed : Visibility.Visible;
            SourcePage.Visibility = sourceMode ? Visibility.Visible : Visibility.Collapsed;
            LoadDocument(note);
            if (opening) Changes.Restore(note,Source,Editor,NameBox,sourceMode);
        }
        finally { loading = false; }
    }

    private void LoadDocument(Note note)
    {
        // Preserve undo and caret position across a peek at the other view.
        // Never reuse a different note's undo stack, even for identical text.
        if (displayed != note)
        {
            sourceVersion = formattedVersion = null;
            displayed = note;
        }
        if (sourceMode)
        {
            if (sourceVersion == note.Markdown) return;
            Source.IsUndoEnabled = false;
            try { Source.Text = note.Markdown; Source.CaretIndex = note.NeedsTitle ? 2 : 0; }
            finally { Source.IsUndoEnabled = true; }
            SourceTitleHint.Visibility = note.NeedsTitle ? Visibility.Visible : Visibility.Collapsed;
            sourceVersion = note.Markdown;
        }
        else if (formattedVersion != note.Markdown)
        {
            NameBox.IsUndoEnabled = false;
            try { NameBox.Text = note.Title; }
            finally { NameBox.IsUndoEnabled = true; }
            Editor.LoadMarkdown(note.Body);
            WriteHint.Visibility = Editor.IsEmpty ? Visibility.Visible : Visibility.Collapsed;
            UpdateNameState(note);
            formattedVersion = note.Markdown;
        }
    }

    internal void SetSourceMode(bool value)
    {
        if (ViewingPicture) SelectPicture(false);
        if (Item == null) return;
        if (value == sourceMode) { FocusDocument(); return; }
        var note = Item;
        double fraction = PageScroll.VerticalOffset / Math.Max(1,PageScroll.ScrollableHeight);
        StopDrag();
        SelectionChangedByUser(Editor);
        sourceMode = value;
        ShowNote(note);
        Changes.SwitchView(Source,Editor,NameBox,value);
        // WPF normally scrolls the newly focused editor to its top edge, hiding
        // the page padding for one frame. Keep the viewport in charge of position.
        var page = (FrameworkElement)PageScroll.Content;
        static void KeepPosition(object sender, RequestBringIntoViewEventArgs e) => e.Handled = true;
        page.RequestBringIntoView += KeepPosition;
        try
        {
            FocusDocument();
            if (fraction > 0)
            {
                PageScroll.UpdateLayout();
                PageScroll.ScrollToVerticalOffset(fraction * PageScroll.ScrollableHeight);
            }
        }
        finally { page.RequestBringIntoView -= KeepPosition; }
    }

    private void UpdateNameState(Note note)
    {
        TitleHint.Visibility = string.IsNullOrWhiteSpace(NameBox.Text) ? Visibility.Visible : Visibility.Collapsed;
        Editor.IsEnabled = !note.NeedsTitle;
        WriteHint.Text = note.NeedsTitle ? "Enter a title to start writing" : "Start writing…";
    }

    private void SourceChanged(object sender, TextChangedEventArgs e)
    {
        if (!sourceMode || loading || Item == null) return;
        if (Item.IsNew)
        {
            int end = Source.Text.IndexOfAny(['\r','\n']);
            string first = end < 0 ? Source.Text : Source.Text[..end];
            Item.Title = first.TrimStart('#').Trim();
            SourceTitleHint.Visibility = Item.NeedsTitle && first == "# " ? Visibility.Visible : Visibility.Collapsed;
            UpdateTitle();
            TitleChanged?.Invoke();
            if (Item.NeedsTitle && (end < 0 || string.IsNullOrWhiteSpace(Source.Text[end..]) ||
                Source.Text.ReplaceLineEndings("\n") == Item.Markdown))
            {
                dirty = bodyDirty = false;
                return;
            }
        }
        bodyDirty = true;
        MarkDirty();
    }

    internal void Rename()
    {
        if (Item == null) return;
        if (sourceMode)
        {
            if (!Source.Text.StartsWith("# ",StringComparison.Ordinal)) { Source.Focus(); return; }
            int end = Source.Text.IndexOfAny(['\r','\n']);
            Source.Focus();
            Source.Select(2,(end < 0 ? Source.Text.Length : end)-2);
            return;
        }
        NameBox.Focus();
        NameBox.SelectAll();
    }

    private void NameChanged(object sender, TextChangedEventArgs e)
    {
        if (loading || sourceMode || Item is not { } note) return;
        string title = NameBox.Text.ReplaceLineEndings(" ").Trim();
        note.Title = title.Length == 0 && !note.IsNew ? note.SavedTitle : title;
        UpdateNameState(note);
        UpdateTitle();
        TitleChanged?.Invoke();
        if (note.NeedsTitle && !bodyDirty) { dirty = false; return; }
        MarkDirty();
    }

    private void EndRename(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (!loading && !sourceMode && Item is { } note && note.Title != NameBox.Text)
            NameBox.Text = note.Title;
    }

    private void NameKey(object sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Enter or Key.Escape)) return;
        if (e.Key == Key.Escape) NameBox.Text = titleAtFocus;
        if (Item?.NeedsTitle == true) { e.Handled = true; return; }
        Editor.CaretPosition = Editor.Document.ContentStart.GetInsertionPosition(System.Windows.Documents.LogicalDirection.Forward);
        Editor.Focus();
        e.Handled = true;
    }

    private void BodyChanged(object sender, TextChangedEventArgs e)
    {
        if (loading || sourceMode || Item == null) return;
        WriteHint.Visibility = Editor.IsEmpty ? Visibility.Visible : Visibility.Collapsed;
        bodyDirty = true;
        MarkDirty();
    }

    private void MarkDirty()
    {
        Changes.LocalEdit();
        dirty = true;
        Changed?.Invoke();
    }

    internal bool Save(NoteStore store)
    {
        if (!dirty || Item is not { } note) return false;
        if (sourceMode)
        {
            if (note.IsNew) store.CommitNew(note,Source.Text);
            else store.SaveMarkdown(note, Source.Text);
            sourceVersion = note.Markdown;
            UpdateTitle();
            TitleChanged?.Invoke();
        }
        else
        {
            if (bodyDirty) note.Body = Editor.ToMarkdown();
            if (note.IsNew) store.CommitNew(note);
            else store.Save(note);
            formattedVersion = note.Markdown;
        }
        dirty = bodyDirty = false;
        return true;
    }
}
