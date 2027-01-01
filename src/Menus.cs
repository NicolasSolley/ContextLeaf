using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace Notes;

public partial class MainWindow
{
    private void TogglePanelClick(object sender, RoutedEventArgs e) => SetSidebar(!Sidebar.IsVisible);

    private void SetSidebar(bool visible)
    {
        if (!visible && Sidebar.IsKeyboardFocusWithin && Active != null) FocusDocument();
        Sidebar.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        FitSidebar();
        ToolbarInset.Width = new GridLength(visible ? 20 : 61);
        string label = visible ? "Hide sidebar" : "Show sidebar";
        TogglePanel.ToolTip = label + @" (Ctrl+\)";
        System.Windows.Automation.AutomationProperties.SetName(TogglePanel,label);
        RefreshBreadcrumb();
    }

    private void FitSidebar()
    {
        bool visible = Sidebar.Visibility == Visibility.Visible;
        double width = visible ? Math.Clamp(ActualWidth - 406,244,268) : 0;
        SideWidth.Width = new GridLength(width);
        TogglePanel.Margin = visible ? new Thickness(width-57,17,0,0) : new Thickness(14,14,0,0);
    }

    private void HandleShortcut(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var modifiers = Keyboard.Modifiers;
        if (FolderOverlay.Visibility == Visibility.Visible)
        {
            if (key == Key.Escape) { CloseFolderDialog(); e.Handled = true; }
            return;
        }
        if (Active!=null && focusedPane.ViewingPicture && (key==Key.Escape ||
            (key==Key.W && modifiers==ModifierKeys.Control)))
        {
            focusedPane.ClosePicture();
            FocusDocument();
            e.Handled=true;
            return;
        }
        if (TabShortcut(key, modifiers, e.IsRepeat)) { e.Handled = true; return; }
        if (Active is { IsNew:true } draft)
        {
            if (key == Key.Escape && modifiers == ModifierKeys.None && draft.NeedsTitle &&
                !focusedPane.HasEdits && PaneGrid.IsKeyboardFocusWithin)
            {
                CloseTabs([draft]);
                e.Handled = true;
                return;
            }
            bool needsFile = modifiers == ModifierKeys.Control && key is Key.S or Key.D ||
                modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && (key == Key.C || key == Key.Delete && marked.Count == 0);
            bool formatsBody = !sourceMode && (modifiers == ModifierKeys.Control && key is Key.D1 or Key.D0 or Key.Enter ||
                modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && key is Key.L or Key.D8);
            if (((needsFile || formatsBody) && draft.NeedsTitle) || (needsFile && !SaveCurrent()))
            {
                if (draft.NeedsTitle) { Notify("Enter a note title first."); Rename(); }
                e.Handled = true;
                return;
            }
        }
        if (key == Key.Delete && e.IsRepeat && modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
        {
            e.Handled = true;
            return;
        }
        if (SelectionShortcut(key, modifiers)) { e.Handled = true; return; }
        if (modifiers == ModifierKeys.None && NavigateRows(key, e.OriginalSource as FrameworkElement))
        {
            e.Handled = true;
            return;
        }
        if (modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && key == Key.N)
        {
            AskFolder(FolderAction.Create, CurrentFolder);
            e.Handled = true;
            return;
        }
        if (modifiers == ModifierKeys.None && key == Key.F2 &&
            Keyboard.FocusedElement is FrameworkElement { DataContext: NoteFolder focused })
        {
            AskFolder(FolderAction.Rename, focused);
            e.Handled = true;
            return;
        }
        if (modifiers == ModifierKeys.Alt)
        {
            if (key == Key.Left) Travel(back, forward);
            else if (key == Key.Right) Travel(forward, back);
            else return;
        }
        else if (modifiers == ModifierKeys.Control)
        {
            if (key == Key.N) NewNote();
            else if (key == Key.O && !e.IsRepeat) ChooseMarkdown(CurrentFolder);
            else if (key is Key.F or Key.K) { SetSidebar(true); Search.Focus(); Search.SelectAll(); }
            else if (key == Key.Oem5) SetSidebar(!Sidebar.IsVisible);
            else if (key == Key.OemComma) Navigate(new Place(Section.Settings));
            else if (key is Key.OemPlus or Key.Add) ChangeZoom(10);
            else if (key is Key.OemMinus or Key.Subtract) ChangeZoom(-10);
            else if (Active == null) return;
            else if (key == Key.E) SetSourceMode(!sourceMode);
            else if (key == Key.S) { if (SaveCurrent()) Notify("Saved"); }
            else if (key == Key.D) SetFavorite(Active);
            else if (sourceMode) return;
            else if (key == Key.D1) Editor.Format(ParagraphKind.Heading);
            else if (key == Key.D0) Editor.Format(ParagraphKind.Text);
            else if (key == Key.Enter) { Editor.Focus(); Editor.ToggleTask(); }
            else return;
        }
        else if (modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && Active != null)
        {
            if (key == Key.C) CopyNotePath(Active);
            else if (key == Key.L && !sourceMode) ToggleList(ParagraphKind.Task);
            else if (key == Key.D8 && !sourceMode) ToggleList(ParagraphKind.Bullet);
            else if (key == Key.Delete) TrashNote(Active);
            else return;
        }
        else if (modifiers == ModifierKeys.None && Active != null && key == Key.F2) Rename();
        else if (modifiers == ModifierKeys.None && key == Key.Escape && Notice.Visibility == Visibility.Visible)
            HideNotice();
        else if (modifiers == ModifierKeys.None && key == Key.Escape && current.Template != null && !Search.IsKeyboardFocused)
            ReturnToTemplates();
        else return;
        e.Handled = true;
    }

    private void ToggleList(ParagraphKind kind)
    {
        var currentKind = Editor.CurrentKind;
        bool same = kind == currentKind || (kind == ParagraphKind.Task && currentKind == ParagraphKind.Done);
        Editor.Format(same ? ParagraphKind.Text : kind);
    }

    private ContextMenu MenuList() => new() { Style = UiStyle("PopupList") };

    private void Item(ContextMenu menu, string icon, string text, Action action, string hint = "", bool enabled = true)
    {
        if (!enabled) return;
        var item = new MenuItem { Style = UiStyle("Option"), Header = text,
            Icon = new TextBlock { Text = icon, FontSize = 15, VerticalAlignment = VerticalAlignment.Center,
                FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets") },
            InputGestureText = hint };
        item.Click += (_, _) => action();
        menu.Items.Add(item);
    }

    private static void Rule(ContextMenu menu)
    {
        if (menu.Items.Count == 0 || menu.Items[menu.Items.Count-1] is Separator) return;
        menu.Items.Add(new Separator { Background = Palette.MenuBorder,
            Margin = new Thickness(6, 4, 6, 4), Height = 1, Style = null });
    }

    private void NoteOptions(ContextMenu menu, Note note)
    {
        Item(menu, note.Favorite ? "\uE735" : "\uE734", note.Favorite ? "Remove from Favorites" : "Add to Favorites",
            () => SetFavorite(note), "Ctrl+D");
        Item(menu, "\uE8AC", "Rename", () =>
        {
            if (note != Active) Open(note);
            if (note == Active) Rename();
        }, "F2");
        Item(menu, "\uE72D", "Share live…", () => Collaborate(note));
        Item(menu, "\uE8DE", "Move to folder…", () => AskFolder(FolderAction.Move, note.Folder, note));
        Item(menu, "\uE838", "Show in folder", () => Reveal(note));
        Item(menu, "\uE74D", "Move to Trash", () => TrashNote(note), "Ctrl+Shift+Delete");
    }

    private void FormatOptions(ContextMenu menu)
    {
        Item(menu, "\uE8D2", "Heading", () => Editor.Format(ParagraphKind.Heading), "Ctrl+1");
        Item(menu, "\uE8D3", "Body text", () => Editor.Format(ParagraphKind.Text), "Ctrl+0");
        Item(menu, "\uE73A", "Checklist", () => ToggleList(ParagraphKind.Task), "Ctrl+Shift+L");
        Item(menu, "\uE8FD", "Bulleted list", () => ToggleList(ParagraphKind.Bullet), "Ctrl+Shift+8");
        if (Editor.CurrentKind is ParagraphKind.Task or ParagraphKind.Done)
            Item(menu, "\uE73E", Editor.CurrentKind == ParagraphKind.Done ? "Mark incomplete" : "Mark complete",
                Editor.ToggleTask, "Ctrl+Enter");
    }

    private void InstallMenus(params TextBoxBase[] editors)
    {
        foreach (var editor in editors)
        {
            var menu = MenuList();
            editor.ContextMenu = menu;
            menu.Opened += (_, _) =>
            {
                menu.Items.Clear();
                if (editor == Editor && Editor.SpellCheck.IsEnabled && Editor.GetSpellingError(Editor.CaretPosition) is { } error)
                {
                    foreach (var suggestion in error.Suggestions.Take(3))
                        Item(menu, "\uE73E", suggestion, () => error.Correct(suggestion));
                    Item(menu, "\uE711", "Ignore all", error.IgnoreAll);
                    Rule(menu);
                }
                void ApplicationItem(string icon, string text, RoutedCommand command, string shortcut)
                {
                    Item(menu, icon, text, () => { editor.Focus(); command.Execute(null, editor); }, shortcut,
                        command.CanExecute(null, editor));
                }
                ApplicationItem("\uE7A7", "Undo", ApplicationCommands.Undo, "Ctrl+Z");
                ApplicationItem("\uE7A6", "Redo", ApplicationCommands.Redo, "Ctrl+Y");
                Rule(menu);
                ApplicationItem("\uE8C6", "Cut", ApplicationCommands.Cut, "Ctrl+X");
                ApplicationItem("\uE8C8", "Copy", ApplicationCommands.Copy, "Ctrl+C");
                ApplicationItem("\uE77F", "Paste", ApplicationCommands.Paste, "Ctrl+V");
                ApplicationItem("\uE8B3", "Select all", ApplicationCommands.SelectAll, "Ctrl+A");
                if (editor == Editor)
                {
                    Rule(menu);
                    ApplicationItem("\uE8DD", "Bold", EditingCommands.ToggleBold, "Ctrl+B");
                    ApplicationItem("\uE8DB", "Italic", EditingCommands.ToggleItalic, "Ctrl+I");
                    Rule(menu);
                    FormatOptions(menu);
                }
                if (menu.Items.Count > 0 && menu.Items[menu.Items.Count-1] is Separator)
                    menu.Items.RemoveAt(menu.Items.Count-1);
                if (menu.Items.Count == 0) menu.IsOpen = false;
            };
        }
    }
}
