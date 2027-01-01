using System.ComponentModel;
using System.IO;
using System.Net;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace Notes;

public partial class MainWindow
{
    private void Collaborate(Note? note)
    {
        if (note?.Trashed==true || !SaveCurrent()) return;
        var window = new ShareWindow(store,note) { Owner=this };
        window.ShowDialog();
        if(note!=null) tabEditors.GetValueOrDefault(note)?.RefreshFromDisk(note.LastEditor=="You" ? null : note.LastEditor);
        RefreshLibrary(false,true);
        RefreshBreadcrumb();
        if(Active==null) RenderBrowser();
        Attempt(store.SaveSettings);
    }
}

public partial class ShareWindow : Window
{
    private readonly NoteStore store;
    private readonly Note? note;
    private bool Hosting => note!=null;
    private readonly IPAddress[] addresses;
    private int adapterIndex;
    private readonly DispatcherTimer pulse = new() { Interval=TimeSpan.FromMilliseconds(110) };
    private LiveLink? link;
    private bool closed, online, sending, applying, leaving;
    // The guest may type ahead of one pending edit. Acknowledgements include
    // exactly what the host committed, including independent external changes.
    private string disk="", acknowledged="", published="";
    private string? sent;
    private int peerIndex=-1, lastCaret=-1;
    private long lastSend, typingUntil;
    private string TextValue => Document.Text.ReplaceLineEndings("\n");
    private int CursorOffset => Document.Text[..Document.CaretIndex].ReplaceLineEndings("\n").Length;
    private string peerName="";
    private string Peer => peerName.Length>0 ? peerName : Hosting ? "Guest" : "Host";
    private static string DisplayName(string? value)
    {
        if (string.IsNullOrEmpty(value)) return "";
        var name=new System.Text.StringBuilder();
        var elements=System.Globalization.StringInfo.GetTextElementEnumerator(value);
        while (elements.MoveNext())
        {
            var element=elements.GetTextElement();
            if (name.Length+element.Length>24) break;
            if ((element.Length==1 && (char.IsLetterOrDigit(element[0]) || element[0] is ' ' or '.' or '-' or '_')) ||
                EmojiFont.Find(element).Any()) name.Append(element);
        }
        return name.ToString().Trim();
    }

    public ShareWindow(NoteStore store,Note? note)
    {
        this.store=store;
        this.note=note;
        InitializeComponent();
        SourceInitialized += (_,_) => MainWindow.ConfigureFrame(new WindowInteropHelper(this).Handle,store);
        Closing += Finish;
        Changes.Attach(Scroll,ChangeMarkers);
        Numbers.Attach(Document,Scroll);
        Ink.Attach(Document,Scroll);
        LiveEmoji.Attach(Document,Palette.EmptyPane,Scroll);
        AliasEmoji.Attach(Alias,Palette.TextField);
        Document.TextChanged += (_,_) =>
        {
            if (online && !applying) { Changes.LocalEdit(); Sync.Text = Hosting ? "Saving…" : "Syncing…"; }
        };
        pulse.Tick += Tick;
        addresses = Hosting ? LiveLink.Interfaces() : [];
        Title=Hosting ? "Share live  ·  ContextLeaf" : "Join live note  ·  ContextLeaf";
        if (note!=null)
        {
            Heading.SetLabel(note.Title);
            Summary.Text="Invite one person to edit this Markdown note on the same private network or VPN. Changes save to this computer.";
            Label.Text="Your network address";
            NextAddress.Visibility=addresses.Length>1 ? Visibility.Visible : Visibility.Collapsed;
            Address.Text=addresses.FirstOrDefault()?.ToString() ?? "No private network available";
            Start.Content="Start sharing";
            Start.IsEnabled=addresses.Length>0 && note.Markdown.Length<=LiveLink.MaxChars;
            if(note.Markdown.Length>LiveLink.MaxChars) Info.Text="Live editing supports up to 262,144 characters.";
        }
        else
        {
            Heading.Text="Join a live note";
            Summary.Text="Paste an invite from someone you trust on your private network or VPN. Both of you can edit. The host keeps the file.";
            Label.Text="Invite code";
            Adapter.Visibility=Visibility.Collapsed;
            Invite.Visibility=Visibility.Visible;
            Start.Content="Join";
            Loaded += (_,_)=> Invite.Focus();
        }
    }

