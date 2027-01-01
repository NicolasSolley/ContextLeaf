using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Notes;

public partial class MainWindow
{
    private void RenderBrowser()
    {
        var focusedNote = BrowseItems.IsKeyboardFocusWithin ? (Keyboard.FocusedElement as Button)?.DataContext as Note : null;
        BrowseItems.Children.Clear();
        BrowserTitle.Text = Breadcrumb.Text;
        if (current.Section == Section.Settings)
        {
            RenderSettings();
            return;
        }
        if (current is { Section: Section.Details, Note: { } detail })
        {
            RenderDetails(detail);
            return;
        }
        bool trash = current.Section == Section.Trash;
        bool favorites = current.Section == Section.Favorites;
        bool all = current.Section == Section.All;
        var filtered = store.Notes.Where(n => n.Trashed == trash && (!favorites || n.Favorite));
        var notes = (all ? filtered.OrderByDescending(n => n.Stamp) : filtered).ToList();
        BrowserIntro.Text = notes.Count switch {
            0 when trash => "Trash is empty.",
            0 when favorites => "Use the star in a note’s menu to add it here.",
            0 => "Create a note to start writing.",
            1 => "1 note",
            _ when all => $"{notes.Count} notes  ·  Most recently edited first",
            _ => $"{notes.Count} notes"
        };
        if (notes.Count == 0 && !trash)
            BrowseItems.Children.Add(ActionButton(favorites ? "Browse all notes" : "New note",
                favorites ? () => Navigate(new Place(Section.All)) : NewNote));

        foreach (var note in notes)
        {
            var row = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
            var action = ActionButton(trash ? "Restore" : note.Favorite ? "\uE735" : "\uE734",
                trash ? () => Restore(note) : () => SetFavorite(note));
            action.VerticalAlignment = VerticalAlignment.Center;
            action.Margin = new Thickness(12, 0, 0, 0);
            if (!trash)
            {
                action.FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
                action.FontSize = 20;
                action.ToolTip = note.Favorite ? "Remove from Favorites" : "Add to Favorites";
                AutomationProperties.SetName(action, (string)action.ToolTip);
                action.Background = Brushes.Transparent;
            }
            DockPanel.SetDock(action, Dock.Right);
            row.Children.Add(action);
            var content = new StackPanel { Margin = new Thickness(0, 4, 0, 6) };
            content.Children.Add(new TextBlock { Foreground = ColorBrush("TitleInk"),
                FontSize = 21, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis }.SetLabel(note.Title));
            var length = Math.Min(note.Body.Length,384);
            if (length>0 && char.IsHighSurrogate(note.Body[length-1])) length--;
            var summary = note.Body[..length].ReplaceLineEndings(" ").TrimStart('#', ' ', '-');
            var preview = (note.Folder == store.Projects ? "" : note.Folder.Breadcrumb + "     ") +
                    (all ? note.Modified.ToString("MMM d, yyyy") + "  " + note.Modified.ToString("t") : note.Created.ToString("MMM d, yyyy")) +
                    (summary.Length > 0 ? "     " + summary : "");
            content.Children.Add(new TextBlock {
                FontSize = 16, Foreground = ColorBrush("Muted"), Margin = new Thickness(0, 5, 0, 0),
                TextTrimming = TextTrimming.CharacterEllipsis }.SetLabel(preview));
            if (trash) row.Children.Add(content);
            else
            {
                var open = new Button { Content = content, Style = UiStyle("Action"),
                    HorizontalContentAlignment = HorizontalAlignment.Stretch };
                open.DataContext = note;
                AutomationProperties.SetName(open, note.Title);
                AttachNoteMenu(open, note, true);
                row.Children.Add(open);
            }
            BrowseItems.Children.Add(row);
        }
        if (focusedNote != null) FocusRow(NoteRows(true).FirstOrDefault(b => b.DataContext == focusedNote));
    }

    private Button ActionButton(string label, Action action)
    {
        var button = new Button { Content = label, Style = UiStyle("Action"),
            HorizontalAlignment = HorizontalAlignment.Left, Background = ColorBrush("Active"),
            Foreground = ColorBrush("SelectedInk"), Padding = new Thickness(13, 8, 13, 8) };
        button.Click += (_, _) => action();
        return button;
    }

    private void AddHeading(string text) =>
        BrowseItems.Children.Add(new TextBlock { Style = UiStyle("SectionHeading"), Text = text });

