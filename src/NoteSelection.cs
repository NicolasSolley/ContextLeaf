using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Notes;

public partial class MainWindow
{
    private readonly HashSet<Note> marked = new();
    private Note? anchor;
    private bool browserSelection;

    private IEnumerable<Button> NoteRows(bool browser) => browser
        ? BrowseItems.Children.OfType<DockPanel>().SelectMany(row => row.Children.OfType<Button>()).Where(b => b.DataContext is Note)
        : Library.Children.OfType<Button>().Where(b => b.DataContext is Note);

    private void AttachNoteMenu(Button button, Note note, bool browser)
    {
        EnableNoteDrag(button, () => note);
        AutomationProperties.SetHelpText(button, "Ctrl+click to select notes. Shift+click to select a range.");
        button.Click += (_, _) =>
        {
            bool browse = !browser && Keyboard.Modifiers == ModifierKeys.None && marked.Count == 0;
            ClickNote(note,browser,Keyboard.Modifiers);
            if (browse && Active == note) FocusRow(note);
        };
        var menu = MenuList();
        button.ContextMenu = menu;
        menu.Opened += (_, _) =>
        {
            menu.Items.Clear();
            if (marked.Count > 0 && browser == browserSelection)
            {
                Item(menu, "\uE73E", marked.Contains(note) ? "Deselect note" : "Select note",
                    () => ClickNote(note,browser,ModifierKeys.Control));
                Item(menu, "\uE8B3", "Select all", () => SelectAllRows(browser), "Ctrl+A");
                Item(menu, "\uE711", "Cancel selection", ClearSelection, "Esc");
                Rule(menu);
                Item(menu, "\uE74D", $"Move {marked.Count} to Trash", TrashMarked, "Delete");
                return;
            }
            Item(menu, "\uE762", "Select notes", () =>
            {
                button.Focus();
                ClickNote(note,browser,ModifierKeys.Control);
            });
            Rule(menu);
            NoteOptions(menu, note);
        };
    }

    private void ClickNote(Note note, bool browser, ModifierKeys modifiers)
    {
        if (browserSelection != browser) ClearSelection();
        if (marked.Count == 0 && (modifiers & (ModifierKeys.Shift | ModifierKeys.Control)) == 0)
        {
            if (note == Active) ExpandPath(note.Folder);
            Open(note);
            return;
        }
        browserSelection = browser;
        if (modifiers.HasFlag(ModifierKeys.Shift))
        {
            var order = NoteRows(browser).Select(b => (Note)b.DataContext).ToList();
            int start = order.IndexOf(anchor ?? Active ?? note), end = order.IndexOf(note);
            if (end < 0) return;
            if (start < 0) start = end;
            anchor = order[start];
            if (!modifiers.HasFlag(ModifierKeys.Control)) marked.Clear();
            for (int i = Math.Min(start,end); i <= Math.Max(start,end); i++) marked.Add(order[i]);
        }
        else
        {
            if (!marked.Add(note)) marked.Remove(note);
            anchor = marked.Count == 0 ? null : note;
        }
        PaintSelection();
    }

    private void SelectAllRows(bool browser)
    {
        if (browser != browserSelection) ClearSelection();
        browserSelection = browser;
        foreach (var row in NoteRows(browser)) marked.Add((Note)row.DataContext);
        PaintSelection();
    }

    private void ClearSelection()
    {
        if (marked.Count == 0) return;
        marked.Clear();
        anchor = null;
        PaintSelection();
    }

