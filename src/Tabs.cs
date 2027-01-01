using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Notes;

public partial class MainWindow
{
    // Only instantiate an editor when a restored tab is first viewed.
    private readonly List<Note> tabs = [];
    private readonly Dictionary<Note, NotePane> tabEditors = [];
    private readonly Dictionary<Note, (Border Face, TextBlock Title, Button Close)> tabButtons = [];
    private Note? selectedTab, arrowPreview;
    private readonly List<(Note Note,int Index)> closedTabs = [];
    private TabInsertion? tabInsertion;
    private long nextTabScroll;

    private static void DelayPathTooltip(DependencyObject target)
    {
        ToolTipService.SetInitialShowDelay(target,900);
        ToolTipService.SetBetweenShowDelay(target,0);
    }

    private void InitializeTabs()
    {
        if (store.OpenTabIds is { } ids)
        {
            var index = new Dictionary<string,Note>();
            foreach (var n in store.Notes.Where(n => !n.Trashed)) index.TryAdd(n.Id,n);
            foreach (var id in ids.Distinct())
                if (!string.IsNullOrEmpty(id) && index.TryGetValue(id, out var note)) tabs.Add(note);
        }

        void Scroll(int direction) => TabScroll.ScrollToHorizontalOffset(TabScroll.HorizontalOffset +
            direction * Math.Max(110, TabScroll.ViewportWidth * .7));
        ScrollTabsLeft.Click += (_, _) => Scroll(-1);
        ScrollTabsRight.Click += (_, _) => Scroll(1);
        TabScroll.PreviewMouseWheel += (_, e) => { Scroll(-Math.Sign(e.Delta)); e.Handled = true; };
        TabScroll.ScrollChanged += (_, e) =>
        {
            ScrollTabsLeft.IsEnabled = TabScroll.HorizontalOffset > 0;
            ScrollTabsRight.IsEnabled = TabScroll.HorizontalOffset < TabScroll.ScrollableWidth;
        };
        TabStrip.SizeChanged += (_, _) => FitTabs();
        TabList.SizeChanged += (_, _) => FitTabs();
        TabStrip.AllowDrop = true;
        TabStrip.PreviewDragEnter += PreviewTabDrop;
        TabStrip.PreviewDragOver += PreviewTabDrop;
        TabStrip.PreviewDragLeave += (_,_) => ClearTabDrop();
        TabStrip.PreviewDrop += DropTab;
        var menu = EmptyWorkspace.ContextMenu = MenuList();
        menu.Opened += (_,_) =>
        {
            menu.Items.Clear();
            Item(menu,"\uE70F","New note",NewNote,"Ctrl+N");
            AddReopenItem(menu);
        };
    }

    private void PositionTabs(double width)
    {
        // Keep the window controls usable even with the sidebar open at minimum width.
        bool inline = width >= 1120;
        var host = inline ? InlineTabs : LowerTabs;
        if (TabStrip.Parent != host)
        {
            ((Grid)TabStrip.Parent).Children.Remove(TabStrip);
            host.Children.Add(TabStrip);
        }
        TabStrip.Margin = inline ? new Thickness(0) : new Thickness(16,0,16,7);
        // Keep the tab viewport stable for both local and external save messages.
        StatusSlot.Width = inline ? Math.Clamp(width*.13,144,210) : double.NaN;
        Breadcrumb.Visibility = Active == null ? Visibility.Visible : Visibility.Collapsed;
        RootLink.Visibility = Active is { } note && note.Folder != store.Projects &&
            (!inline && width >= 820 || width >= 1320)
            ? Visibility.Visible : Visibility.Collapsed;
        FolderSeparator.Visibility = inline ? RootLink.Visibility : Visibility.Collapsed;
    }

    private void FitTabs()
    {
        TabArrows.Visibility = TabList.ActualWidth > TabStrip.ActualWidth + .5
            ? Visibility.Visible : Visibility.Collapsed;
        if (selectedTab is { } note && tabButtons.TryGetValue(note,out var tab))
            Dispatcher.InvokeAsync(() => { if (tab.Face.IsVisible && selectedTab == note) tab.Face.BringIntoView(); },
                DispatcherPriority.Loaded);
    }

