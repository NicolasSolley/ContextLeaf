using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace Notes;

// Keep the rows in keyboard order. Draw guides behind them so they don't
// participate in hit testing, selection, or drag and drop.
public sealed class LibraryPanel : StackPanel
{
    internal readonly List<(int First, int Last, double X)> Guides = [];

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        if (Guides.Count == 0) return;
        var pen = new Pen((Brush)FindResource("SidebarRule"),1);
        foreach (var (first,last,x) in Guides)
        {
            var top = LayoutInformation.GetLayoutSlot((FrameworkElement)Children[first]).Top;
            var bottom = LayoutInformation.GetLayoutSlot((FrameworkElement)Children[last]).Bottom;
            dc.DrawLine(pen,new Point(x,top+1),new Point(x,bottom-8));
        }
    }
}

// The same slot can show the page, a favorite star or a selection check.
internal sealed class NoteIcon : TextBlock
{
    private static readonly Geometry Page = Geometry.Parse(
        "M5,1.5 H12 L17.25,6.75 V16.5 Q17.25,18.5 15.25,18.5 H5 Q3,18.5 3,16.5 V3.5 Q3,1.5 5,1.5 Z " +
        "M11.75,1.75 V5.5 Q11.75,7 13.25,7 H17 M6.5,10.5 H13.75 M6.5,13.75 H12");

    private readonly Viewbox page = new() { IsHitTestVisible=false,
        HorizontalAlignment=HorizontalAlignment.Left, VerticalAlignment=VerticalAlignment.Center };

    internal void AddPage(Grid slot)
    {
        var canvas = new Canvas { Width=20, Height=20 };
        var glyph = new System.Windows.Shapes.Path { Data=Page, StrokeThickness=1.35,
            StrokeLineJoin=PenLineJoin.Round, StrokeStartLineCap=PenLineCap.Round, StrokeEndLineCap=PenLineCap.Round };
        glyph.SetBinding(System.Windows.Shapes.Shape.StrokeProperty, new System.Windows.Data.Binding(nameof(Foreground)) { Source=this });
        canvas.Children.Add(glyph);
        page.Child=canvas;
        page.Width=page.Height=FontSize;
        Panel.SetZIndex(page,-1);
        slot.Children.Add(page);
    }

    internal void ShowState(bool chosen, bool favorite)
    {
        Text = chosen ? "\uE73E" : favorite ? "\uE735" : "";
        page.Visibility = Text.Length==0 ? Visibility.Visible : Visibility.Collapsed;
    }
}

public partial class MainWindow
{
    private enum FolderAction { Create, Rename, Remove, Move, Template }
    private NoteTemplate? destinationTemplate;
    private FolderAction folderAction;
    private NoteFolder? dialogFolder;
    private Note? movingNote, draggedNote;
    private NoteFolder CurrentFolder => (Keyboard.FocusedElement as FrameworkElement)?.DataContext switch
    {
        NoteFolder folder => folder,
        Note note => note.Folder,
        _ => Active?.Folder ?? store.Projects
    };

