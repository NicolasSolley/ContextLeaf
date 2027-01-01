using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Notes;

public enum WindowCorners { Square = 1, Round = 2, Slight = 3 }

public sealed class NoteFolder
{
    internal NoteFolder(string name, NoteFolder? parent) { Name=name; Parent=parent; }
    public string Name { get; internal set; }
    public NoteFolder? Parent { get; }
    public string RelativePath => Parent==null ? "" : Path.Combine(Parent.RelativePath, Name);
    public string Breadcrumb => Parent==null ? Name : Parent.Breadcrumb+"  ›  "+Name;
    public bool Expanded { get; set; }
}

public sealed class Note
{
    public NoteFolder Folder { get; internal set; } = null!;
    public string Id { get; internal set; } = Guid.NewGuid().ToString("N");
    public string Title { get; set; } = "";
    public string Body { get; set; } = "";
    public string Markdown { get; internal set; } = "";
    public DateTime Created { get; internal set; } = DateTime.Now;
    public DateTime Modified { get; internal set; } = DateTime.Now;
    public bool Favorite { get; set; }
    public bool Trashed { get; internal set; }
    internal string FileName = "";
    internal bool IsNew => FileName.Length == 0;
    internal bool NeedsTitle => IsNew && Title.Length == 0;
    internal string DisplayTitle => NeedsTitle ? "Untitled" : Title;
    internal string SavedTitle = "", SavedBody = "";
    internal DateTime Stamp;
    // Null means read. An empty array is an update with no known line positions.
    internal int[]? UnreadLines;
    public string? LastEditor { get; internal set; }
}

// The Markdown files are the source of truth. The index only stores UI state.
public sealed class NoteStore
{
    private sealed record Entry(string File, string Id, DateTime Created, bool Favorite, string? RestoreFolder=null,
        DateTime? EditedUtc=null, string? LastEditor=null, int[]? UnreadLines=null);
    private sealed class Index
    {
        public List<Entry> Items { get; set; } = [];
        public string SelectedId { get; set; } = "";
        public List<string>? OpenTabIds { get; set; }
        public int ZoomPercent { get; set; } = 100;
        public bool SpellCheck { get; set; }
        public bool LightMode { get; set; }
        public WindowCorners Corners { get; set; } = WindowCorners.Round;
        public List<string> ExpandedFolders { get; set; } = [];
    }
    public string Root { get; }
    public NoteFolder Projects { get; } = new("Projects",null);
    public List<NoteFolder> Folders { get; } = [];
    public List<Note> Notes { get; } = [];
    public List<string>? OpenTabIds { get; set; }
    public string SelectedId { get; set; } = "";
    public int ZoomPercent { get; set; } = 100;
    public bool SpellCheck { get; set; }
    public bool LightMode { get; set; }
    public WindowCorners Corners { get; set; } = WindowCorners.Round;
    private string StateDirectory => Root+".state";
    private string StateFile => Path.Combine(StateDirectory, "preferences.json");
    private string Bin => Path.Combine(Root, ".trash");
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private static string Normal(string value) => value.ReplaceLineEndings("\n");
    private static readonly Regex Reserved = new(@"^(?:con|prn|aux|nul|com[1-9]|lpt[1-9])(?:\.|$)", RegexOptions.IgnoreCase);

