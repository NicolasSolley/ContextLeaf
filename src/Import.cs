using System.IO;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace Notes;

public partial class MainWindow
{
    private bool importing;

    private async void ChooseMarkdown(NoteFolder folder)
    {
        if (importing) { Notify("An import is already in progress."); return; }
        var dialog = new OpenFileDialog
        {
            Title = $"Import Markdown into {(folder == store.Projects ? "Unfiled notes" : folder.Name)}",
            Filter = "Markdown files (*.md, *.markdown)|*.md;*.markdown",
            Multiselect = true, CheckFileExists = true, RestoreDirectory = true
        };
        if (dialog.ShowDialog(this) == true) await ImportNotes(dialog.FileNames,folder);
    }

    private void InitializeImport()
    {
        AllowDrop = true;
        PreviewDragEnter += HandleFileDrop;
        PreviewDragOver += HandleFileDrop;
        PreviewDrop += HandleFileDrop;
    }

    private async void HandleFileDrop(object sender, DragEventArgs e)
    {
        if (draggedNote != null) return;
        NoteFolder? folder = null;
        bool inPane = false;
        for (var v = e.OriginalSource as Visual; v != null; v = VisualTreeHelper.GetParent(v) as Visual)
        {
            if (v is NotePane pane) { folder = pane.Item?.Folder; inPane = true; break; }
            if (v == Sidebar) { folder = store.Projects; break; }
            if (v is FrameworkElement { DataContext: NoteFolder target }) { folder = target; break; }
            if (v is FrameworkElement { DataContext: Note { Trashed:false } note }) { folder = note.Folder; break; }
        }

        // Leave text editing to the keyboard and clipboard. Explorer drops only copy files.
        if (!e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            if (inPane) { e.Handled = true; e.Effects = DragDropEffects.None; }
            return;
        }
        e.Handled = true;
        e.Effects = DragDropEffects.None;
        if (importing || FolderOverlay.IsVisible || !e.AllowedEffects.HasFlag(DragDropEffects.Copy) ||
            e.Data.GetData(DataFormats.FileDrop) is not string[] files || !files.Any(NoteStore.IsMarkdownFile)) return;
        e.Effects = DragDropEffects.Copy;
        if (e.RoutedEvent == DragDrop.PreviewDropEvent)
            await ImportNotes(files,folder ?? Active?.Folder ?? store.Projects);
    }

    private async Task ImportNotes(string[] files, NoteFolder folder)
    {
        if (importing || !SaveCurrent()) return;
        importing = true;
        try
        {
            int added = 0, existing = 0;
            var skipped = new List<string>();
            Note? first = null;
            foreach (string file in files.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (!IsLoaded) return;
                try
                {
                    var note = await store.ImportMarkdown(file,folder);
                    if (store.IsLibraryMarkdown(file)) existing++;
                    else added++;
                    first ??= note;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
                {
                    skipped.Add($"{Path.GetFileName(file)} — {ex.Message}");
                }
            }
            if (!IsLoaded) return;
            if (first != null)
            {
                Search.Clear();
                ExpandPath(first.Folder);
                RefreshLibrary();
                Open(first);
                if (!Attempt(store.SaveSettings)) return;
            }
            string summary = added == 1 ? "Imported 1 note" : $"Imported {added} notes";
            if (existing > 0) summary += $" · {existing} already in library";
            if (skipped.Count > 0)
                Notify($"{summary} · {skipped.Count} skipped", "Details", () =>
                    MessageBox.Show(this,string.Join("\n\n",skipped),"Skipped files",MessageBoxButton.OK,MessageBoxImage.Information),true);
            else Notify(summary);
        }
        finally { importing = false; }
    }
}