    private void NextClick(object sender,RoutedEventArgs e)
    {
        adapterIndex=(adapterIndex+1)%addresses.Length;
        Address.Text=addresses[adapterIndex].ToString();
    }

    private void CloseClick(object sender,RoutedEventArgs e) => Close();

    private async void StartClick(object sender,RoutedEventArgs e)
    {
        if (link!=null)
        {
            if(Hosting && !online)
            {
                try { Clipboard.SetText(Invite.Text); Info.Text="Invite copied. Waiting for your guest…"; }
                catch (Exception) { Invite.SelectAll(); Invite.Focus(); Info.Text="Press Ctrl+C to copy the invite."; }
            }
            return;
        }
        var channel=link=new LiveLink();
        try
        {
            if(Hosting)
            {
                Invite.Text=channel.Listen(IPAddress.Parse(Address.Text));
                Invite.IsReadOnly=true;
                Adapter.Visibility=Visibility.Collapsed;
                Invite.Visibility=Visibility.Visible;
                Label.Text="One-use invite  ·  expires in 10 minutes";
                Summary.Text="Anyone with this code on your network can edit this note. Send it privately to your guest. They can join from Projects → + → Join live note.";
                Start.Content="Copy invite";
                Cancel.Content="Stop sharing";
                Info.Text="Waiting for your guest…";
                await channel.Accept();
                if(closed) return;
                disk=note!.Markdown;
                published=disk.ReplaceLineEndings("\n");
                await channel.Send(new("start",published,Name:DisplayName(Alias.Text)));
                if(closed) return;
                Enter(published);
            }
            else
            {
                Start.IsEnabled=false;
                Invite.IsReadOnly=true;
                Info.Text="Connecting…";
                await channel.Connect(Invite.Text);
                var first=await channel.Read();
                if(closed) return;
                if(first.Kind!="start") throw new InvalidDataException();
                peerName=DisplayName(first.Name);
                Enter(first.Text);
            }
            while(online)
            {
                var message=await channel.Read();
                if(online) await Receive(channel,message);
            }
        }
        catch (Exception ex)
        {
            if(closed || link!=channel) return;
            if(online) Disconnect();
            else
            {
                channel.Dispose();
                link=null;
                Invite.IsReadOnly=false;
                Start.IsEnabled=true;
                Info.Text=ex is FormatException ? ex.Message : Hosting ?
                    "Invite expired or unavailable. Start again to make a new one." :
                    "Couldn’t join. Check the invite, private network and host’s firewall.";
                if(Hosting)
                {
                    Label.Text="Your network address";
                    Adapter.Visibility=Visibility.Visible;
                    Invite.Visibility=Visibility.Collapsed;
                    Start.Content="Start sharing";
                    Cancel.Content="Cancel";
                }
            }
        }
    }

    private void Enter(string text)
    {
        acknowledged=text;
        Invite.Clear();
        Setup.Visibility=Visibility.Collapsed;
        Session.Visibility=Visibility.Visible;
        Start.IsDefault=false;
        Width=Math.Min(1060,SystemParameters.WorkArea.Width*.92);
        Height=Math.Min(750,SystemParameters.WorkArea.Height*.9);
        if (Owner!=null)
        {
            Left=Owner.Left+(Owner.ActualWidth-Width)/2;
            Top=Owner.Top+(Owner.ActualHeight-Height)/2;
        }
        Title="Live Markdown  ·  ContextLeaf";
        End.Content=Hosting ? "End session" : "Leave";
        Partner.SetLabel(Peer+" connected");
        PeerName.SetLabel(Peer);
        Sync.Text=Hosting ? "Saved" : "Saved on host";
        online=true;
        Apply(text);
        Document.Focus();
        pulse.Start();
    }

