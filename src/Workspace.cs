using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace Notes;

public partial class MainWindow
{
    // Slots are row-major. A wide or tall pane occupies its top-left slot.
    private enum PaneLayout { Single, Columns, Rows, Four }
    private readonly NotePane?[] slots = new NotePane?[4];
    private IEnumerable<NotePane> OpenPanes => slots.OfType<NotePane>();
    private NotePane focusedPane = null!;
    private PaneLayout layout;
    private NotePane? PaneFor(Note note) => OpenPanes.FirstOrDefault(p => p.Item == note);

    private void InitializeWorkspace()
    {
        slots[0] = focusedPane = CreatePane();
        ArrangePanes();
    }

    private NotePane CreatePane()
    {
        var pane = new NotePane { CopyText = text => Attempt(() => copyText(text)) };
        pane.Editor.SpellCheck.IsEnabled = store.SpellCheck;
        pane.Editor.LinkClicked += url => OpenLink(pane,url);
        pane.PictureScroll.IsVisibleChanged += (_, _) => { if (pane == focusedPane) UpdateZoomBar(); };
        pane.SetZoom(store.ZoomPercent / 100d);
        pane.Changed += () =>
        {
            // Throttle writes even while typing continuously.
            if (!autosave.IsEnabled) autosave.Start();
            if (pane.Item == arrowPreview) arrowPreview = null;
            if (pane.Item != null) Signal(pane.Item, Activity.Editing);
        };
        pane.TitleChanged += () =>
        {
            if (pane.Item != null) UpdateTabLabel(pane.Item);
            if (pane == focusedPane && Active == pane.Item)
            {
                activeLabel?.SetLabel(pane.Item?.Title ?? "");
                RefreshBreadcrumb();
            }
        };
        pane.PreviewMouseDown += (_, _) => ActivatePane(pane);
        pane.GotKeyboardFocus += (_, _) => ActivatePane(pane);
        pane.ClosePane.Click += (_, _) => ClosePane(pane);
        pane.SoloPane.Click += (_, _) => ShowAlone(pane);
        pane.Handle.Click += (_, _) => pane.FocusDocument();
        EnableNoteDrag(pane.Handle, () => pane.Item?.IsNew == true ? null : pane.Item);
        InstallMenus(pane.Editor, pane.NameBox, pane.Source);
        return pane;
    }

    private void ShowInWorkspace(Note note)
    {
        var visible = PaneFor(note);
        if (visible != null)
        {
            focusedPane = visible;
            focusedPane.ShowNote(note);
            HighlightPane();
            return;
        }
        int slot = Array.IndexOf(slots, focusedPane);
        var next = TabEditor(note, focusedPane.Item == null ? focusedPane : null);
        if (next == focusedPane) return;
        double offset = next.PageScroll.VerticalOffset;
        slots[slot] = focusedPane = next;
        ArrangePanes();
        Dispatcher.InvokeAsync(() =>
        {
            if (focusedPane == next && Active == note) next.PageScroll.ScrollToVerticalOffset(offset);
        }, System.Windows.Threading.DispatcherPriority.ContextIdle);
    }

    private void ActivatePane(NotePane pane)
    {
        if (loading || Active == null || pane.Item is not { Trashed:false } note || !slots.Contains(pane)) return;
        ClearSelection();
        if (pane == focusedPane) return;
        SaveCurrent();
        focusedPane = pane;
        current = new Place(Section.Editor,note);
        if (!note.IsNew)
        {
            store.SelectedId = note.Id;
            Attempt(store.SaveSettings);
        }
        HighlightPane();
        RefreshBreadcrumb();
        UpdateViewButtons();
        RefreshLibrary();
    }

    private void HighlightPane()
    {
        foreach (var pane in OpenPanes)
        {
            pane.PaneHeader.Background = pane == focusedPane ? ColorBrush("Active") : ColorBrush("PaneHeader");
            pane.PaneTitle.Foreground = ColorBrush(pane == focusedPane ? "SelectedInk" : "Muted");
        }
    }

    private static void PlaceCell(FrameworkElement element, PaneLayout kind, int index)
    {
        Grid.SetColumn(element,index % 2);
        Grid.SetRow(element,index / 2);
        Grid.SetRowSpan(element,kind is PaneLayout.Single or PaneLayout.Columns ? 2 : 1);
        Grid.SetColumnSpan(element,kind is PaneLayout.Single or PaneLayout.Rows ? 2 : 1);
    }

    private void ArrangePanes()
    {
        PaneGrid.Children.Clear();
        for (int i = 0; i < slots.Length; i++)
        {
            if (i > 0 && layout == PaneLayout.Single || i >= 2 && layout == PaneLayout.Columns ||
                i % 2 == 1 && layout == PaneLayout.Rows) continue;
            var pane = slots[i];
            if (pane != null)
            {
                bool split = layout != PaneLayout.Single;
                pane.PaneHeader.Visibility = split ? Visibility.Visible : Visibility.Collapsed;
                pane.NameBox.FontSize = split ? 22 : 26;
                pane.TitleHint.FontSize = pane.NameBox.FontSize;
                var page = (Grid)pane.PageScroll.Content;
                if (split) page.Margin = new Thickness(16,16,16,20);
                else page.ClearValue(MarginProperty);
            }
            FrameworkElement element = pane != null ? pane : EmptyPane(i);
            PlaceCell(element,layout,i);
            element.Margin = new Thickness(i % 2, i / 2, 0, 0);
            PaneGrid.Children.Add(element);
        }
        HighlightPane();
    }