    private NotePane TabEditor(Note note, NotePane? empty = null)
    {
        if (!tabEditors.TryGetValue(note, out var pane))
        {
            pane = empty ?? CreatePane();
            tabEditors[note] = pane;
            if (sourceMode) pane.StartInSource();
        }
        pane.Editor.SpellCheck.IsEnabled = store.SpellCheck;
        pane.SetZoom(store.ZoomPercent / 100d);
        pane.ShowNote(note);
        return pane;
    }

    private void RefreshTabs()
    {
        // A conflict can move the user's active editor to a new local draft.
        foreach (var (note, pane) in tabEditors.ToArray())
            if (note.Trashed || pane.Item != note) tabEditors.Remove(note);
        tabs.RemoveAll(n => n.Trashed);
        foreach (var pane in OpenPanes)
            if (pane.Item is { Trashed:false } note)
            {
                tabEditors[note] = pane;
                if (!tabs.Contains(note)) tabs.Add(note);
            }
        closedTabs.RemoveAll(entry => entry.Note.Trashed || tabs.Contains(entry.Note));
        foreach (var note in tabButtons.Keys.Except(tabs).ToArray())
        {
            TabList.Children.Remove(tabButtons[note].Face);
            tabButtons.Remove(note);
        }
        foreach (var note in tabs)
        {
            if (!tabButtons.ContainsKey(note)) AddTabButton(note);
            UpdateTabLabel(note);
        }
        TabStrip.Visibility = tabs.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (selectedTab != Active)
        {
            selectedTab = Active;
            FitTabs();
        }

        var ids = tabs.Where(n => !n.IsNew).Select(n => n.Id).ToList();
        if (store.OpenTabIds == null || !ids.SequenceEqual(store.OpenTabIds))
        {
            store.OpenTabIds = ids;
            if (ids.Count == 0) store.SelectedId = "";
            else if (!ids.Contains(store.SelectedId)) store.SelectedId = Active is { IsNew:false } saved ? saved.Id : ids[0];
            Attempt(store.SaveSettings);
        }
    }

    private void UpdateTabLabel(Note note)
    {
        if (!tabButtons.TryGetValue(note, out var tab)) return;
        bool selected = Active == note;
        tab.Face.Tag = selected ? "Selected" : null;
        tab.Title.Foreground = ColorBrush(selected ? "SelectedInk" : "Ink");
        tab.Title.FontWeight = selected ? FontWeights.SemiBold : FontWeights.Normal;
        tab.Title.SetLabel(note.DisplayTitle);
        tab.Close.Foreground = ColorBrush(selected ? "SelectedInk" : "Muted");
        var open = (Button)tab.Title.Parent;
        open.IsEnabled = open.IsHitTestVisible = !selected;
        tab.Face.ToolTip = note.IsNew ? null : store.PathFor(note);
        AutomationProperties.SetName(open, note.DisplayTitle);
        AutomationProperties.SetItemStatus(open, selected ? "Active tab" : "");
        AutomationProperties.SetName(tab.Close, "Close " + note.DisplayTitle);
    }

