using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Notes;

public partial class MainWindow
{
    private enum Activity { Editing, Saved, External, Merged }
    private record Pulse(Activity Kind, long Until);
    private readonly Dictionary<Note,Pulse> activity = new();
    private readonly Dictionary<NoteFolder,(Button Row,Ellipse Dot)> folderSignals = new();
    private Note? statusNote;
    private sealed record Pending(long First, long Last, string? Previous, int Tries);
    private readonly Dictionary<string,Pending> pending = new(StringComparer.OrdinalIgnoreCase);
    private readonly DispatcherTimer liveClock = new() { Interval = TimeSpan.FromMilliseconds(120) };
    private FileSystemWatcher? watcher;
    private bool reading, ended;
    private long nextPoll;

    private void StartWatching()
    {
        Closed += (_,_) =>
        {
            ended = true;
            liveClock.Stop();
            autosave.Stop();
            dismiss.Stop();
            watcher?.Dispose();
        };
        liveClock.Tick += ReadUpdates;
        liveClock.Start();
        try
        {
            watcher = new FileSystemWatcher(store.Root,"*.md")
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size
            };
            watcher.Changed += (_,e) => ScheduleRead(e.FullPath);
            watcher.Created += (_,e) => ScheduleRead(e.FullPath);
            watcher.Renamed += (_,e) => ScheduleRead(e.FullPath,e.OldFullPath);
            watcher.Error += (_,_) => Dispatcher.InvokeAsync(() =>
            {
                foreach (var note in store.Notes.Where(n => !n.Trashed)) ScheduleRead(store.PathFor(note));
            });
            watcher.EnableRaisingEvents = true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            Notify("Live updates are limited to open notes. " + ex.Message);
        }
    }

    private void ScheduleRead(string path, string? previous = null, int tries = 0)
    {
        if (!store.IsLibraryMarkdown(path)) return;
        long now = Environment.TickCount64;
        lock (pending)
        {
            pending.TryGetValue(path,out var last);
            pending[path] = new Pending(last?.First ?? now,now,previous ?? last?.Previous,tries);
        }
    }

    private bool IsReading(NotePane? pane) => IsActive && WindowState!=WindowState.Minimized &&
        pane?.PageScroll.IsVisible==true;

    // A cached tab, a picture covering a note or a minimized window isn't a view.
    // Recheck on the live tick too, for restored windows and split views.
    private bool MarkVisibleUpdatesRead()
    {
        bool changed=false;
        foreach (var pane in slots)
        {
            if (pane?.Item is not { UnreadLines:not null, Trashed:false } note || !IsReading(pane)) continue;
            note.UnreadLines=null;
            PaintActivity(note);
            changed=true;
        }
        if (changed) PaintFolderActivity();
        return changed;
    }

    private async void ReadUpdates(object? sender, EventArgs e)
    {
        if (MarkVisibleUpdatesRead()) Attempt(store.SaveSettings);
        long now = Environment.TickCount64;
        foreach (var note in activity.Where(p => p.Value.Until <= now || p.Key.Trashed).Select(p => p.Key).ToArray())
        {
            activity.Remove(note);
            PaintActivity(note);
        }
        ShowLatestStatus();
        if (ended || reading || draggedNote != null) return;
        reading = true;
        try
        {
            // Also catch writes missed during a watcher overflow or a monitor sleep.
            if (now >= nextPoll)
            {
                nextPoll = now + 2200;
                foreach (var pane in OpenPanes)
                    if (pane.Item is { Trashed:false, IsNew:false } n)
                    {
                        var path = store.PathFor(n);
                        if (File.Exists(path) && File.GetLastWriteTimeUtc(path) != n.Stamp) ScheduleRead(path);
                    }
            }
            KeyValuePair<string,Pending>[] batch;
            lock (pending)
            {
                batch = pending.Where(p => now-p.Value.Last >= 110 || now-p.Value.First >= 350).Take(32).ToArray();
                foreach (var p in batch) pending.Remove(p.Key);
            }
            foreach (var (path,request) in batch)
            {
                if (ended) return;
                try { await ReadUpdate(path,request.Previous); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.DecoderFallbackException)
                {
                    if (request.Tries < 5) ScheduleRead(path,request.Previous,request.Tries+1);
                    else if (File.Exists(path) && store.FindFile(path) == Active)
                        Notify("Cannot load the external edit. " + ex.Message);
                }
            }
        }
        catch (Exception ex) { if (!ended) Notify("Couldn’t refresh a note. " + ex.Message); }
        finally { reading = false; }
    }

    private async Task ReadUpdate(string path,string? previous)
    {
        if (!File.Exists(path)) return;
        var known = store.FindFile(path);
        bool renamed = false;
        if (known == null && previous != null && !File.Exists(previous))
        {
            known = store.FindFile(previous);
            renamed = known != null;
        }
        string? version = known?.Markdown;
        var disk = await Task.Run(() => store.ReadDisk(path));
        if (ended) return;
        if (draggedNote != null || known?.Markdown != version ||
            store.FindFile(renamed ? previous! : path) != known || File.GetLastWriteTimeUtc(path) != disk.Stamp)
        {
            ScheduleRead(path,previous);
            return;
        }
        if (known != null && !renamed && disk.Markdown == known.Markdown)
        {
            known.Stamp = disk.Stamp;
            known.Modified = disk.Stamp.ToLocalTime();
            return;
        }
        // Hidden tabs keep their editor and selection even while another note
        // is visible. Apply the same caret mapping when those files change.
        var pane = known == null ? null : tabEditors.GetValueOrDefault(known);
        if (pane?.HasEdits == true)
        {
            // The same collision path handles either order of watcher and autosave ticks.
            if (renamed) store.Retarget(known!,path);
            SaveCurrent();
            return;
        }
        bool relist = known == null || renamed || Search.Text.Length != 0;
        string? oldTitle = known?.Title;
        var note = store.ApplyDisk(disk,known,unread:!IsReading(pane));
        pane?.RefreshFromDisk();
        Attempt(store.SaveSettings);
        RefreshLibrary(false,true,orderOnly:!relist && oldTitle==note.Title);
        if (note == Active) RefreshBreadcrumb();
        if (Active == null && current.Section is Section.All or Section.Favorites or Section.Details)
        {
            RenderBrowser();
            if (marked.Count > 0) PaintSelection();
        }
        Signal(note,Activity.External);
    }

    private bool SaveConflictingDraft(NotePane pane, NoteStore.ConcurrentEdit edit)
    {
        var original = pane.Item!;
        if (TextMerge.TryMerge(original.Markdown,edit.Draft,edit.Disk.Markdown,out string merged))
        {
            store.CommitMerge(original,edit.Disk,merged,unreadFrom:IsReading(pane) ? null : edit.Draft);
            pane.AcceptMerge();
            RefreshBreadcrumb();
            RefreshLibrary(false,true);
            Signal(original,Activity.Merged);
            return true;
        }
        var draft = store.KeepBoth(original,edit);
        pane.ContinueDraft(draft);
        if (Active == original) current = new Place(Section.Editor,draft);
        Attempt(store.SaveSettings);
        RefreshLibrary(false,true);
        RefreshBreadcrumb();
        Signal(original,Activity.External);
        Notify("Edits overlap. Your copy is in Local drafts.", "Compare", () =>
        {
            if (original.Trashed || draft.Trashed || !SaveCurrent()) return;
            Open(draft);
            if (PaneFor(original) != null) return;
            int slot = Array.IndexOf(slots,null);
            if (layout == PaneLayout.Single) PutNote(original,PaneLayout.Columns,1);
            else PutNote(original,PaneLayout.Four,slot >= 0 ? slot : Array.IndexOf(slots,focusedPane) ^ 1);
        }, true);
        return false;
    }

    private void Signal(Note note, Activity kind)
    {
        int duration = kind switch { Activity.Saved => 2050, Activity.Editing => 3500, _ => 8000 };
        activity[note] = new Pulse(kind,Environment.TickCount64 + duration);
        PaintActivity(note);
        if (note.UnreadLines!=null && note.Folder!=store.Projects) PaintFolderActivity();
        ShowLatestStatus();
    }

    private static string StatusText(Activity kind) => kind switch
    {
        Activity.Editing => "Saving…", Activity.Saved => "Saved", Activity.Merged => "Edits merged",
        _ => "Updated externally"
    };

    private Grid ActivityIcon(TextBlock icon, out Ellipse dot)
    {
        var marker = new Grid();
        marker.Children.Add(icon);
        dot = new Ellipse { Width=10, Height=10, Stroke=ColorBrush("PaneHeader"), Fill=ColorBrush("FileChanged"),
            StrokeThickness=1.5, HorizontalAlignment=HorizontalAlignment.Left, VerticalAlignment=VerticalAlignment.Center,
            Margin=new Thickness(13,-15,0,0), IsHitTestVisible=false, Visibility=Visibility.Collapsed };
        marker.Children.Add(dot);
        return marker;
    }

    private void PaintFolderActivity()
    {
        if (folderSignals.Count==0) return;
        // Include unread descendants of collapsed folders.
        var updated = new HashSet<NoteFolder>();
        foreach (var note in store.Notes)
        {
            if (note.Trashed || note.UnreadLines==null) continue;
            for (var parent=note.Folder; parent.Parent!=null; parent=parent.Parent)
                if (!updated.Add(parent)) break;
        }
        foreach (var (folder,indicator) in folderSignals)
        {
            bool lit=updated.Contains(folder);
            if (lit==(indicator.Dot.Visibility==Visibility.Visible)) continue;
            indicator.Dot.Visibility=lit ? Visibility.Visible : Visibility.Collapsed;
            AutomationProperties.SetItemStatus(indicator.Row,lit ? "Contains unread updates" : "");
        }
    }

    private void PaintActivity(Note note)
    {
        var row = NoteRows(false).FirstOrDefault(b => b.DataContext == note);
        if (row != null) PaintActivity(row,note);
    }

    private void PaintActivity(Button button,Note note)
    {
        var dot = (Ellipse)((Grid)((DockPanel)button.Content).Children[0]).Children[1];
        bool unread = note.UnreadLines!=null && !note.Trashed;
        string title = note.Folder == store.Projects ? note.Title : note.Folder.Breadcrumb + "  ›  " + note.Title;
        button.ToolTip = unread ? title + "\nUnread update" : title;
        bool local = activity.TryGetValue(note,out var pulse) && pulse.Kind is Activity.Editing or Activity.Saved;
        bool selected = marked.Contains(note);
        bool show = unread || (local && !selected);
        dot.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (show) dot.Fill = ColorBrush(unread ? "FileChanged" : "Accent");
        AutomationProperties.SetItemStatus(button,unread ? (selected ? "Selected, unread update" : "Unread update") :
            selected ? "Selected" : local ? StatusText(pulse!.Kind) : "");
    }

    private void ShowLatestStatus()
    {
        statusNote = activity.Count == 0 ? null : activity.MaxBy(x => x.Value.Until).Key;
        if (statusNote == null || ActualWidth + (Sidebar.Visibility == Visibility.Visible ? 244 - SideWidth.Width.Value : 202) < 870)
        {
            LiveStatus.Visibility = Visibility.Collapsed;
            return;
        }
        var kind = activity[statusNote].Kind;
        var message = StatusText(kind);
        bool external = kind is Activity.External or Activity.Merged;
        string label = statusNote == Active ? message : (external ? "Updated · " : message + " · ") + statusNote.Title;
        if (LiveStatus.Visibility == Visibility.Visible && StatusLabel.Text == label &&
            LiveStatus.ToolTip as string == message + " — " + statusNote.Title) return;
        StatusDot.Fill = ColorBrush(external ? "FileChanged" : "Accent");
        StatusLabel.Foreground = ColorBrush(external ? "FileChanged" : "Muted");
        StatusLabel.SetLabel(label);
        LiveStatus.ToolTip = message + " — " + statusNote.Title;
        AutomationProperties.SetName(LiveStatus,(string)LiveStatus.ToolTip);
        LiveStatus.Visibility = Visibility.Visible;
    }

    private void ShowActivity(object sender,RoutedEventArgs e)
    {
        if (statusNote is {Trashed:false} note) Open(note);
    }
}
