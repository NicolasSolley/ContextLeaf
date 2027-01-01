using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace Notes;

public partial class MainWindow
{
    private NoteTemplate? loadedTemplate;
    private NoteFolder? templateFolder;

    private void TemplatesClick(object sender, RoutedEventArgs e)
    {
        if (current.Template != null) { ReturnToTemplates(); return; }
        if (current.Section != Section.Templates) templateFolder = Active?.Folder;
        Navigate(new Place(Section.Templates));
    }

    private void ReturnToTemplates()
    {
        if (back.TryPeek(out var last) && last is { Section: Section.Templates, Template: null })
            Travel(back, forward);
        else Navigate(new Place(Section.Templates));
    }

    private void FitTemplateCards(object sender, SizeChangedEventArgs e) =>
        TemplateCards.Columns = e.NewSize.Width >= 840 ? 3 : e.NewSize.Width >= 554 ? 2 : 1;

    private void ShowTemplates()
    {
        if (TemplateCards.Children.Count == 0)
        {
            foreach (var template in NoteTemplate.Catalog())
            {
                var card = new Button { Content = template, Style = UiStyle("TemplateCard") };
                card.Click += (_, _) => Navigate(new Place(Section.Templates, Template: template));
                TemplateCards.Children.Add(card);
            }
            ExampleEmoji.Attach(Example,Palette.Paper);
            PromptEmoji.Attach(PromptText,Palette.Paper);
            Example.AttachMargin(ExampleMarks);
        }

        GalleryScroll.Visibility = current.Template == null ? Visibility.Visible : Visibility.Collapsed;
        TemplateDetail.Visibility = current.Template == null ? Visibility.Collapsed : Visibility.Visible;
        if (current.Template == null)
        {
            CopyAgentPrompt.ToolTip = "Copy project instructions with the notes folder path\n" +
                (templateFolder == null ? store.Root : System.IO.Path.Combine(store.Root,templateFolder.RelativePath));
            if (loadedTemplate != null)
                TemplateCards.Children.OfType<Button>().FirstOrDefault(b => ReferenceEquals(b.Content, loadedTemplate))?.Focus();
            return;
        }

        if (current.Template != loadedTemplate)
        {
            loadedTemplate = current.Template;
            PromptText.Text = loadedTemplate.Prompt;
            Example.LoadMarkdown(loadedTemplate.Example);
            if (Example.Document.Blocks.FirstBlock is { } title)
            {
                title.FontSize = 26;
                title.LineHeight = 34;
            }
            AutomationProperties.SetName(Example, loadedTemplate.Name + " preview");
        }
        ShowTemplate(false);
        BackToTemplates.Focus();
    }

    private void ShowTemplate(bool prompt)
    {
        TemplateDocument.Visibility = UseTemplate.Visibility = prompt ? Visibility.Collapsed : Visibility.Visible;
        PromptText.Visibility = CopyPrompt.Visibility = prompt ? Visibility.Visible : Visibility.Collapsed;
        foreach (var button in new[] { TemplatePreview, TemplatePrompt })
        {
            bool selected = (button == TemplatePrompt) == prompt;
            button.Background = selected ? ColorBrush("SidebarRule") : Brushes.Transparent;
            button.Foreground = ColorBrush(selected ? "SelectedInk" : "Muted");
            AutomationProperties.SetItemStatus(button, selected ? "Selected" : "");
        }
        TemplatePage.ScrollToTop();
    }

    private void TemplateViewClick(object sender, RoutedEventArgs e) => ShowTemplate(sender == TemplatePrompt);

    private void CopyAgentClick(object sender, RoutedEventArgs e) =>
        CopyAgentInstructions(templateFolder ?? store.Projects);

    private void CopyAgentInstructions(NoteFolder folder)
    {
        if (!SaveCurrent()) return;
        if (Attempt(() => copyText(NoteTemplate.AgentInstructions(store,folder))))
            Notify(folder == store.Projects ? "Prompt copied with your workspace path" : $"Prompt copied for {folder.Name}");
    }

    private void CopyPromptClick(object sender, RoutedEventArgs e)
    {
        if (current.Template is { } template && Attempt(() => copyText(template.Prompt))) Notify("Prompt copied");
    }

    private void UseTemplateClick(object sender, RoutedEventArgs e)
    {
        if (current.Template is not { } template) return;
        var folder = templateFolder != null && store.Folders.Contains(templateFolder) ? templateFolder : store.Projects;
        StartDraft(folder, template.Starter.ReplaceLineEndings("\n"));
    }
}