    private void AddTabButton(Note note)
    {
        var title = new TextBlock { FontSize=14, TextTrimming=TextTrimming.CharacterEllipsis,
            MaxWidth=167, VerticalAlignment=VerticalAlignment.Center };
        var hitArea = (ControlTemplate)FindResource("RowHitArea");
        var open = new Button { Style=UiStyle("Action"), Template=hitArea, Content=title, Padding=new Thickness(12,0,7,0) };
        var close = new Button { Style=UiStyle("Tool"), Template=hitArea, Content="\uE711", Width=24, Height=24,
            FontSize=10, Margin=new Thickness(0,0,5,0), ToolTip="Close tab", Focusable=false };
        // Let the hit areas extend through the one-pixel keyboard focus ring.
        var row = new StackPanel { Orientation=Orientation.Horizontal, Margin=new Thickness(-1) };
        row.Children.Add(open);
        row.Children.Add(close);
        var face = new Border { Style=UiStyle("RowFace"), Child=row, Margin=new Thickness(0,0,4,0) };
        DelayPathTooltip(face);
        open.Click += (_, _) => { if (Active != note) Open(note); };
        close.Click += (_, _) => CloseTabs([note]);
        face.PreviewMouseDown += (_, e) =>
        {
            if (e.ChangedButton != MouseButton.Middle) return;
            e.Handled = true;
            CloseTabs([note]);
        };
        EnableNoteDrag(open, () => note.IsNew ? null : note);
        // The active title is display-only. Keep dragging available on its background
        // without giving the title keyboard focus or registering a button click.
        face.MouseLeftButtonDown += (_, e) =>
        {
            if (e.OriginalSource == face && Active == note) face.CaptureMouse();
        };
        face.MouseLeftButtonUp += (_, _) => { if (face.IsMouseCaptured) face.ReleaseMouseCapture(); };
        EnableNoteDrag(face, () => note.IsNew ? null : note);
        var menu = face.ContextMenu = MenuList();
        menu.Opened += (_, _) =>
        {
            menu.Items.Clear();
            Item(menu, "\uE711", "Close tab", () => CloseTabs([note]), note == Active ? "Ctrl+W" : "");
            Item(menu, "\uE8A1", "Close other tabs", () => { Open(note); if (Active == note)
                CloseTabs(tabs.Where(n => n != note).ToArray()); }, enabled: tabs.Count > 1);
            Item(menu, "\uE8BB", "Close all tabs", () => CloseTabs(tabs.ToArray()), "Ctrl+Shift+W");
            if (closedTabs.Count > 0) { Rule(menu); AddReopenItem(menu); }
        };
        tabButtons[note] = (face,title,close);
        TabList.Children.Add(face);
    }

    private void AddReopenItem(ContextMenu menu) =>
        Item(menu,"\uE7A7","Reopen closed tab",ReopenTab,"Ctrl+Shift+T",closedTabs.Count > 0);

    private void ReopenTab()
    {
        while (closedTabs.Count>0)
        {
            var (note,index)=closedTabs[^1];
            if (note.Trashed || tabs.Contains(note) || !System.IO.File.Exists(store.PathFor(note)))
            {
                closedTabs.RemoveAt(closedTabs.Count-1);
                continue;
            }
            Open(note);
            if (Active == note) MoveTab(note,Math.Min(index,tabs.Count-1));
            return;
        }
    }

    private void CloseTabs(Note[] closing) => RemoveTabs(closing,true);

    private void RemoveTabs(Note[] closing,bool remember)
    {
        if (closing.Length == 0 || !SaveCurrent()) return;
        int old = Active != null ? tabs.IndexOf(Active) : 0;
        if (remember)
        {
            // Keep only references to saved notes. Reopen the active one first after Close all.
            foreach (var item in closing.Select(n=>(Note:n, Index:tabs.IndexOf(n)))
                         .OrderBy(x=>x.Note==Active).ThenByDescending(x=>x.Index))
                if (!item.Note.IsNew && !item.Note.Trashed && item.Index>=0) closedTabs.Add(item);
            if (closedTabs.Count>20) closedTabs.RemoveRange(0,closedTabs.Count-20);
        }
        foreach (var item in closing)
        {
            tabs.Remove(item);
            tabEditors.Remove(item);
            if (item.IsNew) activity.Remove(item);
            if (arrowPreview == item) arrowPreview = null;
        }
        bool changed = false;
        for (int i=0; i<slots.Length; i++)
            if (slots[i]?.Item is { } note && closing.Contains(note))
            {
                slots[i] = null;
                changed = true;
            }
        if (changed) NormalizePanes();
        if (tabs.Count == 0 || current.Note is { } currentNote && closing.Contains(currentNote))
        {
            var next = focusedPane.Item ?? (tabs.Count == 0 ? null : tabs[Math.Clamp(old,0,tabs.Count-1)]);
            Navigate(next == null ? new Place(Section.Blank) : new Place(Section.Editor, next));
        }
        RefreshTabs();
    }

