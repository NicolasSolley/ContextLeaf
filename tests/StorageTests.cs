using System.Text.Json;
using Notes;

internal static class StorageTests
{
    private static int checks;
    private static void Check(bool ok, string test)
    {
        if (!ok) throw new InvalidOperationException(test);
        checks++;
        Console.WriteLine($"PASS  {test}");
    }

    private static void Reject(Action action, string test)
    {
        try { action(); }
        catch (IOException) { Check(true,test); return; }
        throw new InvalidOperationException(test);
    }

    private static void CheckMarkdownOnly(string root)
    {
        Check(Directory.EnumerateFiles(root,"*",SearchOption.AllDirectories)
            .All(file=>Path.GetExtension(file).Equals(".md",StringComparison.OrdinalIgnoreCase)),
            "Only Markdown files in "+Path.GetFileName(root)+", including Trash");
    }

    private static void TestImport(string scratch)
    {
        var root = Path.Combine(scratch,"Imports");
        var store = new NoteStore(root);
        var folder = store.CreateFolder("Trips",store.CreateFolder("Weekend"));
        var source = Path.Combine(scratch,"packing.MARKDOWN");
        var raw = "# Packing 🎒\r\n\r\n- [ ] Water\r\n";
        File.WriteAllText(source,raw,new System.Text.UTF8Encoding(true));
        var original = File.ReadAllBytes(source);
        Note Import(string path) => store.ImportMarkdown(path,folder).GetAwaiter().GetResult();
        var first = Import(source);
        Check(first.Title=="Packing 🎒" && first.FileName=="packing.md" && first.Folder==folder &&
            File.ReadAllText(store.PathFor(first))==raw, "Import preserves text, emoji, line endings and the destination folder");
        Check(File.ReadAllBytes(source).SequenceEqual(original),"Original file is untouched");
        var secondPath = Path.Combine(scratch,"packing.md");
        File.WriteAllText(secondPath,"A checklist without a heading");
        var second = Import(secondPath);
        Check(second.FileName=="packing (2).md" && second.Body=="A checklist without a heading" &&
            File.ReadAllText(store.PathFor(first))==raw,"Same-name imports never replace a note");
        int before = store.Notes.Count;
        Check(Import(store.PathFor(first))==first && store.Notes.Count==before,"Opening a library file avoids duplicates");
        Reject(()=>Import(Path.Combine(scratch,"report.txt")),"Non-Markdown file rejected");
        Reject(()=>Import(Path.Combine(scratch,"missing.md")),"Missing file rejected");
        File.WriteAllBytes(source,[65,0,45]);
        Reject(()=>Import(source),"Binary data rejected");
        File.WriteAllBytes(source,[0x80,0x80]);
        Reject(()=>Import(source),"Malformed UTF-8 rejected");
        store.SaveSettings();
        var reopened = new NoteStore(root);
        Check(reopened.Notes.Count==before && reopened.FindFile(store.PathFor(first))?.Markdown==raw &&
            reopened.FindFile(store.PathFor(second))?.Id==second.Id,"Imports survive restart with no extra files");
    }