    private void PaintSelection()
    {
        bool selecting = marked.Count > 0;
        SelectionBar.Visibility = selecting ? Visibility.Visible : Visibility.Collapsed;
        LibraryHeading.Visibility = selecting ? Visibility.Collapsed : Visibility.Visible;
        SelectionCount.Text = $"{marked.Count} selected";
        foreach (var button in NoteRows(false))
        {
            var note = (Note)button.DataContext;
            bool chosen = marked.Contains(note);
            bool lit = selecting ? chosen : current.Note == note;
            button.Tag = lit ? "Selected" : null;
            var icon = (TextBlock)((Grid)((DockPanel)button.Content).Children[0]).Children[0];
            icon.Foreground = ColorBrush(lit ? "Accent" : "DimIcon");
            icon.Text = chosen ? "\uE73E" : note.Favorite ? "\uE735" : "\uE8A1";
            AutomationProperties.SetItemStatus(button, chosen ? "Selected" : "");
            PaintActivity(button,note);
        }
        foreach (var button in NoteRows(true))
        {
            bool chosen = marked.Contains((Note)button.DataContext);
            button.Background = chosen ? ColorBrush("Active") : Brushes.Transparent;
            AutomationProperties.SetItemStatus(button, chosen ? "Selected" : "");
        }
    }

    private bool SelectionShortcut(Key key, ModifierKeys modifiers)
    {
        if (key == Key.Escape && marked.Count > 0) { ClearSelection(); return true; }
        var button = Keyboard.FocusedElement as Button;
        bool onRow = button?.DataContext is Note;
        if (key == Key.A && modifiers == ModifierKeys.Control && onRow)
        {
            SelectAllRows(BrowseItems.IsAncestorOf(button!));
            return true;
        }
        if (marked.Count == 0 || key != Key.Delete) return false;
        if (modifiers == (ModifierKeys.Control | ModifierKeys.Shift) ||
            (modifiers == ModifierKeys.None && (onRow || SelectionBar.IsKeyboardFocusWithin)))
        {
            TrashMarked();
            return true;
        }
        return false;
    }

    private void CancelSelectionClick(object sender, RoutedEventArgs e) => ClearSelection();
    private void TrashSelectionClick(object sender, RoutedEventArgs e) => TrashMarked();

    private void TrashMarked()
    {
        // Only operate on notes still present in the list the user selected from.
        var batch = NoteRows(browserSelection).Select(b => (Note)b.DataContext).Where(marked.Contains).ToArray();
        if (batch.Length > 0) TrashNotes(batch);
    }

    private void TrashNote(Note note) => TrashNotes([note]);

    private void TrashNotes(Note[] notes)
    {
        if (!SaveCurrent()) return;
        var previous = current;
        var moved = new List<Note>();
        string? failure = null;
        foreach (var note in notes)
        {
            if (note.Trashed) continue;
            try { store.Trash(note); }
            catch (Exception ex) { failure = ex.Message; }
            if (note.Trashed) moved.Add(note);
            if (failure != null) break;
        }
        if (moved.Count == 0) { if (failure != null) Notify(failure); return; }
        ClearSelection();
        if (OpenPanes.Any(p => p.Item?.Trashed == true))
        {
            for (int i = 0; i < slots.Length; i++)
                if (slots[i]?.Item?.Trashed == true) slots[i] = null;
            NormalizePanes();
        }
        if (previous.Note?.Trashed == true)
        {
            var next = focusedPane.Item ?? store.Notes.FirstOrDefault(n => !n.Trashed && n.Id == store.SelectedId);
            Navigate(next == null ? new Place(Section.All) : new Place(Section.Editor, next));
        }
        else
        {
            RefreshLibrary(false);
            if (Active == null) RenderBrowser();
        }
        var message = failure == null ? (moved.Count == 1 ? "Moved to Trash" : $"Moved {moved.Count} notes to Trash")
            : $"Moved {moved.Count} of {notes.Length}. {failure}";
        Notify(message, "Undo", () => UndoTrash(moved, previous), failure != null);
    }

    private void UndoTrash(List<Note> moved, Place previous)
    {
        if (!SaveCurrent()) return;
        string? failure = null;
        foreach (var note in moved.Where(n => n.Trashed))
        {
            try { store.Restore(note); }
            catch (Exception ex) { failure = ex.Message; break; }
        }
        if (previous.Note is { Trashed:false } old && moved.Contains(old)) Open(old);
        else
        {
            if (Active != null) { store.SelectedId = Active.Id; Attempt(store.SaveSettings); }
            RefreshLibrary(false);
            if (Active == null) RenderBrowser();
        }
        if (failure != null) Notify(failure, "Retry", () => UndoTrash(moved,previous), true);
    }
}
