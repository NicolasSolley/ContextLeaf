using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Notes;

public partial class MainWindow
{
    private void OpenLink(NotePane pane,string target)
    {
        if(pane.Item is not { } note || !slots.Contains(pane) || note.Trashed || !SaveCurrent()) return;
        Attempt(() =>
        {
            string path;
            if(Uri.TryCreate(target,UriKind.Absolute,out var uri))
            {
                if(uri.Scheme=="http" || uri.Scheme=="https")
                {
                    Process.Start(new ProcessStartInfo(uri.AbsoluteUri){UseShellExecute=true});
                    return;
                }
                if(!uri.IsFile || uri.IsUnc || uri.Host.Length>0) throw new IOException("Only local files and web links can be opened.");
                path=uri.LocalPath;
            }
            else path=Uri.UnescapeDataString(target.Split('#','?')[0]);
            if(path.StartsWith('\\') || path.StartsWith('/') || (path.Length>2 && path.IndexOf(':',2)>=0))
                throw new IOException("Choose a file on this computer.");
            path=Path.GetFullPath(path,Path.GetDirectoryName(store.PathFor(note))!);
            string filename=Path.GetFileName(path);
            if(!File.Exists(path)) throw new IOException("File not found · "+filename);
            switch(Path.GetExtension(path).ToLowerInvariant())
            {
                case ".md":
                    var linked=store.FindFile(path);
                    if(linked!=null) Open(linked);
                    else Notify("This note is outside your ContextLeaf library.");
                    break;
                case ".png": case ".jpg": case ".jpeg": case ".gif": case ".bmp":
                case ".webp": case ".tiff": case ".tif":
                    pane.ShowPicture(path);
                    break;
                default: Notify("This file type has no preview in ContextLeaf."); break;
            }
        });
    }
}

public partial class NotePane
{
    internal bool ViewingPicture => PictureScroll.Visibility==Visibility.Visible;

    internal void ShowPicture(string path)
    {
        // Read the file once, so another editor can replace it while this tab is open.
        using var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
        var frame=BitmapFrame.Create(file,BitmapCreateOptions.IgnoreColorProfile,BitmapCacheOption.None);
        var bitmap=new BitmapImage();
        file.Position=0;
        bitmap.BeginInit();
        bitmap.CacheOption=BitmapCacheOption.OnLoad;
        bitmap.CreateOptions=BitmapCreateOptions.IgnoreColorProfile;
        if(frame.PixelWidth>6144 || frame.PixelHeight>6144)
        {
            if(frame.PixelWidth>=frame.PixelHeight) bitmap.DecodePixelWidth=6144;
            else bitmap.DecodePixelHeight=6144;
        }
        bitmap.StreamSource=file;
        bitmap.EndInit();
        bitmap.Freeze();
        Picture.Source=bitmap;
        PictureTab.ToolTip=path;
        PictureLabel.SetLabel(Path.GetFileName(path));
        AutomationProperties.SetName(Picture,PictureLabel.Text);
        SetPictureScale(false);
        AttachmentBar.Visibility=Visibility.Visible;
        SelectPicture(true);
    }

    private void SelectPicture(bool show)
    {
        PageScroll.Visibility=show ? Visibility.Hidden : Visibility.Visible;
        PictureScroll.Visibility=show ? Visibility.Visible : Visibility.Collapsed;
        var active=(Brush)FindResource("Active");
        PictureFace.Background=show ? active : Brushes.Transparent;
        NoteTab.Background=show ? Brushes.Transparent : active;
        if(show) PictureScroll.Focus();
    }

    internal void ClosePicture()
    {
        if(Picture.Source==null) return;
        SelectPicture(false);
        AttachmentBar.Visibility=Visibility.Collapsed;
        Picture.Source=null;
        PictureTab.ToolTip=null;
        PictureLabel.Text="";
    }

    private void PictureTabClick(object sender,RoutedEventArgs e) => SelectPicture(true);
    private void NoteTabClick(object sender,RoutedEventArgs e) => SelectPicture(false);
    private void ClosePictureClick(object sender,RoutedEventArgs e)
    {
        ClosePicture();
        PageScroll.Focus();
    }

    private void SetPictureScale(bool actual)
    {
        if(Picture.Source is not BitmapSource bitmap) return;
        PictureScroll.VerticalScrollBarVisibility=PictureScroll.HorizontalScrollBarVisibility=
            actual ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
        Picture.Width=actual ? bitmap.PixelWidth : double.NaN;
        Picture.Height=actual ? bitmap.PixelHeight : double.NaN;
        Picture.StretchDirection=actual ? StretchDirection.Both : StretchDirection.DownOnly;
        Picture.ToolTip=actual ? "Click to fit" : "Click for full size";
    }

    private void ZoomPicture(object sender,MouseButtonEventArgs e)
    {
        if(Picture.ActualWidth<=0 || Picture.ActualHeight<=0) return;
        var point=e.GetPosition(Picture);
        double x=point.X/Picture.ActualWidth, y=point.Y/Picture.ActualHeight;
        bool actual=double.IsNaN(Picture.Width);
        SetPictureScale(actual);
        if(actual)
        {
            PictureScroll.UpdateLayout();
            PictureScroll.ScrollToHorizontalOffset(x*Picture.Width-PictureScroll.ViewportWidth/2);
            PictureScroll.ScrollToVerticalOffset(y*Picture.Height-PictureScroll.ViewportHeight/2);
        }
        e.Handled=true;
    }
}