    private void AddSetting(string label, UIElement right)
    {
        var row = new DockPanel { Margin = new Thickness(1, 5, 0, 8) };
        DockPanel.SetDock(right, Dock.Right);
        row.Children.Add(right);
        row.Children.Add(new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) });
        BrowseItems.Children.Add(row);
    }

    private void AddValue(string label, string value) =>
        AddSetting(label, new TextBlock { Foreground = ColorBrush("Muted"),
            VerticalAlignment = VerticalAlignment.Center }.SetLabel(value));

    private void RenderDetails(Note note)
    {
        BrowserIntro.SetLabel(note.Title);
        var text = sourceMode ? note.Body : Editor.PlainText;
        int words = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
        AddValue("Created", note.Created.ToString("g"));
        AddValue("Last edited", note.Modified.ToString("g"));
        if(note.LastEditor!=null) AddValue("Last edit by", note.LastEditor);
        AddValue("Words", words.ToString("N0"));
        AddValue("Characters", text.Length.ToString("N0"));
        AddHeading("Markdown file");
        BrowseItems.Children.Add(new TextBlock { Foreground = ColorBrush("Muted"),
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(1, 4, 0, 16) }.SetLabel(store.PathFor(note)));
        var actions = new WrapPanel();
        actions.Children.Add(ActionButton("Back to note", () => Open(note)));
        var copy = ActionButton("Copy path", () => CopyNotePath(note));
        copy.Margin = new Thickness(10, 0, 10, 0);
        actions.Children.Add(copy);
        actions.Children.Add(ActionButton("Show in folder", () => Reveal(note)));
        BrowseItems.Children.Add(actions);
    }

    private void CopyPathClick(object sender, RoutedEventArgs e)
    {
        if (Active is { } note) CopyNotePath(note);
    }

    private async void CopyNotePath(Note note)
    {
        // Saving an edited title can rename the file. Resolve the path afterwards.
        if (!SaveCurrent() || note.Trashed) return;
        var path = store.PathFor(note);
        if (!File.Exists(path)) { Notify("This note’s file is no longer available."); return; }
        if (!Attempt(() => copyText(path))) return;
        if (Active != note) { Notify("File path copied"); return; }
        CopyGlyph.Text = "\uE73E";
        CopyGlyph.Foreground = ColorBrush("FileChanged");
        AutomationProperties.SetItemStatus(CopyPath, "File path copied");
        await Task.Delay(1500);
        CopyGlyph.Text = "\uE8C8";
        CopyGlyph.ClearValue(TextBlock.ForegroundProperty);
        AutomationProperties.SetItemStatus(CopyPath, "");
    }

    private void Reveal(Note? note = null)
    {
        if (!SaveCurrent()) return;
        Attempt(() =>
        {
            if (note == null) Process.Start(new ProcessStartInfo(store.Root) { UseShellExecute = true });
            else Process.Start(new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(
                Environment.SpecialFolder.Windows), "explorer.exe"), "/select,\"" + store.PathFor(note) + "\"")
                { UseShellExecute = true });
        });
    }

    private void AddChoice<T>(string label, T selected, Action<T> apply, params (string Name, T Value)[] choices)
    {
        var group = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var (name, value) in choices)
        {
            var button = new Button { Content = name, Style = UiStyle("Action"), Padding = new Thickness(10,6,10,6),
                FontSize = 15, Margin = new Thickness(2,0,0,0), Tag = value };
            AutomationProperties.SetName(button, label + " " + name);
            button.Click += (_, _) =>
            {
                if (Equals(selected, value)) return;
                apply(value);
                selected = value;
                PaintSelection();
                ConfigureFrame(new System.Windows.Interop.WindowInteropHelper(this).Handle, store);
                Attempt(store.SaveSettings);
            };
            group.Children.Add(button);
        }
        void PaintSelection()
        {
            foreach (Button button in group.Children)
            {
                bool active = Equals(button.Tag, selected);
                button.Background = active ? Palette.Active : Brushes.Transparent;
                button.Foreground = active ? Palette.SelectedInk : Palette.Muted;
                AutomationProperties.SetItemStatus(button, active ? "Selected" : "");
            }
        }
        PaintSelection();
        AddSetting(label, group);
    }

    private void RenderSettings()
    {
        BrowserIntro.Text = "Appearance, editor and local files";
        AddChoice("Theme", store.LightMode, light =>
        {
            store.LightMode = light;
            Palette.Apply(light);
        }, ("Dark", false), ("Light", true));
        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000))
            AddChoice("Window corners", store.Corners, corners => store.Corners = corners,
                ("Square", WindowCorners.Square), ("Slight", WindowCorners.Slight), ("Round", WindowCorners.Round));
        var zoomControls = new StackPanel { Orientation = Orientation.Horizontal };
        var less = ActionButton("−", () => ChangeZoom(-10));
        AutomationProperties.SetName(less, "Zoom out");
        var reset = ActionButton(store.ZoomPercent + "%", () => ChangeZoom(100 - store.ZoomPercent));
        reset.Margin = new Thickness(5, 0, 5, 0);
        reset.ToolTip = "Reset to 100%";
        var more = ActionButton("+", () => ChangeZoom(10));
        AutomationProperties.SetName(more, "Zoom in");
        if (store.ZoomPercent > 50) zoomControls.Children.Add(less);
        zoomControls.Children.Add(reset);
        if (store.ZoomPercent < 200) zoomControls.Children.Add(more);
        AddSetting("Note zoom", zoomControls);
        AddSetting("Check spelling", ActionButton(store.SpellCheck ? "On" : "Off", () =>
        {
            if (!Attempt(() =>
            {
                foreach (var pane in OpenPanes) pane.Editor.SpellCheck.IsEnabled = !store.SpellCheck;
                store.SpellCheck = Editor.SpellCheck.IsEnabled;
                store.SaveSettings();
            })) return;
            RenderBrowser();
        }));
        AddHeading("Library");
        AddSetting("Deleted notes", ActionButton($"View Trash ({store.Notes.Count(n => n.Trashed)})",
            () => Navigate(new Place(Section.Trash))));
        AddSetting("Local Markdown files", ActionButton("Open folder", () => Reveal()));
        BrowseItems.Children.Add(new TextBlock { Text = store.Root, TextWrapping = TextWrapping.Wrap,
            Foreground = ColorBrush("Muted"), FontSize = 15, Margin = new Thickness(0, 2, 0, 0) });
        AddHeading("Keyboard shortcuts");
        AddValue("New note", "Ctrl+N");
        AddValue("New folder", "Ctrl+Shift+N");
        AddValue("Search notes", "Ctrl+F");
        AddValue("Rename note", "F2");
        AddValue("Add or remove favorite", "Ctrl+D");
        AddValue("Select notes", "Ctrl+click or Shift+click");
        AddValue("Move selected notes to Trash", "Delete");
        AddValue("Move current note to Trash", "Ctrl+Shift+Delete");
        AddValue("Heading or body", "Ctrl+1 or Ctrl+0");
        AddValue("Checklist or bullets", "Ctrl+Shift+L or Ctrl+Shift+8");
        AddValue("Check off an item", "Ctrl+Enter");
        AddValue("Formatted note or Markdown", "Ctrl+E");
        AddValue("Bold or italic", "Ctrl+B or Ctrl+I");
        AddValue("Next or previous tab", "Ctrl+Tab or Ctrl+Shift+Tab");
        AddValue("Close tab or close all", "Ctrl+W or Ctrl+Shift+W");
        AddValue("Reopen closed tab", "Ctrl+Shift+T");
        AddValue("Back or forward", "Alt+Left or Alt+Right");
        AddValue("Zoom in or out", "Ctrl+Plus or Ctrl+Minus");
        AddValue("Settings", "Ctrl+,");
    }

    private void ZoomOutClick(object sender, RoutedEventArgs e) => ChangeZoom(-10);
    private void ZoomInClick(object sender, RoutedEventArgs e) => ChangeZoom(10);
    private void ResetZoomClick(object sender, RoutedEventArgs e) => ChangeZoom(100 - store.ZoomPercent);

    private void UpdateZoomBar()
    {
        bool show = Active != null && !focusedPane.ViewingPicture;
        ZoomBar.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        ZoomBar.Background = !sourceMode && layout == PaneLayout.Single ? Palette.Paper : Palette.EmptyPane;
        Notice.Margin = new Thickness(16,0,16,show ? 52 : 20);
    }

    private void ApplyZoom()
    {
        int percent = store.ZoomPercent;
        ZoomPercent.Content = percent + "%";
        AutomationProperties.SetName(ZoomPercent, $"Note zoom {percent}%. Reset to 100%");
        ZoomOut.IsEnabled = percent > 50;
        ZoomIn.IsEnabled = percent < 200;
        foreach (var pane in OpenPanes) pane.SetZoom(percent / 100d);
    }

    private void ChangeZoom(int delta)
    {
        int percent = Math.Clamp(store.ZoomPercent + delta, 50, 200);
        if (store.ZoomPercent == percent) return;
        store.ZoomPercent = percent;
        ApplyZoom();
        Attempt(store.SaveSettings);
        if (current.Section == Section.Settings) RenderBrowser();
    }
}