    private void AddToProjects(object sender, RoutedEventArgs e)
    {
        var menu = FolderMenu(store.Projects);
        menu.PlacementTarget = Add;
        menu.Placement = PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    private ContextMenu FolderMenu(NoteFolder folder)
    {
        var menu = MenuList();
        Item(menu, "\uE70F", "New note", () => NewNoteIn(folder), "Ctrl+N");
        Item(menu, "\uE8F4", folder == store.Projects ? "New folder" : "New subfolder",
            () => AskFolder(FolderAction.Create, folder), "Ctrl+Shift+N");
        Item(menu, "\uE8E5", "Import Markdown…", () => ChooseMarkdown(folder), "Ctrl+O");
        Item(menu, "\uE8C8", "Copy agent prompt", () => CopyAgentInstructions(folder));
        if (folder == store.Projects)
        {
            Rule(menu);
            AddReopenItem(menu);
            Item(menu, "\uE902", "Join live note…", () => Collaborate(null));
            return menu;
        }
        Rule(menu);
        Item(menu, "\uE8AC", "Rename folder", () => AskFolder(FolderAction.Rename, folder), "F2");
        Item(menu, "\uE838", "Open in Explorer", () => Attempt(() =>
            Process.Start(new ProcessStartInfo(store.FolderPath(folder)) { UseShellExecute = true })));
        bool empty = !tabs.Any(n => n.IsNew && n.Folder == folder) && store.CanRemoveFolder(folder);
        Item(menu, "\uE74D", "Remove empty folder", () => AskFolder(FolderAction.Remove, folder), enabled: empty);
        return menu;
    }

    private bool CanCollapseFolders => store.Folders.Any(f => f.Expanded && f.Parent == store.Projects);

    private void UpdateFolderToggle()
    {
        bool collapse = CanCollapseFolders;
        string label = collapse ? "Collapse all" : "Expand all";
        ToggleFolders.Visibility = store.Folders.Count > 0 && string.IsNullOrWhiteSpace(Search.Text)
            ? Visibility.Visible : Visibility.Collapsed;
        ToggleFolders.ToolTip = label;
        AutomationProperties.SetName(ToggleFolders, label);
        FolderArrows.Data = (Geometry)FindResource(collapse ? "CollapseIcon" : "ExpandIcon");
    }

    private void ToggleFoldersClick(object sender, RoutedEventArgs e)
    {
        bool expand = !CanCollapseFolders;
        foreach (var item in store.Folders) item.Expanded = expand;
        Attempt(store.SaveSettings);
        RefreshLibrary(false);
        LibraryScroll.ScrollToTop();
    }

    private void ExpandPath(NoteFolder folder)
    {
        bool changed = false;
        for (var p = folder; p?.Parent != null; p = p.Parent)
        {
            if (p.Expanded) continue;
            p.Expanded = changed = true;
        }
        if (changed) Attempt(store.SaveSettings);
    }

    private void RevealFolder(object sender, RoutedEventArgs e)
    {
        if (Active is not { } note || note.Folder == store.Projects) { AllClick(sender, e); return; }
        Search.Clear();
        ExpandPath(note.Folder);
        RefreshLibrary();
        FocusFolder(note.Folder);
    }

    private void FocusFolder(NoteFolder folder)
    {
        var row = Library.Children.OfType<Border>().FirstOrDefault(row => row.DataContext == folder);
        if (row?.Child is DockPanel panel && panel.Children.OfType<Button>().LastOrDefault() is { } button)
        {
            button.Focus();
            button.BringIntoView();
        }
        else Add.Focus();
    }

    private const int UnfiledLimit = 10;
    private bool allUnfiled;

    private object[]? lastOrder;
    private bool pendingOrder;

    // A plain tab change only moves the selection. Keep the existing sidebar
    // controls, their keyboard focus and scroll position when the row is present.
    private bool SelectExistingRow()
    {
        var button=NoteRows(false).FirstOrDefault(b=>b.DataContext==Active);
        if(button?.Content is not DockPanel panel || panel.Children[1] is not TextBlock label) return false;
        RefreshTabs();
        activeLabel=label;
        foreach(var row in NoteRows(false))
        {
            bool selected=row==button;
            if((row.Tag is "Selected")==selected) continue;
            row.Tag=selected ? "Selected" : null;
            var icon=(TextBlock)((Grid)((DockPanel)row.Content).Children[0]).Children[0];
            icon.Foreground=ColorBrush(selected ? "Accent" : "DimIcon");
        }
        button.BringIntoView();
        return true;
    }

    private void LibraryMouseLeave(object sender, MouseEventArgs e)
    {
        if (!pendingOrder) return;
        Dispatcher.InvokeAsync(() =>
        {
            if (pendingOrder && !LibraryScroll.IsMouseOver && draggedNote == null) RefreshLibrary(false,true);
        });
    }

    private void RefreshLibrary(bool revealActive = true, bool keepSelection = false, bool orderOnly = false)
    {
        RefreshTabs();
        UpdateFolderToggle();
        var recent = new Dictionary<NoteFolder,DateTime>();
        foreach (var n in store.Notes.Where(n=>!n.Trashed))
            for (var f=n.Folder; f.Parent!=null; f=f.Parent)
                if (n.Stamp > recent.GetValueOrDefault(f)) recent[f]=n.Stamp;
        var folders=store.Folders.OrderByDescending(f=>recent.GetValueOrDefault(f))
            .ThenBy(f=>f.Name,StringComparer.CurrentCultureIgnoreCase).ToArray();
        var unfiled=store.Notes.Where(n=>!n.Trashed && n.Folder==store.Projects)
            .OrderByDescending(n=>n.Stamp).ToArray();
        var order=folders.Cast<object>().Concat(unfiled).ToArray();
        // Freeze the positions of existing rows, not their text or activity.
        // The latest sort is recomputed once the pointer leaves the tree.
        if (LibraryScroll.IsMouseOver && lastOrder!=null && Search.Text.Length==0 && !lastOrder.SequenceEqual(order))
        {
            var ranks=lastOrder.Select((item,index)=>(item,index)).ToDictionary(x=>x.item,x=>x.index);
            folders=folders.OrderBy(f=>ranks.GetValueOrDefault(f,int.MaxValue)).ToArray();
            unfiled=unfiled.OrderBy(n=>ranks.GetValueOrDefault(n,int.MaxValue)).ToArray();
            order=folders.Cast<object>().Concat(unfiled).ToArray();
            pendingOrder=true;
        }
        else if (!LibraryScroll.IsMouseOver) pendingOrder=false;
        if (orderOnly && Search.Text.Length==0 && lastOrder!=null && lastOrder.SequenceEqual(order)) return;
        lastOrder=order;
        var focus=keepSelection && Library.IsKeyboardFocusWithin ? (Keyboard.FocusedElement as Button)?.DataContext : null;
        if (!keepSelection) ClearSelection();
        Library.Guides.Clear();
        Library.Children.Clear();
        Library.InvalidateVisual();
        folderSignals.Clear();
        firstResult = null;
        activeLabel = null;
        var search = Search.Text.Trim();
        revealLibraryNote = revealActive;
        var notes = store.Notes.Where(n => !n.Trashed);
        if (search.Length > 0)
        {
            bool Matches(string text) => text.Contains(search, StringComparison.OrdinalIgnoreCase);
            foreach (var note in notes)
            {
                string body=PaneFor(note)?.SearchText ?? note.Body;
                int match=body.IndexOf(search,StringComparison.OrdinalIgnoreCase);
                if (match<0 && !Matches(note.Title) && !Matches(note.FileName) && !Matches(note.Folder.RelativePath)) continue;
                string preview=match<0 && Matches(note.FileName) && !Matches(note.Title)
                    ? note.FileName : SearchExcerpt(body,match,search);
                AddLibraryNote(note,0,true,preview);
            }
        }
        else
        {
            var children = folders.ToLookup(f => f.Parent);
            var contents = notes.ToLookup(n => n.Folder);
            void Populate(NoteFolder parent, int depth)
            {
                // A project's own notes sit beside its heading, before any
                // subfolders. Only the root has a separate Unfiled section.
                int first = Library.Children.Count;
                if (depth > 0)
                    foreach (var note in contents[parent]) AddLibraryNote(note,depth,false);
                foreach (var child in children[parent])
                {
                    bool empty = !children.Contains(child) && !contents.Contains(child);
                    AddFolderRow(child, depth, empty);
                    if (child.Expanded) Populate(child, depth + 1);
                }
                if (depth > 0)
                {
                    if (depth <= 5 && Library.Children.Count > first)
                        Library.Guides.Add((first, Library.Children.Count-1, 20.5 + Indent(depth-1)));
                    return;
                }
                bool limited = unfiled.Length > UnfiledLimit;
                if (children.Contains(parent) && unfiled.Length > 0) AddFolderDivider();
                else if (limited) AddUnfiledHeading();
                IEnumerable<Note> rows = unfiled;
                if (limited && !allUnfiled) rows=rows.Take(UnfiledLimit);
                foreach (var note in rows) AddLibraryNote(note, depth, false);
                if (limited)
                {
                    var more = new Button { Style = UiStyle("Action"), FontSize = 14,
                        Content = allUnfiled ? "Show less" : $"Show all  ·  {unfiled.Length-UnfiledLimit} more", Foreground = ColorBrush("Accent"),
                        HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(20,0,12,8) };
                    more.Click += (_, _) =>
                    {
                        double offset = LibraryScroll.VerticalOffset;
                        allUnfiled = !allUnfiled;
                        RefreshLibrary(false);
                        LibraryScroll.ScrollToVerticalOffset(offset);
                    };
                    Library.Children.Add(more);
                }
            }
            Populate(store.Projects, 0);
            PaintFolderActivity();
        }
        if (keepSelection && marked.Count > 0)
        {
            if (!browserSelection)
                marked.IntersectWith(NoteRows(false).Select(b => (Note)b.DataContext));
            PaintSelection();
        }
        if (focus is Note or NoteFolder) FocusRow(LibraryRows().FirstOrDefault(b=>b.DataContext==focus));
        if (Library.Children.Count == 0)
            Library.Children.Add(new TextBlock { Text = search.Length > 0 ? "No matches" : "No notes yet",
                Foreground = ColorBrush("Muted"), FontSize = 16, Margin = new Thickness(28, 8, 12, 0) });
    }

    private static double Indent(int depth) => Math.Min(5, depth) * 15;

    private void AddFolderDivider()
    {
        Library.Children.Add(new Border {
            Height = 1.34, Background = ColorBrush("SidebarRule"),
            Margin = new Thickness(22.79, 6, 26.8, 8)
        });
        AddUnfiledHeading();
    }

    private void AddUnfiledHeading() =>
        Library.Children.Add(new TextBlock { Text = "Unfiled notes", Style = UiStyle("SidebarHeading"),
            Margin = new Thickness(28.15, 2, 12, 6) });

    private bool revealLibraryNote;

    private static TextBlock LibraryName(string name,string? match=null) => new TextBlock
    {
        VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap,
        LineStackingStrategy = LineStackingStrategy.BlockLineHeight, LineHeight = 23,
        MaxHeight = 46, TextTrimming = TextTrimming.CharacterEllipsis
    }.SetLabel(name,match);

    private static string SearchExcerpt(string text,int match,string term)
    {
        // Keep results on one source line so the next task doesn't run into this one.
        int focus=match>=0 ? match : text.Length-text.AsSpan().TrimStart().Length;
        if (focus==text.Length) return "";
        int start=Math.Max(0,focus-20);
        int newline=text.AsSpan(start,focus-start).LastIndexOfAny('\r','\n');
        start+=newline+1;
        bool clipped=start>0 && text[start-1] is not ('\r' or '\n');
        if (clipped)
        {
            int space=text.AsSpan(start,focus-start).IndexOfAny(' ','\t');
            if (space>=0) start+=space+1;
            else if (char.IsLowSurrogate(text[start])) start--;
        }
        int end=Math.Min(text.Length,start+Math.Max(84,Math.Min(term.Length,160)+28));
        int stop=text.AsSpan(focus,end-focus).IndexOfAny('\r','\n');
        if (stop>=0) end=focus+stop;
        if (end<text.Length && char.IsHighSurrogate(text[end-1])) end--;
        var excerpt=text[start..end].Replace('\t',' ').Trim();
        var plain=System.Text.RegularExpressions.Regex.Replace(excerpt,
            @"^(?:#{1,6}|>|[-+*](?: +\[[ xX]\])?) +","").Replace("**","").Replace("~~","");
        if (plain.Length>0 && (match<0 || plain.Contains(term,StringComparison.OrdinalIgnoreCase))) excerpt=plain;
        return (clipped ? "…" : "") + excerpt + (stop<0 && end<text.Length ? "…" : "");
    }

    private void AddLibraryNote(Note note, int depth, bool search, string preview="")
    {
        firstResult ??= note;
        bool selected = note == current.Note;
        var term = search ? Search.Text.Trim() : null;
        var label = LibraryName(note.Title,term);
        label.Margin = new Thickness(0,-1,0,0);
        if (selected) activeLabel = label;
        var row = new DockPanel();
        var icon = new NoteIcon { Style = UiStyle("IconLabel"),
            Foreground = ColorBrush(selected ? "Accent" : "DimIcon") };
        row.Children.Add(ActivityIcon(icon, out _));
        var button = new Button { Style = UiStyle("SideButton"), Content = row,
            Height = double.NaN, MinHeight = 40, Padding = new Thickness(16.09,5,5,5),
            Margin = new Thickness(13.4 + Indent(depth),0,13.4,3),
            Tag = selected ? "Selected" : null, DataContext = note };
        if (note.Folder != store.Projects)
        {
            DelayPathTooltip(button);
            button.FontSize = 16;
            icon.Width = 26;
            icon.FontSize = 17.5;
        }
        icon.AddPage((Grid)icon.Parent);
        icon.ShowState(false,note.Favorite);
        if (search)
        {
            var captions = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            captions.Children.Add(label);
            void Caption(string text,bool body)
            {
                if (text.Length==0) return;
                var line=new TextBlock { FontWeight=FontWeights.Normal, FontSize=body ? 13.5 : 12.5,
                    Foreground=ColorBrush(body ? "Ink" : "Muted"), TextTrimming=TextTrimming.CharacterEllipsis,
                    TextWrapping=body ? TextWrapping.Wrap : TextWrapping.NoWrap, MaxHeight=body ? 36 : 18,
                    LineStackingStrategy=LineStackingStrategy.BlockLineHeight, LineHeight=18 };
                line.SetLabel(text,term);
                captions.Children.Add(line);
            }
            Caption(preview,true);
            Caption(note.Folder.RelativePath,false);
            row.Children.Add(captions);
            button.MinHeight = 53;
        }
        else row.Children.Add(label);
        AutomationProperties.SetName(button, note.Title);
        PaintActivity(button,note);
        AttachNoteMenu(button, note, false);
        Library.Children.Add(button);
        if (selected && !search && revealLibraryNote) button.Loaded += (_, _) => button.BringIntoView();
    }

    private void AddFolderRow(NoteFolder folder, int depth, bool empty)
    {
        var row = new DockPanel { Margin = new Thickness(-1) };
        var hitArea = (ControlTemplate)FindResource("RowHitArea");
        var target = new Border { Child = row, Style = UiStyle("RowFace"), CornerRadius = new CornerRadius(6),
            DataContext = folder, Margin = new Thickness(10 + Indent(depth), 0, 5, 4.6) };
        var options = new Button { Style = UiStyle("Tool"), Template = hitArea, Content = "\uE712", Width = 28, Height = 32,
            FontSize = 14, ToolTip = "Folder options", Foreground = ColorBrush("FolderOptions") };
        AutomationProperties.SetName(options, folder.Name + " options");
        DockPanel.SetDock(options, Dock.Right);
        row.Children.Add(options);
        var content = new DockPanel();
        content.Children.Add(new TextBlock { Style = UiStyle("IconLabel"), Text = folder.Expanded ? "\uE70D" : "\uE76C",
            Width = 16, FontSize = 10.5 });
        var icon = new TextBlock { Style = UiStyle("IconLabel"), Text = folder.Expanded ? "\uE838" : "\uE8B7",
            Width = 26, FontSize = 18, Foreground = ColorBrush("Accent") };
        content.Children.Add(ActivityIcon(icon, out var signal));
        var captions = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        captions.Children.Add(LibraryName(folder.Name));
        if (empty)
            captions.Children.Add(new TextBlock { Text = "Empty", FontSize = 13, FontWeight = FontWeights.Normal,
                Foreground = ColorBrush("Muted"), Margin = new Thickness(0,0,0,1) });
        content.Children.Add(captions);
        var button = new Button { Style = UiStyle("SideButton"), Template = hitArea, Content = content, ToolTip = folder.Breadcrumb,
            FontSize = 16.2, FontWeight = FontWeights.SemiBold, Padding = new Thickness(2, 4, 1, 4),
            Height = double.NaN, MinHeight = 42.9, Margin = new Thickness(0), Foreground = ColorBrush("Ink") };
        AutomationProperties.SetName(button, folder.Name);
        DelayPathTooltip(button);
        if (empty) AutomationProperties.SetItemStatus(button, "Empty");
        else folderSignals[folder] = (button,signal);
        button.DataContext = folder;
        AutomationProperties.SetHelpText(button, folder.Expanded ? "Collapse folder" : "Expand folder");
        row.Children.Add(button);
        void Toggle()
        {
            folder.Expanded = !folder.Expanded;
            Attempt(store.SaveSettings);
            RefreshLibrary();
            FocusFolder(folder);
        }
        button.Click += (_, _) => Toggle();
        void ShowMenu(PlacementMode mode)
        {
            var menu = FolderMenu(folder);
            menu.PlacementTarget = options;
            menu.Placement = mode;
            menu.IsOpen = true;
        }
        options.Click += (_, _) => ShowMenu(PlacementMode.Bottom);
        // Check the folder on demand so both menus reflect new drafts and
        // attachments without scanning the disk on every sidebar refresh.
        target.ContextMenu = MenuList();
        target.ContextMenuOpening += (_, _) => target.ContextMenu = FolderMenu(folder);
        EnableFolderDrop(target, folder);
        Library.Children.Add(target);
    }

    private void AskFolder(FolderAction action, NoteFolder folder, Note? note = null)
    {
        if (!SaveCurrent()) return;
        HideNotice();
        folderAction = action;
        bool template = action == FolderAction.Template;
        if (template) destinationTemplate = current.Template;
        dialogFolder = template ? null : folder;
        movingNote = note;
        bool picking = action is FolderAction.Move or FolderAction.Template;
        bool naming = action is FolderAction.Create or FolderAction.Rename;
        (FolderHeading.Text, FolderSubmit.Content) = action switch {
            FolderAction.Template => ("Choose where to save", "Start note"),
            FolderAction.Create => (folder == store.Projects ? "New folder" : "New subfolder",
                destinationTemplate != null ? "Create and use" : note == null ? "Create" : "Create and move"),
            FolderAction.Rename => ("Rename folder", "Rename"),
            FolderAction.Remove => ("Remove empty folder?", "Remove"),
            _ => ("Move note to folder", "Move")
        };
        FolderLocation.SetLabel(template ? destinationTemplate!.Name : action == FolderAction.Move ? note!.Title : folder.Breadcrumb);
        FolderLocation.ToolTip = FolderLocation.Text;
        FolderInputBorder.Visibility = naming ? Visibility.Visible : Visibility.Collapsed;
        FolderInput.Text = action == FolderAction.Rename ? folder.Name : "";
        FolderError.Visibility = Visibility.Collapsed;
        FolderSubmit.IsEnabled = !picking && (!naming || !string.IsNullOrWhiteSpace(FolderInput.Text));
        MoveList.Children.Clear();
        MakeDestination.Content = "New folder";
        MakeDestination.Visibility = Destinations.Visibility = picking ? Visibility.Visible : Visibility.Collapsed;
        FolderOverlay.Visibility = Visibility.Visible;
        if (picking)
        {
            Destinations.ScrollToTop();
            Button? selected = null;
            foreach (var candidate in store.Folders.OrderBy(f => f.RelativePath, StringComparer.CurrentCultureIgnoreCase)
                .Prepend(store.Projects))
            {
                var path = candidate == store.Projects ? "Unfiled notes" : candidate.Breadcrumb;
                var caption = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis }.SetLabel(path);
                var choice = new Button { Content = caption, Style = UiStyle("SideButton"), FontSize = 15,
                    ToolTip = path, Height = 37, Margin = new Thickness(0, 1, 5, 1), DataContext = candidate };
                AutomationProperties.SetName(choice, path);
                choice.Click += (_, _) =>
                {
                    if (selected != null) selected.Tag = null;
                    dialogFolder = candidate;
                    selected = choice;
                    choice.Tag = "Selected";
                    FolderSubmit.IsEnabled = template || candidate != note!.Folder;
                    MakeDestination.Content = candidate == store.Projects ? "New folder" : "New subfolder";
                };
                choice.MouseDoubleClick += (_, _) =>
                {
                    if (candidate == dialogFolder && FolderSubmit.IsEnabled)
                        SubmitFolder(FolderSubmit, new RoutedEventArgs());
                };
                MoveList.Children.Add(choice);
                if (!template && candidate == folder) { selected = choice; choice.Tag = "Selected"; }
            }
            (selected ?? (Button)MoveList.Children[0]).Focus();
            selected?.BringIntoView();
        }
        else if (naming) { FolderInput.Focus(); FolderInput.SelectAll(); }
        else FolderSubmit.Focus();
    }