    private static void TestTemplates(string root)
    {
        var templates = NoteTemplate.Catalog();
        var store = new NoteStore(root);
        var folder = store.CreateFolder("New project");
        var nested = store.CreateFolder("Travel notes",folder);
        var unrelated = store.Create("Only my notes",nested);
        unrelated.Body="Private local text";
        store.Save(unrelated);
        var instructions = NoteTemplate.AgentInstructions(store,nested);
        Check(instructions.Contains($"\"{store.FolderPath(nested)}\"") && !instructions.Contains("[notes folder]") &&
            !instructions.Contains(unrelated.Body) && !instructions.Contains(unrelated.Title),
            "Agent instructions use the chosen folder without copying note names or contents");
        Check(!instructions.Contains("checklist",StringComparison.OrdinalIgnoreCase) &&
            !instructions.Contains("spec",StringComparison.OrdinalIgnoreCase) && instructions.Contains("format that fits"),
            "General instructions leave filenames and formats open");
        Check(NoteTemplate.AgentInstructions(store,store.Projects).Contains($"\"{store.Root}\""),
            "Workspace prompt includes the library root");
        store.RenameFolder(nested,"Updated folder");
        Check(NoteTemplate.AgentInstructions(store,nested).Contains("Updated folder"),"Prompt follows a folder rename");
        Check(templates.Length >= 13 && templates[0].Name == "Project spec" && templates.DistinctBy(t => t.Name).Count() == templates.Length,
            "Template cards have distinct names");
        Check(templates.DistinctBy(t => t.Prompt).Count() == templates.Length, "Each template has its own prompt");
        var spec = templates.Single(t => t.Name == "Project spec");
        Check(spec.Prompt.Contains("Read the latest spec before each task") && spec.Prompt.Contains("same .md file") &&
            spec.Prompt.Contains("acceptance check") && spec.Prompt.Contains("Verify that each save succeeded"),
            "The spec prompt maintains one living document and verifies changes");
        Check(spec.Starter.StartsWith("**Outcome**") && spec.Starter.Contains("## Acceptance checks") &&
            !spec.Starter.Contains("# [Project name]"), "Only the editable spec fields go into the draft");
        foreach (var t in templates)
        {
            Check(t.Purpose.Length > 0 && t.Example.Contains(t.Sample) && t.Example.StartsWith("# "),
                t.Name + " card previews its example");
            Check(t.Prompt.Contains("After EVERY task") && t.Prompt.Contains("Never add strikethrough") &&
                !t.Prompt.Contains("Cedar Ridge") && !t.Prompt.Contains("Trail Atlas"),
                t.Name + " prompt updates the file without example project details");
            string body = t.Starter.ReplaceLineEndings("\n");
            var note = new Note { Folder = folder, Body = body, Markdown = "# \n\n" + body };
            Check(note.NeedsTitle && body.Contains("## ") && !body.Contains("- [x]") &&
                !body.Contains("Cedar Ridge") && !body.Contains("Trail Atlas"), t.Name + " starts clean");
            note.Title = "My " + t.Name;
            store.CommitNew(note);
            Check(File.ReadAllText(store.PathFor(note)).ReplaceLineEndings("\n") == "# " + note.Title + "\n\n" + body + "\n",
                t.Name + " saves only the title and starter");
        }
    }

    private static void TestNewNotes(string root)
    {
        var store=new NoteStore(root);
        var folder=store.CreateFolder("Ideas");
        var draft=new Note { Folder=folder, Markdown="# \n\n" };
        Check(draft.NeedsTitle && draft.DisplayTitle=="Untitled" && draft.Title=="" && store.CanRemoveFolder(folder),
            "The placeholder is visible without allocating a file");
        foreach (string title in new[] {"", "  "})
        {
            draft.Title=title;
            bool rejected=false;
            try { store.CommitNew(draft); }
            catch(InvalidOperationException) { rejected=true; }
            Check(rejected && draft.IsNew && !store.Notes.Contains(draft) && !Directory.EnumerateFileSystemEntries(store.FolderPath(folder)).Any(),
                "Blank titles cannot leave a placeholder on disk");
        }
        draft.Title="Map ideas";
        const string text="# Map ideas\n\n- [x] ⭐ **Giant old tree:** a tunnel through its roots\n";
        store.CommitNew(draft,text);
        var restored=new NoteStore(root).Notes.Single(n=>n.Id==draft.Id);
        Check(!draft.IsNew && restored.Markdown==text && restored.Title==draft.Title && restored.Body==draft.Body,
            "The first named save preserves checked items, formatting and emoji on restart");
        Check(!store.CanRemoveFolder(folder),"A new note immediately protects the destination folder");
        var attachment=store.CreateFolder("Pictures");
        File.WriteAllText(Path.Combine(store.FolderPath(attachment),"readme.txt"),"Keep this file");
        Check(!store.CanRemoveFolder(attachment),"Folders containing only attachments cannot be removed");
        Reject(()=>store.RemoveEmptyFolder(attachment),"Folder removal rechecks the disk");
    }