    public NoteStore() : this(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "ContextLeaf", "Library")) { }

    public NoteStore(string root)
    {
        Root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        Directory.CreateDirectory(Root);
        Directory.CreateDirectory(StateDirectory);
        CheckDirectory(Root);
        CheckDirectory(StateDirectory);
        string legacy=Path.Combine(Root,".notes.json");
        if (!File.Exists(StateFile) && File.Exists(legacy) && !IsLink(legacy))
            File.Move(legacy,StateFile);
        bool fresh = !File.Exists(StateFile);
        Index index = new();
        bool indexed = false;
        if (!fresh)
        {
            try
            {
                if (JsonSerializer.Deserialize<Index>(File.ReadAllText(StateFile)) is { } saved)
                {
                    index = saved;
                    indexed = true;
                }
            }
            catch (JsonException) { File.Copy(StateFile, StateFile+"."+Guid.NewGuid().ToString("N")+".bak"); }
        }
        ZoomPercent = Math.Clamp(index.ZoomPercent, 50, 200);
        SpellCheck = index.SpellCheck;
        LightMode = index.LightMode;
        Corners = Enum.IsDefined(index.Corners) ? index.Corners : WindowCorners.Round;
        var expanded = new HashSet<string>(index.ExpandedFolders ?? [],StringComparer.OrdinalIgnoreCase);
        var paths = new Dictionary<string,(string File, NoteFolder Folder)>(StringComparer.OrdinalIgnoreCase);
        void Scan(string dir, NoteFolder folder, bool trash=false)
        {
            var options=new EnumerationOptions { AttributesToSkip=FileAttributes.ReparsePoint, IgnoreInaccessible=true };
            foreach(var file in Directory.EnumerateFiles(dir,"*.md",options))
                paths.Add(Path.GetRelativePath(Root,file),(file,folder));
            if(trash) return;
            foreach(var path in Directory.EnumerateDirectories(dir,"*",options).OrderBy(p=>p,StringComparer.CurrentCultureIgnoreCase))
            {
                if(path.Equals(Bin,StringComparison.OrdinalIgnoreCase)){ Scan(path,Projects,true); continue; }
                var child=new NoteFolder(Path.GetFileName(path),folder);
                child.Expanded=expanded.Contains(child.RelativePath);
                Folders.Add(child);
                Scan(path,child);
            }
        }
        Scan(Root,Projects);
        foreach (Entry entry in index.Items ?? [])
        {
            if (entry?.File != null && paths.Remove(entry.File,out var path))
                ReadNote(path.File, path.Folder,entry);
        }
        foreach (var path in paths.Values.OrderByDescending(p=>File.GetLastWriteTimeUtc(p.File))) ReadNote(path.File,path.Folder,null,added:indexed);
        if (fresh && Notes.Count == 0 && Folders.Count==0)
        {
            foreach (var (title,body,date) in SampleNotes.Examples)
            {
                var note = new Note { Title=title, Body=Normal(body), Created=date, Folder=Projects };
                WriteNote(note);
                Notes.Add(note);
            }
        }
        OpenTabIds = index.OpenTabIds;
        SelectedId = OpenTabIds is { Count: 0 } && index.SelectedId == "" ? "" :
            Notes.FirstOrDefault(n=>n.Id==index.SelectedId && !n.Trashed)?.Id
            ?? Notes.FirstOrDefault(n=>!n.Trashed)?.Id ?? "";
        if (fresh) SaveSettings();
    }

    // Source mode edits the complete file. Keep the original heading, separators
    // and final newline around the body when the formatted editor changes it.
    private static (string Title, string Body, string Prefix, string End) Split(string source, string file)
    {
        var raw = Normal(source);
        int line = raw.IndexOf('\n');
        string title = Path.GetFileNameWithoutExtension(file);
        string prefix="";
        if (raw.StartsWith("# ",StringComparison.Ordinal))
        {
            var heading=raw[2..(line<0?raw.Length:line)].Trim();
            if(heading.Length>0) title=heading;
            int first=line<0 ? raw.Length : line+1;
            if(first<raw.Length && raw[first]=='\n') first++;
            prefix=raw[..first];
            raw=raw[first..];
        }
        string end=raw.EndsWith('\n') ? "\n" : "";
        return (title,raw[..(raw.Length-end.Length)],prefix,end);
    }

    private void ReadNote(string path, NoteFolder folder, Entry? entry, bool added=false)
    {
        string markdown=File.ReadAllText(path,Utf8);
        var (title,raw,_,_)=Split(markdown,path);
        var note = new Note {
            Markdown=markdown,
            FileName=Path.GetFileName(path), Folder=folder, Trashed=String.Equals(Path.GetDirectoryName(path),Bin,StringComparison.OrdinalIgnoreCase),
            Title=title, SavedTitle=title, Body=raw, SavedBody=raw,
            Favorite=entry?.Favorite ?? false, Created=entry?.Created ?? File.GetCreationTime(path),
            Modified=File.GetLastWriteTime(path), Stamp=File.GetLastWriteTimeUtc(path)
        };
        bool changed = entry?.EditedUtc is { } savedStamp && savedStamp!=note.Stamp;
        note.LastEditor = added || changed ? "External edit" : entry?.LastEditor;
        if (!note.Trashed)
        {
            // A file modified while closed can have different lines at the same
            // positions. Keep its dot but don't paint stale ranges onto new text.
            note.UnreadLines = added ? TextMerge.UnreadLines(null,markdown,null) :
                changed ? [] : entry?.UnreadLines;
        }
        if (note.Trashed && !string.IsNullOrEmpty(entry?.RestoreFolder))
            note.Folder=Folders.FirstOrDefault(f=>f.RelativePath.Equals(entry.RestoreFolder,StringComparison.OrdinalIgnoreCase))??Projects;
        if (Guid.TryParseExact(entry?.Id,"N",out _) && !Notes.Any(n=>n.Id==entry.Id)) note.Id=entry.Id;
        Notes.Add(note);
    }

    internal sealed record DiskNote(string Path, string Markdown, DateTime Stamp);
    internal sealed class ConcurrentEdit(DiskNote disk, string draft) : IOException("The file changed outside ContextLeaf.")
    {
        internal DiskNote Disk => disk;
        internal string Draft => draft;
    }

    internal bool IsLibraryMarkdown(string path)
    {
        string rel = Path.GetRelativePath(Root, path);
        return !Path.IsPathRooted(rel) && rel.EndsWith(".md", StringComparison.OrdinalIgnoreCase) &&
            !rel.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) &&
            !rel.StartsWith(".trash" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    // Called on a worker thread. Don't inspect or mutate the UI's in-memory note list here.
    internal DiskNote ReadDisk(string path)
    {
        if (!IsLibraryMarkdown(path)) throw new IOException("Outside this library.");
        for (var dir = Path.GetDirectoryName(path); dir != null; dir = Path.GetDirectoryName(dir))
        {
            CheckDirectory(dir);
            if (dir.Equals(Root,StringComparison.OrdinalIgnoreCase)) break;
        }
        if (IsLink(path)) throw new IOException("Linked files cannot be opened.");
        var stamp = File.GetLastWriteTimeUtc(path);
        var length = new FileInfo(path).Length;
        using var file = new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(file,Utf8,true);
        var markdown = reader.ReadToEnd();
        if (stamp != File.GetLastWriteTimeUtc(path) || length != file.Length || length != new FileInfo(path).Length)
            throw new IOException("File is still being written.");
        return new DiskNote(path,markdown,stamp);
    }

    internal Note? FindFile(string path) => Notes.FirstOrDefault(n => !n.Trashed &&
        PathFor(n).Equals(path,StringComparison.OrdinalIgnoreCase));

    internal void Retarget(Note note,string path)
    {
        var parent = Projects;
        string relative = Path.GetDirectoryName(Path.GetRelativePath(Root,path)) ?? "";
        foreach (var part in relative.Split(Path.DirectorySeparatorChar,StringSplitOptions.RemoveEmptyEntries))
        {
            var child = Folders.FirstOrDefault(f => f.Parent == parent && f.Name.Equals(part,StringComparison.OrdinalIgnoreCase));
            if (child == null) { child = new NoteFolder(part,parent); Folders.Add(child); }
            parent = child;
        }
        note.Folder = parent;
        note.FileName = Path.GetFileName(path);
    }

    internal Note ApplyDisk(DiskNote disk, Note? existing, bool unread=false)
    {
        var note = existing ?? new Note { Created = File.GetCreationTime(disk.Path) };
        if (unread)
            note.UnreadLines = TextMerge.UnreadLines(existing?.Markdown,disk.Markdown,note.UnreadLines);
        Retarget(note,disk.Path);
        var (title,body,_,_) = Split(disk.Markdown,disk.Path);
        note.Title = note.SavedTitle = title;
        note.Body = note.SavedBody = body;
        note.Markdown = disk.Markdown;
        note.Stamp = disk.Stamp;
        note.Modified = disk.Stamp.ToLocalTime();
        note.LastEditor = "External edit";
        if (existing == null) Notes.Insert(0,note);
        return note;
    }

    internal void CommitMerge(Note note, DiskNote disk, string markdown, string editor = "You + external edit", string? unreadFrom=null)
    {
        if (disk.Markdown != markdown)
            AtomicWrite(disk.Path,markdown,true,disk.Markdown);
        ApplyDisk(new DiskNote(disk.Path,markdown,File.GetLastWriteTimeUtc(disk.Path)),note);
        if (unreadFrom!=null) note.UnreadLines=TextMerge.UnreadLines(unreadFrom,markdown,note.UnreadLines);
        note.LastEditor=editor;
        SaveSettings();
    }

    // On a collision, leave the external file at its original path. Preserve the
    // entire local Markdown (including front matter) without modifying its title.
    internal Note KeepBoth(Note original, ConcurrentEdit edit)
    {
        var draft = SaveDraft(original.Title,edit.Draft);
        ApplyDisk(edit.Disk,original,unread:true);
        if (SelectedId == original.Id) SelectedId = draft.Id;
        return draft;
    }

    internal static bool IsMarkdownFile(string path) =>
        Path.GetExtension(path).ToLowerInvariant() is ".md" or ".markdown";

    internal async Task<Note> ImportMarkdown(string source, NoteFolder folder)
    {
        source = Path.GetFullPath(source);
        if (!IsMarkdownFile(source)) throw new IOException("Choose a .md or .markdown file.");
        if (IsLibraryMarkdown(source))
            return FindFile(source) ?? ApplyDisk(ReadDisk(source),null);

        // Keep the original untouched. Decode before creating anything in the library.
        string text;
        try { text = await File.ReadAllTextAsync(source,Utf8); }
        catch (DecoderFallbackException ex) { throw new IOException("Use UTF-8 Markdown text.",ex); }
        if (text.Contains('\0')) throw new IOException("This file contains binary data.");

        // Resolve the destination after the read in case a folder was renamed or removed.
        string target = FolderPath(folder);
        string path = Path.Combine(target,FileNameFor(Path.GetFileNameWithoutExtension(source),target));
        AtomicWrite(path,text,false);
        var note = ApplyDisk(new DiskNote(path,text,File.GetLastWriteTimeUtc(path)),null);
        note.LastEditor = "You";
        return note;
    }

    internal Note SaveDraft(string title,string text)
    {
        const string name = "Local drafts";
        var folder = Folders.FirstOrDefault(f => f.Parent == Projects && f.Name.Equals(name,StringComparison.OrdinalIgnoreCase));
        if (folder == null)
        {
            string directory = Path.Combine(Root,name);
            Directory.CreateDirectory(directory);
            CheckDirectory(directory);
            folder = new NoteFolder(name,Projects);
            Folders.Add(folder);
        }
        var target = FolderPath(folder);
        string path = Path.Combine(target,FileNameFor(title,target));
        AtomicWrite(path,text,false);
        var draft = ApplyDisk(new DiskNote(path,text,File.GetLastWriteTimeUtc(path)),null);
        draft.LastEditor="You";
        folder.Expanded = true;
        return draft;
    }

    private static bool IsLink(string path) => File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint);
    private static void CheckDirectory(string path)
    {
        if(!Directory.Exists(path) || IsLink(path)) throw new IOException("The folder was moved or is a link. Reopen ContextLeaf to refresh the library.");
    }
    public string FolderPath(NoteFolder folder)
    {
        if(folder!=Projects && !Folders.Contains(folder)) throw new IOException("That folder is no longer available.");
        for(var next=folder;next!=null;next=next.Parent) CheckDirectory(Path.Combine(Root,next.RelativePath));
        return Path.Combine(Root,folder.RelativePath);
    }
    private static string FolderName(string name)
    {
        name=name.Trim();
        if(name.Length==0 || name.Length>100 || name.EndsWith('.') || name.IndexOfAny(Path.GetInvalidFileNameChars())>=0 ||
            name.Equals(".trash",StringComparison.OrdinalIgnoreCase) || Reserved.IsMatch(name))
            throw new IOException("Choose a valid Windows folder name, up to 100 characters.");
        return name;
    }
    private static void RequireFreeName(string path)
    {
        if(Path.Exists(path)) throw new IOException("That name is already in use here.");
    }
    public NoteFolder CreateFolder(string name,NoteFolder? parent=null)
    {
        parent??=Projects;
        name=FolderName(name);
        string path=Path.Combine(FolderPath(parent),name);
        RequireFreeName(path);
        Directory.CreateDirectory(path);
        var folder=new NoteFolder(name,parent);
        Folders.Add(folder);
        return folder;
    }
    public void RenameFolder(NoteFolder folder,string name)
    {
        if(folder.Parent==null) throw new IOException("The library cannot be renamed.");
        name=FolderName(name);
        if(name==folder.Name) return;
        string source=FolderPath(folder),target=Path.Combine(FolderPath(folder.Parent),name);
        RequireFreeName(target);
        Directory.Move(source,target);
        folder.Name=name;
        SaveSettings();
    }
    internal bool CanRemoveFolder(NoteFolder folder)
    {
        if (folder.Parent == null || Folders.Any(f => f.Parent == folder) ||
            Notes.Any(n => !n.Trashed && n.Folder == folder)) return false;
        try { return !Directory.EnumerateFileSystemEntries(FolderPath(folder)).Any(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    public void RemoveEmptyFolder(NoteFolder folder)
    {
        if(folder.Parent==null) throw new IOException("The library cannot be removed.");
        string path=FolderPath(folder);
        if(!CanRemoveFolder(folder))
            throw new IOException("Move the folder’s contents first.");
        Directory.Delete(path,false);
        Folders.Remove(folder);
        foreach(var note in Notes.Where(n=>n.Folder==folder)) note.Folder=Projects;
        SaveSettings();
    }
    public string PathFor(Note note) => Path.Combine(note.Trashed ? Bin : Path.Combine(Root,note.Folder.RelativePath), note.FileName);
    public Note Create(string title="Untitled", NoteFolder? folder=null)
    {
        var note = new Note { Title=title, Folder=folder??Projects };
        CommitNew(note);
        return note;
    }

    internal void CommitNew(Note note, string? source=null)
    {
        if (!note.IsNew || string.IsNullOrWhiteSpace(note.Title))
            throw new InvalidOperationException("Enter a title to save this note.");
        if (source != null) note.Body = Split(source,note.Title+".md").Body;
        WriteNote(note,source);
        Notes.Insert(0,note);
        SelectedId=note.Id;
        SaveSettings();
    }

    public void Save(Note note)
    {
        if (!Notes.Contains(note)) throw new ArgumentException("This note belongs to a different library.");
        WriteNote(note);
        SaveSettings();
    }

    public void SaveMarkdown(Note note,string text)
    {
        if (!Notes.Contains(note)) throw new ArgumentException("This note belongs to a different library.");
        var (title,body,_,_)=Split(text,note.FileName);
        note.Title=title;
        note.Body=body;
        WriteNote(note,Normal(text));
        SaveSettings();
    }

    private static string Compose(Note note,string title,string body)
    {
        if (note.FileName.Length==0) return "# "+title+"\n\n"+body+"\n";
        var (_,_,prefix,end)=Split(note.Markdown,note.FileName);
        if(note.SavedTitle!=title) prefix="# "+title+"\n\n";
        if(prefix.Length>0 && !prefix.EndsWith('\n') && body.Length>0) prefix+="\n\n";
        return prefix+body+end;
    }

    private string FileNameFor(string title, string directory, string? current=null)
    {
        var invalid = Path.GetInvalidFileNameChars();
        string stem = new string(title.Select(c=>invalid.Contains(c)?'-':c).ToArray()).Trim().TrimEnd('.');
        if (stem.Length>104) stem=stem[..(char.IsHighSurrogate(stem[103]) ? 103 : 104)].TrimEnd(' ','.');
        if (stem.Length==0) stem="Untitled";
        if (Reserved.IsMatch(stem)) stem="_"+stem;
        for (int i=1;;i++)
        {
            string file = i==1 ? stem+".md" : $"{stem} ({i}).md";
            if (String.Equals(file,current,StringComparison.OrdinalIgnoreCase)) return current!;
            if (!Path.Exists(Path.Combine(directory,file))) return file;
        }
    }

    private void WriteNote(Note note,string? source=null)
    {
        bool isNew=note.FileName.Length==0;
        string title=Regex.Replace(note.Title,@"[\r\n]+"," ").Trim();
        if (title.Length==0) title="Untitled";
        string body=Normal(note.Body);
        if (!isNew && note.SavedTitle==title && note.SavedBody==body &&
            (source==null || source==Normal(note.Markdown))) return;
        string folder=note.Trashed ? Bin : FolderPath(note.Folder);
        CheckDirectory(folder);
        string file=note.SavedTitle==title && !isNew ? note.FileName : FileNameFor(title,folder,note.FileName);
        string destination=Path.Combine(folder,file);
        // Update the existing file atomically first, then rename without overwriting another note.
        string target=isNew?destination:PathFor(note);
        string markdown=source??Compose(note,title,body);
        if(note.Markdown.Contains("\r\n")) markdown=markdown.ReplaceLineEndings("\r\n");
        if (note.Trashed && (IsLink(target) || File.GetLastWriteTimeUtc(target)!=note.Stamp))
            throw new IOException("The trashed file changed on disk.");
        AtomicWrite(target,markdown,!isNew,isNew || note.Trashed ? null : note.Markdown);
        note.Stamp=File.GetLastWriteTimeUtc(target);
        if (target!=destination) File.Move(target,destination);
        note.FileName=file;
        note.SavedTitle=title;
        note.SavedBody=body;
        note.Markdown=markdown;
        note.Modified=File.GetLastWriteTime(destination);
        note.Stamp=File.GetLastWriteTimeUtc(destination);
        note.LastEditor="You";
    }

    public void MoveTo(Note note,NoteFolder folder)
    {
        if(note.Trashed) throw new IOException("Restore this note before moving it.");
        Move(note,false,folder);
    }
    public void Trash(Note note) => Move(note,true,note.Folder);
    public void Restore(Note note) => Move(note,false,note.Folder);
    private void Move(Note note,bool trash,NoteFolder destination)
    {
        if (!Notes.Contains(note)) throw new ArgumentException("Unknown note.");
        if (note.Trashed==trash && note.Folder==destination) return;
        WriteNote(note);
        if (trash) Directory.CreateDirectory(Bin);
        if(note.Trashed || trash) CheckDirectory(Bin);
        if(!note.Trashed) FolderPath(note.Folder);
        if(IsLink(PathFor(note)) || File.GetLastWriteTimeUtc(PathFor(note))!=note.Stamp)
            throw new IOException("This note changed on disk. Reopen ContextLeaf before moving it.");
        var folder=trash?Bin:FolderPath(destination);
        var file=Path.Exists(Path.Combine(folder,note.FileName)) ? FileNameFor(note.Title,folder) : note.FileName;
        File.Move(PathFor(note),Path.Combine(folder,file));
        bool restoring=note.Trashed;
        note.Trashed=trash;
        if (trash) note.UnreadLines=null;
        note.Folder=destination;
        note.FileName=file;
        if (trash && note.Id==SelectedId) SelectedId=Notes.FirstOrDefault(n=>!n.Trashed)?.Id ?? "";
        if (restoring) SelectedId=note.Id;
        SaveSettings();
    }

    public void SaveSettings()
    {
        CheckDirectory(StateDirectory);
        var index=new Index { SelectedId=SelectedId, OpenTabIds=OpenTabIds, ZoomPercent=ZoomPercent, SpellCheck=SpellCheck,
            LightMode=LightMode, Corners=Corners,
            ExpandedFolders=Folders.Where(f=>f.Expanded).Select(f=>f.RelativePath).ToList(),
            Items=Notes.Select(n=>new Entry(Path.GetRelativePath(Root,PathFor(n)),n.Id,n.Created,n.Favorite,
                n.Trashed?n.Folder.RelativePath:null,n.Stamp,n.LastEditor,n.UnreadLines)).ToList() };
        AtomicWrite(StateFile,JsonSerializer.Serialize(index),true);
    }

    private void AtomicWrite(string path,string text,bool replace, string? expected = null)
    {
        CheckDirectory(StateDirectory);
        var temp=Path.Combine(StateDirectory,"."+Guid.NewGuid().ToString("N")+".tmp");
        try
        {
            File.WriteAllText(temp,text,Utf8);
            if (expected != null)
            {
                // Compare actual content right before replacement. Tools may preserve timestamps.
                var disk = ReadDisk(path);
                if (disk.Markdown != expected)
                {
                    if (disk.Markdown == text) return;
                    throw new ConcurrentEdit(disk,text);
                }
            }
            File.Move(temp,path,replace);
        }
        finally { if(File.Exists(temp)) File.Delete(temp); }
    }
}