    private void FolderNameChanged(object sender, TextChangedEventArgs e)
    {
        bool empty = string.IsNullOrWhiteSpace(FolderInput.Text);
        FolderHint.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        FolderSubmit.IsEnabled = !empty;
        FolderError.Visibility = Visibility.Collapsed;
    }

    private void CancelFolder(object sender, RoutedEventArgs e) => CloseFolderDialog();
    private void CreateDestination(object sender, RoutedEventArgs e) =>
        AskFolder(FolderAction.Create, dialogFolder ?? store.Projects, movingNote);

    private void CloseFolderDialog()
    {
        FolderOverlay.Visibility = Visibility.Collapsed;
        MoveList.Children.Clear();
        movingNote = null;
        dialogFolder = null;
        if (destinationTemplate != null) UseTemplate.Focus();
        else if (Active != null) FocusDocument();
        else Add.Focus();
        destinationTemplate = null;
    }

    private void SubmitFolder(object sender, RoutedEventArgs e)
    {
        if (dialogFolder is not { } folder) return;
        var note = movingNote;
        try
        {
            switch (folderAction)
            {
                case FolderAction.Create:
                    folder = store.CreateFolder(FolderInput.Text, folder);
                    break;
                case FolderAction.Rename:
                    store.RenameFolder(folder, FolderInput.Text);
                    break;
                case FolderAction.Remove:
                    store.RemoveEmptyFolder(folder);
                    folder = folder.Parent!;
                    break;
            }
        }
        catch (Exception ex)
        {
            FolderError.Text = ex.Message;
            FolderError.Visibility = Visibility.Visible;
            if (FolderInputBorder.IsVisible) { FolderInput.Focus(); FolderInput.SelectAll(); }
            return;
        }
        var template = destinationTemplate;
        CloseFolderDialog();
        if (template != null)
        {
            StartDraft(folder, template.Starter.ReplaceLineEndings("\n"));
            return;
        }
        if (note != null) { MoveNote(note, folder); return; }
        ExpandPath(folder);
        RefreshFolders();
        FocusFolder(folder);
    }