    private static void TestLiveChanges(string root)
    {
        var store=new NoteStore(root);
        var note=store.Create("Shared");
        const string start="# Shared\n\nnorth\nsouth\n";
        store.SaveMarkdown(note,start);
        string file=store.PathFor(note);
        var stamp=File.GetLastWriteTimeUtc(file);
        string writer=start.Replace("north","east!");
        string local=start.Replace("south","west");
        File.WriteAllText(file,writer);
        File.SetLastWriteTimeUtc(file,stamp);
        NoteStore.ConcurrentEdit? version=null;
        try { store.SaveMarkdown(note,local); } catch(NoteStore.ConcurrentEdit change) { version=change; }
        Check(version!=null && version.Disk.Markdown==writer && version.Draft==local && File.ReadAllText(file)==writer,
              "Same-size external edit with a preserved timestamp survives autosave");
        bool combined=TextMerge.TryMerge(start,local,writer,out var result);
        Check(combined && result=="# Shared\n\neast!\nwest\n","Independent changes merge without dropping a line");
        store.CommitMerge(note,version!.Disk,result);
        Check(File.ReadAllText(file)==result && note.Markdown==result,"Disk and in-memory note match after merge");
        string draft=result.Replace("west","mine");
        string outside=result.Replace("west","other");
        File.WriteAllText(file,outside);
        Check(!TextMerge.TryMerge(result,draft,outside,out _),"Overlapping replacements need a review copy");
        var copy=store.KeepBoth(note,new NoteStore.ConcurrentEdit(store.ReadDisk(file),draft));
        Check(store.PathFor(note)==file && note.Markdown==outside && File.ReadAllText(file)==outside &&
              copy.Folder.Name=="Local drafts" && File.ReadAllText(store.PathFor(copy))==draft,
              "External file and conflicting local draft are both preserved");
        var unsent=store.SaveDraft("Shared",draft+"!");
        Check(store.PathFor(copy)!=store.PathFor(unsent) && File.ReadAllText(store.PathFor(copy))==draft,
              "Unconfirmed guest changes do not overwrite an older draft");
        Check(TextMerge.Difference("abc def","abc XYZ def").Map(7)==11,"Caret follows text after an insertion");
        CheckMarkdownOnly(root);
    }

    private static void TestUnreadUpdates(string root)
    {
        var store=new NoteStore(root);
        var folder=store.CreateFolder("Planning",store.CreateFolder("Studio"));
        var note=store.Create("Review",folder);
        string file=store.PathFor(note);
        string source="# Review\n\nFirst\nSecond\nThird\n";
        store.SaveMarkdown(note,source);
        Check(note.UnreadLines==null,"Local creation and autosave start read");
        void Update(string next)
        {
            File.WriteAllText(file,next);
            store.ApplyDisk(store.ReadDisk(file),note,unread:true);
            store.SaveSettings();
        }
        Update(source.Replace("Third","Updated detail"));
        Check(note.UnreadLines is [4],"Only changed lines are pending");
        Update(note.Markdown.Replace("First","Added\nFirst").ReplaceLineEndings("\r\n"));
        Check(note.UnreadLines is [2,5],"Earlier edits follow inserted lines across multiple external saves");
        string text=File.ReadAllText(file);
        store=new NoteStore(root);
        note=store.FindFile(file)!;
        Check(note.UnreadLines is [2,5],"Unread marks survive reopening the library");
        Check(!File.ReadAllText(Path.Combine(root+".state","preferences.json")).Contains("Updated detail"),
            "Review positions keep note text out of preferences");
        store.MoveTo(note,store.Projects);
        file=store.PathFor(note);
        Check(note.UnreadLines is [2,5],"Moving a note is not reading it");
        note.UnreadLines=null;
        store.SaveSettings();
        Check(new NoteStore(root).FindFile(file)!.UnreadLines==null && File.ReadAllText(file)==text,
            "Acknowledging updates survives restart and leaves the file intact");
        Update(text.Replace("Second","New review"));
        store.Trash(note);
        store.Restore(note);
        Check(note.UnreadLines==null,"Trashing clears unread state");
        CheckMarkdownOnly(root);
    }

