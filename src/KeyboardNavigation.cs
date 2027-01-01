using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Notes;

public partial class MainWindow
{
    // Folder actions, separators and headings are outside the arrow-key order.
    private IEnumerable<Button> LibraryRows()
    {
        foreach (var item in Library.Children)
        {
            if (item is Button row) yield return row;
            else if (item is Border { DataContext: NoteFolder, Child: DockPanel panel })
                yield return panel.Children.OfType<Button>().Last();
        }
    }

    private static void FocusRow(Button? row)
    {
        if (row==null) return;
        row.Focus();
        row.BringIntoView();
    }

    private void FocusRow(Note note) => FocusRow(NoteRows(false).FirstOrDefault(b=>b.DataContext==note));

    private void BrowseRow(Button row, bool preview)
    {
        // Opening a note rebuilds the sidebar. Recover focus by note identity
        // so a second arrow goes to the next row instead of moving the caret.
        if (preview && row.DataContext is Note note && note!=Active &&
            Search.Text.Length==0 && marked.Count==0)
        {
            PreviewRowNote(note);
            if (Active==note) FocusRow(note);
        }
        else FocusRow(row);
    }

    private bool NavigateRows(Key key, FrameworkElement? origin)
    {
        if (origin==null) return false;
        if (key==Key.Escape && Active is { } active && origin != focusedPane.NameBox && PaneGrid.IsAncestorOf(origin) &&
            Notice.Visibility!=Visibility.Visible)
        {
            if (!SaveCurrent()) return true;
            SetSidebar(true);
            Search.Clear();
            ExpandPath(active.Folder);
            if (active.Folder==store.Projects && !NoteRows(false).Any(b=>b.DataContext==active))
                allUnfiled=true;
            RefreshLibrary();
            FocusRow(active);
            return true;
        }
        if (key is not (Key.Up or Key.Down or Key.Left or Key.Right or Key.Enter)) return false;
        if (key==Key.Down && origin==Search)
        {
            var first=LibraryRows().FirstOrDefault();
            if(first==null) return false;
            FocusRow(first);
            return true;
        }
        if (origin is not Button currentRow) return false;
        bool browser=BrowseItems.IsAncestorOf(currentRow);
        if (!browser && !Library.IsAncestorOf(currentRow)) return false;
        var rows=(browser ? NoteRows(true) : LibraryRows()).ToList();
        int index=rows.IndexOf(currentRow);
        if (index<0) return false;
        if (key is Key.Up or Key.Down)
        {
            int next=index+(key==Key.Down ? 1 : -1);
            if (next>=0 && next<rows.Count) BrowseRow(rows[next],!browser);
            else if (next<0 && !browser && Search.Text.Length>0) Search.Focus();
            return true;
        }
        if (currentRow.DataContext is Note note)
        {
            if (key==Key.Left)
            {
                if (browser) FocusRow(note);
                else if (Search.Text.Length>0) Search.Focus();
                else if (note.Folder!=store.Projects) FocusFolder(note.Folder);
                return true;
            }
            if (marked.Count!=0) return false;
            Open(note);
            return true;
        }
        if (currentRow.DataContext is NoteFolder folder)
        {
            if (key==Key.Enter) return false;
            if (key==Key.Right && folder.Expanded)
            {
                if (index+1<rows.Count && (rows[index+1].DataContext switch {
                    NoteFolder child => child.Parent==folder, Note item => item.Folder==folder, _ => false }))
                    BrowseRow(rows[index+1],true);
            }
            else if (key==Key.Left && !folder.Expanded)
            {
                if (folder.Parent is { } parent && parent!=store.Projects) FocusFolder(parent);
            }
            else currentRow.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            return true;
        }
        // The only other row is Show all / Show less.
        if (key is Key.Right or Key.Enter)
        {
            currentRow.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var refreshed=LibraryRows().ToList();
            if (refreshed.Count>0) FocusRow(refreshed[Math.Min(index,refreshed.Count-1)]);
            return true;
        }
        return false;
    }
}