    private void RefreshFolders()
    {
        Search.Clear();
        RefreshBreadcrumb();
        RefreshLibrary();
        if (Active == null) RenderBrowser();
    }

    private void MoveNote(Note note, NoteFolder folder)
    {
        var previous = note.Folder;
        if (previous == folder || !SaveCurrent() || !Attempt(() => store.MoveTo(note, folder))) return;
        ExpandPath(folder);
        RefreshFolders();
        Notify("Moved to " + folder.Name, "Undo", () => MoveNote(note, previous));
    }

    // The drag object holds an internal identifier only. External drops never move files.
    private void EnableNoteDrag(FrameworkElement button, Func<Note?> getNote)
    {
        Point? origin = null;
        button.PreviewMouseLeftButtonDown += (_, e) => origin = e.GetPosition(this);
        button.PreviewMouseLeftButtonUp += (_, _) => origin = null;
        button.PreviewMouseMove += (_, e) =>
        {
            if (marked.Count > 0 || Keyboard.Modifiers != ModifierKeys.None || getNote() is not { } note) return;
            if (origin is not { } start || e.LeftButton != MouseButtonState.Pressed || !button.IsMouseCaptured) return;
            var delta = e.GetPosition(this) - start;
            if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            origin = null;
            button.ReleaseMouseCapture();
            draggedNote = note;
            DropLayer.Visibility = Visibility.Visible;
            // Register the hit surface before Windows starts its drag loop, including quick drops.
            DropLayer.UpdateLayout();
            try { DragDrop.DoDragDrop(button, new DataObject("ContextLeaf.NoteId", note.Id), DragDropEffects.Move | DragDropEffects.Link); }
            finally
            {
                draggedNote = null;
                ClearTabDrop();
                if (pendingOrder && !LibraryScroll.IsMouseOver) RefreshLibrary(false,true);
                DropLayer.Visibility = PreviewArea.Visibility = Visibility.Collapsed;
            }
        };
    }

    private void EnableFolderDrop(Border target, NoteFolder folder)
    {
        void ResetBackground()
        {
            if (target == ProjectsDrop) target.Background = Brushes.Transparent;
            else target.ClearValue(Border.BackgroundProperty);
        }
        target.AllowDrop = true;
        target.DragOver += (_, e) =>
        {
            bool accepted = draggedNote != null && draggedNote.Folder != folder;
            e.Effects = accepted ? DragDropEffects.Move : DragDropEffects.None;
            if (accepted) target.Background = ColorBrush("Active");
            else ResetBackground();
            e.Handled = true;
        };
        target.DragLeave += (_, _) => ResetBackground();
        target.Drop += (_, e) =>
        {
            ResetBackground();
            e.Handled = true;
            if (draggedNote != null) MoveNote(draggedNote, folder);
        };
    }
}