    private static void TestMigration(string root)
    {
        Directory.CreateDirectory(root);
        string id=Guid.NewGuid().ToString("N");
        var created=new DateTime(2024,10,20,14,30,0);
        string legacy=Path.Combine(root,".notes.json");
        string preferences=Path.Combine(root+".state","preferences.json");
        string path=Path.Combine(root,"Old.md");
        const string text="# Old\n\nOriginal text\n";
        File.WriteAllText(path,text);
        File.WriteAllText(legacy,JsonSerializer.Serialize(new {
            Items=new[] { new { File="Old.md", Id=id, Created=created, Favorite=true } },
            SelectedId=id, ZoomPercent=120, SpellCheck=true
        }));
        var store=new NoteStore(root);
        Check(File.Exists(preferences) && !File.Exists(legacy),"Legacy preferences migrate outside the library");
        var note=store.Notes.Single();
        Check(note.Id==id && note.Created==created && note.Favorite && store.SelectedId==id,
            "Migration preserves identity, creation date, favorite and selection");
        Check(store.ZoomPercent==120 && store.SpellCheck && File.ReadAllText(path)==text,
            "Migration preserves preferences and leaves the Markdown unchanged");
        Check(!store.LightMode && store.Corners==WindowCorners.Round,
            "Older preferences retain dark mode and rounded corners");
        store.SaveSettings();
        Check(new NoteStore(root).Notes.Single().Id==id,"Migrated preferences survive restart");
        CheckMarkdownOnly(root);
    }