    private FrameworkElement EmptyPane(int slot)
    {
        var pick = new Button { Style=UiStyle("Tool"), Content="\uE710", Foreground=ColorBrush("Muted"),
            ToolTip="Open a note here or drag one into this pane" };
        AutomationProperties.SetName(pick,"Open a note here");
        pick.Click += (_, _) =>
        {
            var menu = MenuList();
            foreach (var candidate in store.Notes.Where(n => !n.Trashed && PaneFor(n) == null))
            {
                var name = candidate.Folder == store.Projects ? candidate.Title : candidate.Folder.Name + "  ›  " + candidate.Title;
                Item(menu, "\uE8A1", name, () => PutNote(candidate,PaneLayout.Four,slot));
            }
            if (menu.Items.Count == 0) { Notify("All notes are already open"); return; }
            menu.PlacementTarget = pick;
            menu.Placement = PlacementMode.Bottom;
            menu.IsOpen = true;
        };
        return new Border { Background=ColorBrush("EmptyPane"), Child=pick };
    }

    private void ShowAlone(NotePane pane)
    {
        if (!SaveCurrent()) return;
        Array.Clear(slots);
        slots[0] = focusedPane = pane;
        layout = PaneLayout.Single;
        ArrangePanes();
        Open(pane.Item!);
    }

    private void ClosePane(NotePane pane)
    {
        if (pane.Item != null && layout != PaneLayout.Single) CloseTabs([pane.Item]);
    }

    private void NormalizePanes()
    {
        var remaining = OpenPanes.ToList();
        if (!remaining.Contains(focusedPane)) focusedPane = remaining.FirstOrDefault() ?? CreatePane();
        if (remaining.Count <= 1)
        {
            Array.Clear(slots);
            slots[0] = focusedPane;
            layout = PaneLayout.Single;
        }
        ArrangePanes();
    }

    private (PaneLayout Kind, int Slot, string Label) TargetFor(Note note, Point point)
    {
        double x = point.X / Math.Max(1,Workspace.ActualWidth);
        double y = point.Y / Math.Max(1,Workspace.ActualHeight);
        int column = x < .5 ? 0 : 1, row = y < .5 ? 0 : 2;
        if (focusedPane.Item == null) return (PaneLayout.Single,0,"Open note");
        bool side = x < .34 || x > .66, end = y < .25 || y > .75;
        var existing = PaneFor(note);
        if (layout == PaneLayout.Single)
        {
            if (existing != null || (!side && !end)) return (PaneLayout.Single,0,"Open note");
            if (!end) return (PaneLayout.Columns,column,column == 0 ? "Open on left" : "Open on right");
            if (!side) return (PaneLayout.Rows,row,row == 0 ? "Open above" : "Open below");
        }
        if (existing != null && layout == PaneLayout.Columns && !end)
            return (layout,column,"Move pane");
        if (existing != null && layout == PaneLayout.Rows && !side)
            return (layout,row,"Move pane");
        int slot = row + column;
        string label = layout != PaneLayout.Four ? "Open in grid" :
            slots[slot] == null ? "Open here" : existing != null ? "Swap panes" :
            slots.Contains(null) ? "Open here" : "Replace pane";
        return (PaneLayout.Four,slot,label);
    }

    private void PreviewPaneDrop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        e.Effects = DragDropEffects.None;
        if (draggedNote == null) return;
        e.Effects = DragDropEffects.Link;
        var target = TargetFor(draggedNote,e.GetPosition(Workspace));
        PlaceCell(PreviewArea,target.Kind,target.Slot);
        DropLabel.Text = target.Label;
        PreviewArea.Visibility = Visibility.Visible;
    }

    private void HideDrop(object sender, DragEventArgs e) => PreviewArea.Visibility = Visibility.Collapsed;

    private void DropInWorkspace(object sender, DragEventArgs e)
    {
        e.Handled = true;
        if (draggedNote is not { } note) return;
        var target = TargetFor(note,e.GetPosition(Workspace));
        PreviewArea.Visibility = Visibility.Collapsed;
        e.Effects = DragDropEffects.Link;
        PutNote(note,target.Kind,target.Slot);
    }

    private void PutNote(Note note, PaneLayout kind, int slot)
    {
        if (note.Trashed || !SaveCurrent()) return;
        if (kind == PaneLayout.Single) { Open(note); return; }
        var pane = PaneFor(note);
        int old = pane == null ? -1 : Array.IndexOf(slots,pane);
        if (old >= 0)
            (slots[old],slots[slot]) = (slots[slot],slots[old]);
        else
        {
            // Keep the previous note on screen whenever a spare cell exists.
            int spare = kind == PaneLayout.Columns ? 1 : kind == PaneLayout.Rows ? 2 :
                layout == PaneLayout.Rows ? slot ^ 1 : slot ^ 2;
            if (slots[spare] != null) spare = Array.IndexOf(slots,null);
            if (slots[slot] != null && spare >= 0) slots[spare] = slots[slot];
            slots[slot] = pane = TabEditor(note);
        }
        layout = kind;
        focusedPane = pane!;
        ArrangePanes();
        Open(note);
    }
}