    private void Apply(string value,string? author=null)
    {
        string before=Document.Text;
        if (before==value || before.ReplaceLineEndings("\n")==value) return;
        var delta=TextMerge.Difference(before,value);
        int start=Document.SelectionStart;
        int end=start+Document.SelectionLength;
        double offset=Scroll.VerticalOffset;
        applying=true;
        try
        {
            // Don't let Undo erase somebody else's text.
            Document.IsUndoEnabled=false;
            Document.Text=value;
            Document.Select(delta.Map(start),delta.Map(end)-delta.Map(start));
            Scroll.ScrollToVerticalOffset(offset);
        }
        finally { Document.IsUndoEnabled=true; applying=false; }
        if(author!=null) Changes.Show(Document,before,author);
    }

    private void Warn(string message)
    {
        Warning.Text=message;
        Warning.Visibility=Visibility.Visible;
    }

    private void Backup(string text)
    {
        store.SaveDraft("Shared note",text);
        Warn("Edits overlapped. A separate copy is saved in Local drafts.");
    }

    private static bool Combine(string original,string host,string guest,out string result)
    {
        if(TextMerge.TryMerge(original,host,guest,out result)) return true;
        var h=TextMerge.Difference(original,host);
        var g=TextMerge.Difference(original,guest);
        if (h.Start==h.End && g.Start==g.End && h.Start==g.Start)
        {
            result=g.Apply(original).Insert(h.Start,h.Insert);
            return true;
        }
        return false;
    }

    private void SaveHost(string editor="You")
    {
        if(note==null) return;
        for(int attempt=0; attempt<3; attempt++)
        {
            string value=TextValue;
            if(disk!=note.Markdown)
            {
                string changed=note.Markdown.ReplaceLineEndings("\n");
                if (!TextMerge.TryMerge(disk.ReplaceLineEndings("\n"),value,changed,out string merged))
                {
                    Backup(value);
                    merged=changed;
                }
                disk=note.Markdown;
                Apply(merged,"External edit");
                value=merged;
            }
            if(value==disk.ReplaceLineEndings("\n")) return;
            string raw=disk.Contains("\r\n") ? value.ReplaceLineEndings("\r\n") : value;
            try
            {
                store.CommitMerge(note,new(store.PathFor(note),disk,note.Stamp),raw,editor);
                disk=note.Markdown;
                return;
            }
            catch(NoteStore.ConcurrentEdit changed) { store.ApplyDisk(changed.Disk,note); }
        }
        throw new IOException("File still changing.");
    }

    private async Task Receive(LiveLink channel,LiveLink.Message msg)
    {
        if(Hosting && peerName.Length==0 && msg.Name!=null)
        {
            peerName=DisplayName(msg.Name);
            PeerName.SetLabel(Peer);
        }
        if(msg.Kind=="cursor") { peerIndex=msg.Caret; return; }
        if (Hosting)
        {
            if(msg.Kind!="edit") throw new InvalidDataException();
            SaveHost();
            bool compatible=Combine(msg.Base,TextValue,msg.Text,out string merged);
            if(compatible)
            {
                Apply(merged,Peer);
                SaveHost(peerName.Length>0 ? Peer+" (guest)" : "Guest");
            }
            published=TextValue;
            peerIndex=TextMerge.Difference(msg.Text,published).Map(msg.Caret);
            typingUntil=Environment.TickCount64+1700;
            await channel.Send(new(compatible && published==merged ? "ack" : "conflict",published,CursorOffset));
        }
        else
        {
            if(msg.Kind=="push" && sent!=null) return; // A newer authoritative ack follows.
            if(msg.Kind!="push" && !(msg.Kind is "ack" or "conflict" && sent!=null)) throw new InvalidDataException();
            string current=TextValue;
            string original=sent ?? acknowledged;
            if(msg.Kind=="conflict" || !Combine(original,msg.Text,current,out string merged))
            {
                Backup(current);
                merged=msg.Text;
            }
            acknowledged=msg.Text;
            sent=null;
            Apply(merged,msg.External ? "External edit" : Peer);
            peerIndex=TextMerge.Difference(msg.Text,merged).Map(msg.Caret);
            if(msg.Kind=="push" || msg.Text!=original) typingUntil=Environment.TickCount64+1700;
        }
    }