    private static void TestFolders(string root)
    {
        string nested=Path.Combine(root,"Research","Drafts");
        Directory.CreateDirectory(nested);
        Directory.CreateDirectory(Path.Combine(root,"Empty"));
        string imported=Path.Combine(nested,"Outline.md");
        const string original="# Outline\n\nExisting text\n";
        File.WriteAllText(imported,original);
        var store=new NoteStore(root);
        var first=store.Notes.Single();
        Check(store.Folders.Count==3 && store.FolderPath(first.Folder)==nested &&
            first.Folder.Parent?.Name=="Research" && first.Folder.Parent.Parent==store.Projects,
            "Existing nested notes and empty folders are discovered without seeding examples");
        var drafts=first.Folder;
        var research=drafts.Parent!;
        var other=store.CreateFolder("Work");
        var sub=store.CreateFolder("Drafts",other);
        var second=store.Create("Outline",sub);
        string previous=Path.Combine(root,"Work","Drafts","Outline.md");
        Check(store.PathFor(second)==previous && File.Exists(previous) && File.ReadAllText(imported)==original,
            "Matching folder and note names in different branches keep their filenames");
        second.Body="New text";
        second.Favorite=true;
        store.MoveTo(second,drafts);
        string moved=store.PathFor(second);
        Check(second.Folder==drafts && !File.Exists(previous) && Path.GetDirectoryName(moved)==nested &&
            moved!=imported && File.ReadAllText(moved).Contains(second.Body) && File.ReadAllText(imported)==original,
            "Moving saves pending edits and resolves a filename collision without overwriting");
        store.RemoveEmptyFolder(sub);
        Check(!store.Folders.Contains(sub) && !Directory.Exists(Path.GetDirectoryName(previous)),
            "An empty folder is removed on disk and in memory");
        Reject(()=>store.MoveTo(second,sub),"A removed folder cannot be used as a destination");
        Check(File.Exists(moved) && second.Folder==drafts,"A failed move leaves the source in place");
        Reject(()=>store.RemoveEmptyFolder(drafts),"Cannot remove a folder containing notes");
        Reject(()=>store.RemoveEmptyFolder(research),"Cannot remove a folder containing subfolders");
        Reject(()=>store.RenameFolder(research,"Work"),"Cannot rename over another folder");
        Reject(()=>store.CreateFolder("Work"),"Cannot create a second folder of the same name");
        Reject(()=>store.RenameFolder(store.Projects,"Other"),"Cannot rename the library root");
        Reject(()=>store.RemoveEmptyFolder(store.Projects),"Cannot remove the library root");
        foreach(string name in new[]{" ",".", "..", @"..\outside","one/two","NUL","com1.txt",".TRASH","end.","a:b",new string('a',101)})
            Reject(()=>store.CreateFolder(name),"Reject unsafe folder name '"+name+"'");
        Reject(()=>store.RenameFolder(drafts,".."),"Renaming disallows unsafe names");
        Check(store.FolderPath(drafts)==nested && File.Exists(moved),"Rejected changes keep the original folder intact");

        drafts.Expanded=research.Expanded=true;
        store.RenameFolder(research,"Archive β");
        string archive=Path.Combine(root,"Archive β","Drafts");
        Check(!Directory.Exists(nested) && store.FolderPath(drafts)==archive &&
            File.ReadAllText(store.PathFor(first))==original && File.Exists(store.PathFor(second)),
            "Renaming a parent updates nested paths and preserves both notes");
        store=new(root);
        var copy=store.Notes.Single(n=>n.Id==second.Id);
        Check(copy.Folder.Expanded && copy.Folder.Parent?.Expanded==true && store.FolderPath(copy.Folder)==archive,
            "Expanded folders persist under their new paths");
        Check(copy.Favorite && copy.Body==second.Body && store.SelectedId==copy.Id &&
            !store.Notes.Single(n=>n.Id==first.Id).Favorite,"Same-title notes retain independent favorites and identity");
        store.Trash(copy);
        string trashPath=store.PathFor(copy);
        Check(Path.GetDirectoryName(trashPath)==Path.Combine(root,".trash") && File.Exists(trashPath),
            "Nested note moves to the library Trash");
        Reject(()=>store.MoveTo(copy,store.Projects),"Trashed notes must be restored before moving");
        store.RenameFolder(copy.Folder,"Published");
        store=new(root);
        copy=store.Notes.Single(n=>n.Id==second.Id);
        string published=Path.Combine(root,"Archive β","Published");
        Check(copy.Trashed && store.FolderPath(copy.Folder)==published && !store.Folders.Any(f=>f.Name==".trash"),
            "Trash remembers a renamed destination across restarts and stays out of the folder list");
        string conflict=Path.Combine(published,Path.GetFileName(trashPath));
        File.WriteAllText(conflict,"Existing file");
        store.Restore(copy);
        Check(!copy.Trashed && !File.Exists(trashPath) && Path.GetDirectoryName(store.PathFor(copy))==published &&
            File.ReadAllText(store.PathFor(copy)).Contains(second.Body) && File.ReadAllText(conflict)=="Existing file" &&
            copy.Favorite && store.SelectedId==copy.Id,"Restore returns to the renamed folder without overwriting another file");

        var empty=store.Folders.Single(f=>f.Name=="Empty");
        store.MoveTo(copy,empty);
        store.Trash(copy);
        store.RemoveEmptyFolder(empty);
        store=new(root);
        copy=store.Notes.Single(n=>n.Id==second.Id);
        store.Restore(copy);
        Check(copy.Folder==store.Projects && Path.GetDirectoryName(store.PathFor(copy))==root &&
            copy.Favorite && copy.Body==second.Body,"Removal of the original folder falls back to Projects on restore");
        string changed=store.PathFor(copy);
        File.AppendAllText(changed,"External edit");
        File.SetLastWriteTimeUtc(changed,DateTime.UtcNow.AddMinutes(-1));
        Reject(()=>store.MoveTo(copy,store.Folders.First()),"Cannot move a note changed outside the app");
        Reject(()=>store.Trash(copy),"Cannot trash a note changed outside the app");
        Check(!copy.Trashed && store.PathFor(copy)==changed && File.ReadAllText(changed).EndsWith("External edit"),
            "External edits remain intact after failed moves");
        CheckMarkdownOnly(root);
    }

