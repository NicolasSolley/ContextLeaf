using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace Notes;

public partial class MainWindow : Window
{
    private enum Section { Editor, All, Favorites, Templates, Trash, Settings, Details, Blank }
    private sealed record Place(Section Section, Note? Note = null, NoteTemplate? Template = null);
    private readonly NoteStore store;
    private readonly Stack<Place> back = new(), forward = new();
    private Place current = new(Section.All);
    private Note? Active => current.Section == Section.Editor ? current.Note : null;
    private readonly DispatcherTimer autosave = new() { Interval = TimeSpan.FromMilliseconds(450) };
    private readonly DispatcherTimer dismiss = new() { Interval = TimeSpan.FromSeconds(6) };
    private Action? noticeAction;
    private bool loading = true;
    private TextBlock? activeLabel;
    private Note? firstResult;

    private readonly Action<string> copyText;

    public MainWindow(NoteStore store, Action<string>? copyText = null)
    {
        this.store = store;
        Palette.Apply(store.LightMode);
        this.copyText = copyText ?? Clipboard.SetText;
        InitializeComponent();
        SearchEmoji.Attach(Search,Palette.TextField);
        FolderNameEmoji.Attach(FolderInput,Palette.TextField);
        WheelScroll.Install();
        InitializeWorkspace();
        InitializeTabs();
        InitializeImport();
        Width = Math.Min(1472, SystemParameters.WorkArea.Width * .95);
        Height = Math.Min(802, SystemParameters.WorkArea.Height * .95);
        ApplyZoom();
        autosave.Tick += (_, _) => SaveCurrent();
        dismiss.Tick += (_, _) => HideNotice();
        NoticeAction.Click += (_, _) => { var action = noticeAction; HideNotice(); action?.Invoke(); };
        SizeChanged += (_, _) => { FitMaximizedFrame(); FitSidebar(); RefreshBreadcrumb(); };
        LocationChanged += (_, _) => FitMaximizedFrame();
        SourceInitialized += (_, _) => ConfigureFrame(new WindowInteropHelper(this).Handle,store);
        Workspace.PreviewMouseWheel += (_, e) => {
            if (Keyboard.Modifiers == ModifierKeys.Control && Active != null)
            {
                ChangeZoom(Math.Sign(e.Delta) * 10);
                e.Handled = true;
            }
        };
        InstallMenus(Search);
        EnableFolderDrop(ProjectsDrop, store.Projects);
        var first = store.Notes.FirstOrDefault(n => !n.Trashed && n.Id == store.SelectedId);
        if (first != null)
        {
            back.Push(current);
            current = new Place(Section.Editor, first);
        }
        else if (store.OpenTabIds is { Count: 0 }) current = new Place(Section.Blank);
        RenderPage();
        StartWatching();
        Deactivated += (_, _) => { if (OpenPanes.Any(p => p.HasEdits)) SaveCurrent(); };
        Loaded += (_, _) =>
        {
            if (Active != null)
            {
                FocusDocument();
                focusedPane.PageScroll.ScrollToTop();
            }
        };
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    internal static void ConfigureFrame(IntPtr window, NoteStore preferences)
    {
        int darkMode = preferences.LightMode ? 0 : 1;
        int border = preferences.LightMode ? 0xD6C7BB : 0x68524B;
        int round = (int)preferences.Corners;
        _ = DwmSetWindowAttribute(window, 20, ref darkMode, sizeof(int));
        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000))
        {
            _ = DwmSetWindowAttribute(window, 33, ref round, sizeof(int));
            _ = DwmSetWindowAttribute(window, 34, ref border, sizeof(int));
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ScreenRect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo { public int Size; public ScreenRect Screen, Work; public uint Flags; }

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr window, uint flags);
    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr window, out ScreenRect rect);

    private void FitMaximizedFrame()
    {
        if (WindowState != WindowState.Maximized) return;
        // Windows can extend the resize border outside the visible monitor.
        // Inset only that overhang, using the actual taskbar and monitor DPI.
        var hwnd = new WindowInteropHelper(this).Handle;
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (!GetWindowRect(hwnd, out var rect) || !GetMonitorInfo(MonitorFromWindow(hwnd, 2), ref info)) return;
        var dpi = VisualTreeHelper.GetDpi(this);
        Frame.Margin = new Thickness(
            Math.Max(0, info.Work.Left - rect.Left) / dpi.DpiScaleX,
            Math.Max(0, info.Work.Top - rect.Top) / dpi.DpiScaleY,
            Math.Max(0, rect.Right - info.Work.Right) / dpi.DpiScaleX,
            Math.Max(0, rect.Bottom - info.Work.Bottom) / dpi.DpiScaleY);
    }

    private void UpdateCaption(object? sender, EventArgs e)
    {
        bool maximized = WindowState == WindowState.Maximized;
        Maximize.Content = maximized ? "\uE923" : "\uE922";
        Maximize.ToolTip = maximized ? "Restore down" : "Maximize";
        AutomationProperties.SetName(Maximize, (string)Maximize.ToolTip);
        if (maximized) FitMaximizedFrame();
        else Frame.Margin = new Thickness(0);
    }

    private void MaximizeClick(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    private void MinimizeClick(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void CloseClick(object sender, RoutedEventArgs e) => Close();
    private void AllClick(object sender, RoutedEventArgs e) => Navigate(new Place(Section.All));
    private void FavoritesClick(object sender, RoutedEventArgs e) => Navigate(new Place(Section.Favorites));
    private void SettingsClick(object sender, RoutedEventArgs e) => Navigate(new Place(Section.Settings));
    private void DetailsClick(object sender, RoutedEventArgs e)
    {
        if (Active is { } note) Navigate(new Place(Section.Details, note));
    }

    private bool Exists(Place destination) => destination.Note?.Trashed != true &&
        (destination.Note is not { IsNew:true } draft || tabs.Contains(draft));

    private void Travel(Stack<Place> source, Stack<Place> destination)
    {
        if (!SaveCurrent()) return;
        while (source.TryPop(out var next))
        {
            if (next == current || !Exists(next)) continue;
            destination.Push(current);
            current = next;
            RenderPage();
            return;
        }
    }

    private void Navigate(Place destination)
    {
        if (!SaveCurrent() || !Exists(destination)) return;
        ClearSelection();
        if (current != destination)
        {
            if (Exists(current)) back.Push(current);
            forward.Clear();
            bool switching = Active is {Trashed:false} from && tabs.Contains(from) &&
                destination.Section==Section.Editor && destination.Note is {IsNew:false} && Search.Text.Length==0;
            current = destination;
            RenderPage(switching);
        }
        else if (Active != null)
        {
            Search.Clear();
            FocusDocument();
        }
    }

    private void Open(Note note)
    {
        arrowPreview = null;
        Navigate(new Place(Section.Editor, note));
    }

    private void RenderPage(bool switching=false)
    {
        loading = true;
        ClearSelection();
        HideNotice();
        Search.Clear();
        SearchHint.Visibility = Visibility.Visible;
        ClearQuery.Visibility = Visibility.Collapsed;
        LibraryLabel.Text = "Projects";
        All.Tag = current.Section == Section.All ? "Selected" : null;
        Favorites.Tag = current.Section == Section.Favorites ? "Selected" : null;
        Templates.Tag = current.Section == Section.Templates ? "Selected" : null;
        Settings.Tag = current.Section is Section.Settings or Section.Trash ? "Selected" : null;
        EmptyWorkspace.Visibility = current.Section == Section.Blank ? Visibility.Visible : Visibility.Collapsed;
        TemplateSpace.Visibility = current.Section == Section.Templates ? Visibility.Visible : Visibility.Collapsed;
        BrowseScroll.Visibility = current.Section is Section.Editor or Section.Templates or Section.Blank
            ? Visibility.Collapsed : Visibility.Visible;
        PaneGrid.Visibility = Active == null ? Visibility.Collapsed : Visibility.Visible;
        RefreshBreadcrumb();
        if (Active is { } note)
        {
            ShowInWorkspace(note);
            bool changed = MarkVisibleUpdatesRead();
            if (!note.IsNew && store.SelectedId != note.Id)
            {
                store.SelectedId = note.Id;
                changed = true;
            }
            if (changed) Attempt(store.SaveSettings);
        }
        else if (current.Section == Section.Templates) ShowTemplates();
        else if (current.Section != Section.Blank) { RenderBrowser(); BrowseScroll.ScrollToTop(); }
        UpdateViewButtons();
        if (Active != null && IsLoaded) ExpandPath(Active.Folder);
        if(!switching || !SelectExistingRow()) RefreshLibrary();
        loading = false;
        if (Active != null && IsLoaded) FocusDocument();
    }

    private void RefreshBreadcrumb()
    {
        if (RootLink == null) return;
        double effectiveWidth = ActualWidth + (Sidebar.Visibility == Visibility.Visible ? 244 - SideWidth.Width.Value : 202);
        PositionTabs(effectiveWidth);
        var location = Active?.Folder ?? store.Projects;
        FolderPathLabel.SetLabel(location == store.Projects ? "" : location.Name);
        FolderPathLabel.MaxWidth = Math.Clamp(effectiveWidth * .35 - 190, 78, 173);
        RootLink.ToolTip = location == store.Projects ? null : location.Breadcrumb;
        Breadcrumb.Text = current.Section switch {
            Section.All => "All notes", Section.Favorites => "Favorites", Section.Settings => "Settings",
            Section.Templates => "Templates", Section.Details => "Note details", Section.Trash => "Trash", _ => Active?.DisplayTitle ?? ""
        };
        Title = Breadcrumb.Text.Length == 0 ? "ContextLeaf" : Breadcrumb.Text + " – ContextLeaf";
        ShowLatestStatus();
    }

    private void NewNote() => NewNoteIn(CurrentFolder);

    private void NewNoteIn(NoteFolder folder) => StartDraft(folder, "");

    private void StartDraft(NoteFolder folder, string body)
    {
        if (!SaveCurrent()) return;
        // An empty tab is just a place to type. No file exists until it has a name.
        var note = tabs.FirstOrDefault(n => n.NeedsTitle && n.Folder == folder && n.Body == body);
        if (note == null)
        {
            note = new Note { Folder=folder, Body=body, Markdown="# \n\n"+body };
            tabs.Add(note);
        }
        ExpandPath(folder);
        Open(note);
        // Let WPF finish removing the previous editor and closing the Projects menu
        // before assigning keyboard focus to the new title.
        Dispatcher.InvokeAsync(() =>
        {
            if (Active == note && note.NeedsTitle && !FolderOverlay.IsVisible) Rename();
        }, DispatcherPriority.Input);
    }

    private void Rename()
    {
        if (Active == null) return;
        if (sourceMode && !Source.Text.StartsWith("# ", StringComparison.Ordinal)) SetSourceMode(false);
        focusedPane.Rename();
    }

    public bool SaveCurrent()
    {
        autosave.Stop();
        bool changed = false;
        bool refreshLabels = false;
        NotePane? missingTitle = null;
        bool conflict = false;
        string? failure = null;
        foreach (var pane in OpenPanes)
        {
            if (pane.HasEdits && pane.Item?.NeedsTitle == true)
            {
                missingTitle ??= pane;
                continue;
            }
            try
            {
                try
                {
                    bool firstSave = pane.Item?.IsNew == true;
                    string? priorTitle = pane.Item?.SavedTitle;
                    if (pane.Save(store))
                    {
                        changed = true;
                        refreshLabels |= firstSave || priorTitle != pane.Item?.Title;
                        if (firstSave)
                        {
                            if (pane.Item == Active) UpdateViewButtons();
                            else if (Active is { IsNew:false } selected) store.SelectedId = selected.Id;
                        }
                        Signal(pane.Item!, Activity.Saved);
                    }
                }
                catch (NoteStore.ConcurrentEdit edit)
                {
                    if (!SaveConflictingDraft(pane,edit)) conflict = true;
                }
            }
            catch (Exception ex)
            {
                failure ??= "Couldn’t save " + pane.Item?.Title + ". " + ex.Message;
            }
        }
        if (changed) RefreshLibrary(false,true,orderOnly:!refreshLabels);
        if (failure != null)
        {
            if (OpenPanes.Any(p => p.HasEdits))
            {
                autosave.Interval = TimeSpan.FromSeconds(2);
                autosave.Start();
            }
            Notify(failure, "Retry", () => SaveCurrent(), true);
            return false;
        }
        autosave.Interval = TimeSpan.FromMilliseconds(450);
        if (conflict) return false;
        if (missingTitle != null)
        {
            Notify("Enter a title to save this note.", "Name note", missingTitle.Rename);
            return false;
        }
        if (changed && NoticeAction.Content is "Retry" or "Name note") HideNotice();
        return true;
    }

    private void BeforeClose(object? sender, CancelEventArgs e)
    {
        if (SaveCurrent() || !OpenPanes.Any(p => p.HasEdits)) return;
        e.Cancel = MessageBox.Show(this, "There are unsaved edits. Close ContextLeaf and discard them?",
            "ContextLeaf", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes;
    }

    private bool Attempt(Action work)
    {
        try { work(); return true; }
        catch (Exception ex) { Notify(ex.Message); return false; }
    }

    private void Notify(string message, string? label = null, Action? action = null, bool sticky = false)
    {
        dismiss.Stop();
        NoticeText.SetLabel(message);
        NoticeAction.Content = label ?? "Dismiss";
        noticeAction = action;
        Notice.Visibility = Visibility.Visible;
        if (!sticky) dismiss.Start();
    }

    private void HideNotice()
    {
        dismiss.Stop();
        Notice.Visibility = Visibility.Collapsed;
        noticeAction = null;
    }

    private void SetFavorite(Note note)
    {
        if (!SaveCurrent()) return;
        note.Favorite = !note.Favorite;
        if (!Attempt(store.SaveSettings)) { note.Favorite = !note.Favorite; return; }
        RefreshLibrary();
        if (Active == null) RenderBrowser();
        else Notify(note.Favorite ? "Added to Favorites" : "Removed from Favorites", "Undo", () => SetFavorite(note));
    }

    private void Restore(Note note)
    {
        if (!SaveCurrent() || !Attempt(() => store.Restore(note))) return;
        Open(note);
    }

    private void SearchChanged(object sender, TextChangedEventArgs e)
    {
        if (loading) return;
        bool filtering = Search.Text.Length > 0;
        SearchHint.Visibility = filtering ? Visibility.Collapsed : Visibility.Visible;
        ClearQuery.Visibility = filtering ? Visibility.Visible : Visibility.Collapsed;
        LibraryLabel.Text = filtering ? "Search results" : "Projects";
        RefreshLibrary();
        LibraryScroll.ScrollToTop();
    }

    private void SearchKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && firstResult != null)
        {
            Open(firstResult);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            Search.Clear();
            if (Active != null) FocusDocument(); else All.Focus();
            e.Handled = true;
        }
    }

    private void ClearSearch(object sender, RoutedEventArgs e)
    {
        Search.Clear();
        Search.Focus();
    }

    private Style UiStyle(string key) => (Style)FindResource(key);
    private Brush ColorBrush(string key) => (Brush)FindResource(key);

}