    private bool TabShortcut(Key key, ModifierKeys modifiers, bool repeat)
    {
        bool reverse = modifiers == (ModifierKeys.Control | ModifierKeys.Shift);
        if (key==Key.T && reverse && closedTabs.Count>0)
        {
            if (!repeat) ReopenTab();
            return true;
        }
        if ((!reverse && modifiers != ModifierKeys.Control) || tabs.Count == 0) return false;
        if (key == Key.W)
        {
            if (!repeat)
            {
                if (reverse) CloseTabs(tabs.ToArray());
                else if (Active is { } note) CloseTabs([note]);
            }
            return true;
        }
        if (key != Key.Tab) return false;
        int start = Active == null ? (reverse ? 0 : -1) : tabs.IndexOf(Active);
        Open(tabs[(start + (reverse ? -1 : 1) + tabs.Count) % tabs.Count]);
        return true;
    }

    private void PreviewRowNote(Note note)
    {
        // Repeated arrow navigation should not fill the strip with transient tabs.
        var prior = arrowPreview;
        bool newTab = !tabs.Contains(note);
        Open(note);
        if (Active != note) return;
        if (prior != null && prior != note && PaneFor(prior) == null) RemoveTabs([prior],false);
        arrowPreview = newTab ? note : null;
    }

    private sealed class TabInsertion(ScrollViewer viewport) : Adorner(viewport)
    {
        internal double X;
        protected override void OnRender(DrawingContext dc)
        {
            var x=Math.Clamp(X,1,Math.Max(1,ActualWidth-1));
            dc.DrawRoundedRectangle((Brush)viewport.FindResource("Accent"),null,
                new Rect(x-1,4,2,Math.Max(1,ActualHeight-8)),1,1);
        }
    }

    private void ClearTabDrop()
    {
        if (tabInsertion==null) return;
        AdornerLayer.GetAdornerLayer(TabScroll)?.Remove(tabInsertion);
        tabInsertion=null;
    }

    private int TabBoundary(double x)
    {
        for (int index=0;index<tabs.Count;index++)
        {
            var face=tabButtons[tabs[index]].Face;
            if (x < face.TranslatePoint(new Point(face.ActualWidth/2,0),TabScroll).X) return index;
        }
        return tabs.Count;
    }

    private void PreviewTabDrop(object sender,DragEventArgs e)
    {
        if (draggedNote==null || !tabs.Contains(draggedNote)) return;
        e.Handled=true;
        e.Effects=DragDropEffects.Move;
        double x=e.GetPosition(TabScroll).X;
        if (TabScroll.ScrollableWidth>0 && Environment.TickCount64>=nextTabScroll)
        {
            int step=x<22 ? -28 : x>TabScroll.ActualWidth-22 ? 28 : 0;
            if (step!=0)
            {
                TabScroll.ScrollToHorizontalOffset(TabScroll.HorizontalOffset+step);
                nextTabScroll=Environment.TickCount64+60;
            }
        }
        int boundary=TabBoundary(x);
        if (tabInsertion==null)
        {
            if (AdornerLayer.GetAdornerLayer(TabScroll) is not { } layer) return;
            tabInsertion=new TabInsertion(TabScroll) { IsHitTestVisible=false };
            layer.Add(tabInsertion);
        }
        var edge=tabButtons[tabs[Math.Min(boundary,tabs.Count-1)]].Face;
        tabInsertion.X=edge.TranslatePoint(new Point(boundary==tabs.Count ? edge.ActualWidth+2 : -2,0),TabScroll).X;
        tabInsertion.InvalidateVisual();
    }

    private void DropTab(object sender,DragEventArgs e)
    {
        ClearTabDrop();
        if (draggedNote is not { } note || !tabs.Contains(note)) return;
        int boundary=TabBoundary(e.GetPosition(TabScroll).X);
        MoveTab(note,boundary>tabs.IndexOf(note) ? boundary-1 : boundary);
        e.Handled=true;
        e.Effects=DragDropEffects.Move;
    }

    private void MoveTab(Note note,int destination)
    {
        int old=tabs.IndexOf(note);
        if (old<0 || old==destination || destination<0 || destination>=tabs.Count) return;
        if (arrowPreview==note) arrowPreview=null;
        tabs.RemoveAt(old);
        tabs.Insert(destination,note);
        var face=tabButtons[note].Face;
        TabList.Children.Remove(face);
        TabList.Children.Insert(destination,face);
        RefreshTabs();
        FitTabs();
    }
}