    private async void Tick(object? sender,EventArgs e)
    {
        if(sending || !online || link is not { } channel) return;
        sending=true;
        try
        {
            if(Hosting) SaveHost();
            string text=TextValue;
            long now=Environment.TickCount64;
            int caret=CursorOffset;
            LiveLink.Message? data=null;
            if(Hosting && published!=text)
            {
                published=text;
                data=new("push",text,caret,External:note?.LastEditor=="External edit");
            }
            else if(!Hosting && sent==null && text!=acknowledged)
            {
                sent=text;
                data=new("edit",text,caret,acknowledged);
            }
            else if(sent==null && (lastCaret!=caret || now-lastSend>5000)) data=new("cursor","",caret);
            Sync.Text=Hosting ? "Saved" : sent==null ? "Saved on host" : "Syncing…";
            Partner.SetLabel(Peer+(now<typingUntil ? " is editing" : " connected"));
            DrawPeer();
            if(data!=null)
            {
                lastCaret=caret;
                lastSend=now;
                await channel.Send(Hosting ? data : data with { Name=DisplayName(Alias.Text) });
            }
        }
        catch(Exception) { if(online) Disconnect(); }
        finally { sending=false; }
    }

    private void DrawPeer()
    {
        if(peerIndex<0 || !Document.IsArrangeValid) return;
        string value=Document.Text;
        int at=0;
        for(int i=0;i<peerIndex && at<value.Length;i++,at++)
            if(value[at]=='\r' && at+1<value.Length && value[at+1]=='\n') at++;
        var r=Document.GetRectFromCharacterIndex(at);
        if(r.IsEmpty) { Presence.Visibility=Visibility.Hidden; return; }
        Presence.Visibility=Visibility.Visible;
        Canvas.SetLeft(RemoteCaret,r.X);
        Canvas.SetTop(RemoteCaret,r.Y);
        Canvas.SetLeft(TagBox,Math.Clamp(r.X,0,Math.Max(0,Presence.ActualWidth-42)));
        Canvas.SetTop(TagBox,r.Y-17);
        TagBox.Visibility=!Changes.HasVisibleEdit && Environment.TickCount64<typingUntil ? Visibility.Visible : Visibility.Hidden;
    }

    private bool PersistPending()
    {
        try
        {
            if(Hosting) SaveHost();
            else if(PendingGuestChanges)
            {
                Backup(TextValue);
                Warn("Unconfirmed changes are saved in Local drafts.");
                acknowledged=TextValue;
                sent=null;
            }
            return true;
        }
        catch(Exception)
        {
            Warn("Couldn’t save your edits. Copy the text or fix the file and try closing again.");
            return false;
        }
    }

    private void Disconnect()
    {
        online=false;
        pulse.Stop();
        link?.Dispose();
        link=null;
        Document.IsReadOnly=true;
        Presence.Visibility=Visibility.Hidden;
        End.Content="Close";
        Partner.Text="Session ended";
        Sync.Text=PersistPending() ? "" : "Unsaved";
    }

    private bool PendingGuestChanges => !Hosting && (sent!=null || TextValue!=acknowledged);

    // A guest can press Leave in the same keystroke burst that started an edit.
    // Give the host time to commit it. Fall back to a draft if the link is down.
    private async Task LeaveAfterSync()
    {
        leaving=true;
        Document.IsReadOnly=true;
        End.IsEnabled=false;
        Sync.Text="Finishing sync…";
        long deadline=Environment.TickCount64+2500;
        do { await Task.Delay(45); }
        while (online && PendingGuestChanges && Environment.TickCount64<deadline);
        if(closed) return;
        End.IsEnabled=true;
        if(online && PendingGuestChanges)
        {
            Disconnect();
            return;
        }
        if(online && Warning.Visibility!=Visibility.Visible) Close();
        else if(online) Disconnect();
    }

    private void Finish(object? sender,CancelEventArgs e)
    {
        if (online && PendingGuestChanges && !leaving)
        {
            e.Cancel=true;
            _ = LeaveAfterSync();
            return;
        }
        if(Session.Visibility==Visibility.Visible && !PersistPending()) { e.Cancel=true; return; }
        closed=true;
        online=false;
        pulse.Stop();
        link?.Dispose();
    }
}