    private static void TestSource(string root)
    {
        Directory.CreateDirectory(root);
        const string noTitle = "---\r\nkind: plan\r\n---\r\n\r\n- [ ] Ship";
        var file=Path.Combine(root,"Board.md");
        File.WriteAllText(file,noTitle);
        var store=new NoteStore(root);
        var n=store.Notes.Single();
        Check(n.Markdown==noTitle && n.Title=="Board","Markdown without a heading keeps its exact source");
        n.Body=n.Body.Replace("[ ]","[x]");
        store.Save(n);
        Check(File.ReadAllText(file)==noTitle.Replace("[ ]","[x]"),"Editing a task preserves front matter, CRLF and no final newline");
        store.SaveMarkdown(n,"# New title\n\n## Project\n\n- [x] Ship\n");
        Check(!File.Exists(file) && Path.GetFileName(store.PathFor(n))=="New title.md" &&
            n.Body=="## Project\n\n- [x] Ship","Source heading renames the Markdown file and updates formatted content");
        store.SaveMarkdown(n,"# New title\n\n## Project\n\n- [x] Ship");
        Check(File.ReadAllText(store.PathFor(n)).EndsWith("Ship"),"Source-only newline edits are saved");
        store.SaveMarkdown(n,"# New title");
        Check(n.Body.Length==0 && File.ReadAllText(store.PathFor(n))=="# New title","Title-only source retained");
        n.Body="Hello";
        store.Save(n);
        Check(File.ReadAllText(store.PathFor(n)).ReplaceLineEndings("\n")=="# New title\n\nHello","Formatted body after a title-only document");
        store.SaveMarkdown(n,"");
        Check(n.Markdown=="" && File.ReadAllText(store.PathFor(n))=="","An empty Markdown file stays empty");
        var sub=store.CreateFolder("Plans");
        store.MoveTo(n,sub);
        const string raw="# Plan\n\n- [ ] Ship\n\n    More detail\n\n> Keep\n\n|a|b|\n|-|-|\n|1|2|\n";
        store.SaveMarkdown(n,raw);
        var again=new NoteStore(root);
        Check(again.Notes.Single().Markdown==raw && File.ReadAllText(Path.Combine(root,"Plans","Plan.md"))==raw,
            "Exact Markdown survives a move, heading change and relaunch");
        CheckMarkdownOnly(root);
    }

