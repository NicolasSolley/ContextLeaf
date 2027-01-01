using System;
using System.IO;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows;

namespace Notes;

public partial class SetupWindow : Window
{
    private readonly string source;
    public SetupWindow(string bundle)
    {
        InitializeComponent();
        source=bundle;
        if (File.Exists(Path.Combine(Distribution.InstallDir,".contextleaf-install")))
        {
            Heading.Text="Update ContextLeaf";
            Intro.Text="Close ContextLeaf before updating. Your notes, favorites and preferences will stay on this PC.";
            Start.Content="Update & open";
        }
    }
    private void CloseWindow(object sender,RoutedEventArgs e) => Close();
    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        if (!Start.IsEnabled) e.Cancel=true;
        base.OnClosing(e);
    }
    private async void InstallNow(object sender,RoutedEventArgs e)
    {
        if (!Start.IsEnabled) return;
        Start.IsEnabled=Shortcut.IsEnabled=false;
        Notice.Visibility=Visibility.Collapsed;
        Start.Content="Installing…";
        try
        {
            string programs=Environment.GetFolderPath(Environment.SpecialFolder.Programs);
            string? desktop=Shortcut.IsChecked==true ? Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory) : null;
            string exe=await Task.Run(()=>Distribution.Install(source,Distribution.InstallDir,programs,desktop));
            Process.Start(new ProcessStartInfo(exe) { UseShellExecute=true, WorkingDirectory=Path.GetDirectoryName(exe)! });
            Start.IsEnabled=true;
            Close();
        }
        catch (Exception ex)
        {
            Notice.Text=ex.Message;
            Notice.Visibility=Visibility.Visible;
            Start.IsEnabled=Shortcut.IsEnabled=true;
            Start.Content="Try again";
        }
    }
}