    [STAThread]
    public static void Main(string[] args)
    {
        string scratch=Path.Combine(AppContext.BaseDirectory,"test-"+Guid.NewGuid().ToString("N"));
        string root=Path.Combine(scratch,"My library β");
        var store=new NoteStore(root);
        Check(store.Notes.Count==5,"Five sample notes on first run");
        var launch=store.Notes.First();
        Check(store.SelectedId==launch.Id && launch.Title=="Launch notes","Selected example opens first");
        Check(launch.Created.DayOfWeek==DayOfWeek.Thursday && launch.Created.Day==14,"Creation date");
        Check(launch.Body.Split('\n').Count(l=>l.StartsWith("- ["))==5,"Five checklist items");
        Check(launch.Body.Split('\n').Count(l=>l.StartsWith("- [x]"))==2,"Two completed items");
        Check(launch.Body.Contains("## Announcement draft"),"Draft heading is present");
        var note=store.Create();
        note.Title="Planning 🎉";
        note.Body="## Next steps\n\n- [x] Test\n- [ ] Review\n\nFirst line\nSecond line\n";
        note.Favorite=true;
        store.ZoomPercent=115;
        store.SpellCheck=true;
        store.LightMode=true;
        store.Corners=WindowCorners.Slight;
        store.Save(note);
        var saved=store.PathFor(note);
        Check(File.Exists(saved) && Path.GetFileName(saved)=="Planning 🎉.md","Readable Markdown file with Unicode title");
        Check(!File.Exists(Path.Combine(root,"Untitled.md")),"Rename moves the old file");
        Check(File.ReadAllText(saved)=="# Planning 🎉\n\n"+note.Body+"\n","Plain text round-trip");
        store=new(root);
        var copy=store.Notes.Single(n=>n.Id==note.Id);
        Check(store.Notes.Count==6 && store.SelectedId==copy.Id,"Session and identity survive restart");
        Check(copy.Body==note.Body && copy.Favorite,"Multiline body and favorite persist");
        Check(store.ZoomPercent==115 && store.SpellCheck,"Display preferences persist");
        Check(store.LightMode && store.Corners==WindowCorners.Slight,"Theme and window corners persist");
        var other=store.Create(copy.Title);
        Check(store.PathFor(other)!=saved && File.ReadAllText(saved).Contains("Next steps"),"Duplicate titles preserve both files");
        store.Trash(copy);
        Check(copy.Trashed && !File.Exists(saved) && File.Exists(store.PathFor(copy)),"Trash is reversible");
        store=new(root);
        copy=store.Notes.Single(n=>n.Id==note.Id);
        Check(copy.Trashed && copy.Body==note.Body,"Trashed notes survive restart");
        store.Restore(copy);
        Check(!copy.Trashed && File.Exists(saved) && copy.Favorite,"Restoring preserves contents and favorite");
        foreach(string name in new[]{"CON","LPT9","..\\..\\test","a|b : <x>?./","  padded name  ","...","One\nTwo",new string('A',240)})
        {
            var n=store.Create(name);
            Check(Path.GetDirectoryName(store.PathFor(n))==root && File.Exists(store.PathFor(n)),"Reserved or unsafe filename stays inside library");
        }
        File.AppendAllText(saved,"Outside edit");
        File.SetLastWriteTimeUtc(saved,DateTime.UtcNow.AddSeconds(-4));
        copy.Body+="\nLocal edit";
        bool refused=false;
        try{ store.Save(copy); }catch(IOException){refused=true;}
        Check(refused && File.ReadAllText(saved).EndsWith("Outside edit"),"External edits are protected");
        store=new(root);
        foreach (var n in store.Notes.Where(n=>!n.Trashed).ToList()) store.Trash(n);
        store=new(root);
        Check(store.Notes.All(n=>n.Trashed) && store.SelectedId=="","Empty notebook never recreates examples");
        var original=store.Notes.Count;
        string state=root+".state";
        string preferences=Path.Combine(state,"preferences.json");
        Check(File.Exists(preferences),"New preferences are stored beside the library");
        File.WriteAllText(preferences,"{");
        store=new(root);
        Check(store.Notes.Count==original && store.Notes.All(n=>n.Trashed) &&
            File.ReadAllText(Directory.EnumerateFiles(state,"preferences.json.*.bak").Single())=="{",
            "Damaged preferences are backed up outside the library without losing notes");
        CheckMarkdownOnly(root);
        TestMigration(Path.Combine(scratch,"Legacy"));
        TestFolders(Path.Combine(scratch,"Folders"));
        TestSource(Path.Combine(scratch,"Raw"));
        TestLiveChanges(Path.Combine(scratch,"Live"));
        TestUnreadUpdates(Path.Combine(scratch,"Unread"));
        TestNewNotes(Path.Combine(scratch,"New notes"));
        TestImport(scratch);
        TestTemplates(Path.Combine(scratch,"Templates"));
        Check(!Directory.EnumerateFiles(scratch,"*.tmp",SearchOption.AllDirectories).Any(),"No abandoned save files");
        string install=Path.Combine(scratch,"Programs β");
        string desktop=Path.Combine(scratch,"Test desktop");
        string start=Path.Combine(scratch,"Menu");
        string exe=args.Length==1 ? Path.GetFullPath(args[0]) : Environment.ProcessPath!;
        string target=Distribution.Install(exe,install,start,desktop);
        Check(File.Exists(target) && new FileInfo(target).Length==new FileInfo(exe).Length,"Complete installer copy");
        Check(File.Exists(Path.Combine(start,"ContextLeaf.lnk")) && File.Exists(Path.Combine(desktop,"ContextLeaf.lnk")),"Start and desktop shortcuts in isolated folders");
        Check(Distribution.Install(exe,install,start,desktop)==target,"Safe repeat install");
        var foreign=Path.Combine(scratch,"Other");
        Directory.CreateDirectory(foreign);
        var existing=Path.Combine(foreign,"ContextLeaf.exe");
        File.WriteAllText(existing,"previous");
        refused=false;
        try{ Distribution.Install(exe,foreign,start,desktop); }catch(IOException){refused=true;}
        Check(refused && File.ReadAllText(existing)=="previous","Unrelated files stay untouched");
        Check(Distribution.IsSetup("ContextLeafSetup (1).exe") && !Distribution.IsSetup("ContextLeaf.exe"),"Installer and installed app launch in separate modes");
        Console.WriteLine($"Passed {checks} file and setup checks");
    }
}
