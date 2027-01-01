# ContextLeaf user guide

[Home](../README.md) · [Screenshot gallery](gallery.md)

ContextLeaf is a Markdown notebook for Windows. Keep project checklists in local `.md` files, work on notes side by side, and see what changed when a teammate or coding agent updates a file.

![A formatted release checklist in ContextLeaf with the sample Trail Atlas project open](screenshots/overview.png)

| Markdown source | Split view | Live edits |
| --- | --- | --- |
| [![The same checklist with syntax highlighting and line numbers](screenshots/markdown.png)](screenshots/markdown.png) | [![The checklist and field notes open side by side](screenshots/split-view.png)](screenshots/split-view.png) | [![A changed line highlighted in green with more changes marked beside the scrollbar](screenshots/live-edits.png)](screenshots/live-edits.png) |

## Get started

To run from source, [build ContextLeaf locally](#build-locally). If you have **ContextLeafSetup.exe**, run it and choose **Install & open**. The installer includes its own runtime and works with 64-bit Windows 10 and 11. This preview is unsigned.

The five examples are yours to edit or move to Trash. Choose **+** beside Projects and select **New note**, or press **Ctrl+N** to create one in the current folder. **Ctrl+F** searches note titles, filenames, contents and folder paths.

Type a title over the **Untitled** hint. Press **Enter** to start writing or **Esc** to close an empty draft. The first named autosave creates the Markdown file. New folders also need a name.

Click the panel icon beside ContextLeaf or press **Ctrl+\** to hide the entire sidebar. The icon stays in the top left so you can bring the sidebar back. Searching with **Ctrl+F** also reveals it.

## Bring in existing files

Choose **Projects → + → Import Markdown…** for Unfiled notes. Use a folder’s **…** menu to import there, or press **Ctrl+O** for the current folder. Select several files with **Ctrl** or **Shift**. You can also drag files from Explorer onto a folder, a note in the sidebar or an open editor pane.

ContextLeaf imports the text of each `.md` or `.markdown` file into its own `.md` file. Originals stay where they are. A name collision creates a numbered copy such as `Ideas (2).md`. A file already openable in the library stays in place. The first note opens and the summary reports skipped files. Click **Details** to see why. Linked pictures and other attachments stay in their original locations. Relative links may need updating.

## Point an agent at your notes

Open a folder’s **…** menu and choose **Copy agent prompt**. From **Templates**, the same button uses the folder of the note you were viewing. The Projects **+** menu always uses the library root. Hover over the Templates button to check the destination. The [general prompt](templates/agent-instructions.md) includes the path on your computer. It omits the contents and names of your notes. Review it before sharing, especially if the path contains a personal username.

Paste this prompt into the instructions for your project or a chat with an agent that has permission to edit that folder. The agent can use whatever Markdown structure fits. File access is separate from the prompt. If your agent runs elsewhere, share a copy of the relevant files and save the revised Markdown yourself. ContextLeaf does not send your notes to an AI service.

For a more specific workflow, choose the **Project spec** template to [define requirements](templates/project-spec.md), [see a sample](templates/project-spec-example.md) or [get the full prompt](templates/project-spec-prompt.md). Pair it with the **Project checklist** to track implementation and testing. Copy each saved note’s path with **Ctrl+Shift+C** and give it to the agent with the corresponding template prompt.

## Appearance

Open **Settings** with **Ctrl+,** and choose **Light** or **Dark**. The change applies immediately to open notes, menus and Markdown highlighting. On Windows 11, **Window corners** offers **Square**, **Slight** and **Round** for restored windows. Windows controls the corners when you maximize or snap the app. Both preferences are saved locally.

| Light mode | Markdown in light mode |
| --- | --- |
| [![Field notes with links, a checklist and emoji](screenshots/light-note.png)](screenshots/light-note.png) | [![Field notes in the light Markdown editor](screenshots/light-markdown.png)](screenshots/light-markdown.png) |

## Tabs

Open a note to add it to the tab strip. Selecting the same note again returns to its tab. Use **Ctrl+Tab** or **Ctrl+Shift+Tab** to switch. Click **×**, middle-click a tab or press **Ctrl+W** to close it. Right-click a tab for **Close other tabs** and **Close all tabs**. **Ctrl+Shift+W** closes every tab. Closing saves your edits and keeps the files in the library. The open tabs and last active note are restored on restart, including an empty workspace if you closed them all.

Drag a tab along the strip to rearrange it. A blue line marks where it will land. ContextLeaf remembers the order when it restarts. Press **Ctrl+Shift+T** or choose **Reopen closed tab** in the tab menu to bring back a saved note. The last 20 closed tabs are available until you exit. If you closed every tab, right-click the empty workspace to reopen one.

The active tab title stays visible and its **×** stays available. Use **Alt+Left** or **Alt+Right** to revisit notes and pages during a session. Navigation history clears when you exit.

## Templates

Choose **Templates** under Favorites. Each card shows what the template is for and a line from its example. Click anywhere on the card to read the full note. **Esc** or **‹ Templates** takes you back to the gallery.

![Template cards with example lines for project planning, testing, and field notes](screenshots/templates.png)

Select **Use template** and choose **Unfiled notes** or a project folder. No location is selected in advance. Select **Start note** to open a draft with blank fields, then give it a title to save it. You can also choose **New folder**, or select a parent and choose **New subfolder**. **Cancel** returns to the preview without creating a note.

To work with an agent, choose **Agent prompt** and **Copy prompt**. Send it to the agent along with your note’s path. Each prompt asks the agent to save updates after every task. The project checklist includes the current and next builds, an update time and a key for seven emoji statuses.

## Two views of the same file

Emoji in your note, tabs, sidebar, folder names and search results use the Windows emoji font. Color depends on the glyphs available on your computer.

Use the eye for a formatted, editable note. Use **</>** for its complete Markdown source, including the title. **Ctrl+E** switches views. Both autosave to the same file. The line numbers appear only in the editor.

In the formatted view, drag from the title through the body or start below the last line and drag up. You can start in either side margin. To copy the whole note, click in the body and press **Ctrl+A**, then **Ctrl+C**. The copy includes the title and preserves checkbox markers such as `[x]`. To copy the exact Markdown, switch to the source view first.

Use the copy icon next to the view switch or press **Ctrl+Shift+C** to copy the full path of the active Markdown file. If you just renamed a note, the app saves it first.

In formatted view, click a local picture link to preview the image. The picture opens inside the note’s pane. Click the picture to switch between fitting the window and full size. Click the note name beside the picture to return to your place. The **×** beside the picture closes the preview. A link to another Markdown file in your library opens that note. Web links open in your default browser.

Scroll with the mouse wheel in either view. Each notch moves about four lines of Markdown at the default Windows wheel setting. Use **−** or **+** in the bottom right to zoom out or in. Click the percentage to return to **100%**. You can also use **Ctrl+wheel**. All open notes share the same zoom level, and ContextLeaf remembers it when you reopen the app.

Middle-click in a scrollable area. Scrolling begins as soon as you move up or down. Move farther from the marker to scroll faster, or return to its center to pause. Click again or press **Esc** to stop. Another middle-click starts scrolling again, even if you move the mouse during the click. For temporary scrolling, hold the wheel button for at least 0.4 seconds while moving, then release to stop.

Markdown view highlights headings, list and task markers, emphasis, inline code, links, quotes and table separators. Fenced code blocks have basic highlighting for common keywords, strings, numbers and comments. Wrapped lines share one line number. Highlighting does not change the file.

The formatted view supports headings, checklists, bullets, bold, italics, inline code, code blocks and short link labels. Hover over a link label to see the destination. Use source view to change the destination or edit complex syntax. You can still find creation dates in **Note details**.

Clicking a checkbox toggles `- [ ]` and `- [x]`. The sentence keeps its color and formatting. The project checklist prompt asks agents to preserve your checked ideas and track delivery separately.

## Organize notes

**All notes** brings the most recently edited notes to the top across all projects and shows the time of the last edit. Unfiled notes also appear in order of most recent edit. Each folder takes the date of the most recently edited note inside it, including notes in subfolders. Opening a note does not move it up the list.

Click a note in the sidebar, then use **↑** and **↓** to browse. **→** expands a folder or puts the cursor in a note. **←** moves to the parent folder or collapses an expanded folder. While editing, **Esc** returns to the sidebar. Empty folders show **Empty** even when collapsed.

Choose **+** beside Projects and select **New folder**. Inside a folder, choose **… → New subfolder** or press **Ctrl+Shift+N**. The dialog shows the parent path. Each folder lists its own notes first, followed by its subfolders. The line on the left groups items under their parent. Drag a note onto a folder, or right-click it and choose **Move to folder**. Choose Projects to move it back to the top level.

The toolbar shows the immediate folder name beside the tabs. Hover over the name to see the full folder path. Unfiled notes have no folder label.

Beside **+**, the double chevrons point up for **Collapse all** and down for **Expand all**. Both actions include nested folders. While your pointer is over the list, ContextLeaf waits to reorder folders and unfiled notes. Edit indicators still update immediately.

**Unfiled notes** shows the first 10 notes outside folders. **Show all** tells you how many more notes you can reveal. Click it to scroll through the rest or **Show less** to collapse the list. Search includes the whole library. Results highlight matches and show a short excerpt with the folder path. Hover over a long name to see the complete name and folder path.

To select several notes, hold **Ctrl** while clicking, or right-click a note and choose **Select notes**. **Shift+click** selects a range. Use the trash icon or **Delete** to move the group to Trash. **Undo** restores the group. **Esc** cancels selection.

## Work in several panes

Drag a note from the sidebar or the tab strip to the left or right edge of the editor to open two notes side by side. Drop near the middle of the top or bottom edge to stack them. A corner opens a grid. The blue preview shows the destination before you release.

Drag a third or fourth note into the grid. You can keep a pane blank or use its **+** to open a note. Drag pane headers to rearrange notes. The diagonal arrows return to a single pane. The small **×** closes a pane and keeps its note in the library.

Each pane scrolls and saves independently. Click a pane to use the toolbar or **Ctrl+E** on that note. The layout lasts for the current session. On restart, ContextLeaf opens the last active note.

## Your files

Choose **Settings → Open folder** to see the library. Notes are ordinary UTF-8 Markdown files under `%LOCALAPPDATA%\ContextLeaf\Library`. A leading `# Title` names the note. Deleted notes stay in `.trash` as Markdown and can be restored from Settings. The sibling folder `Library.state` holds preferences, favorites and note order. Back up both folders to keep everything.

ContextLeaf watches your library for new and edited Markdown files while it is open. An AI tool can edit the same file you’re viewing. A blue dot shows your own writing and autosave activity. A green dot stays beside an updated note in Projects or Unfiled notes until you open it. Parent folders keep their dots until you open every updated note inside them, even in subfolders. Expanding a folder leaves its updates unread. Click the activity message to jump to the note. ContextLeaf cannot identify the program that wrote a file.

For updates received while ContextLeaf is running, unread line positions survive an app restart. Opening the note clears its dot. Each changed line stays highlighted for 27 seconds, then fades over 0.8 seconds. Once a line has been in view for a total of one second, its timer keeps running while you scroll through the note. Lines you skip stay marked until you look at them. Switching tabs, minimizing the window or working in another app pauses the timers. Editing a line yourself clears its highlight. Once you open the note, closing its tab ends the review.

Slim marks beside the scrollbar show where changes are waiting. Hover for a preview or click to jump there without moving the caret. Nearby changes can share a mark. Click it again to reach the next group further down the page.

An external file write is labeled **External edit**. For a live session, each person can enter an optional display name visible to the other person. Without names the labels are **Host** and **Guest**. These names are self-reported. Note details shows the source of the last edit when known.

ContextLeaf combines independent edits when it can. When changes overlap, the external file stays in place and your copy goes to **Local drafts**. Choose **Compare** to see both side by side.

## Edit with a second person

Both computers need this version of ContextLeaf and a private IPv4 network or VPN where they can reach each other. Sharing starts off. Each session covers one note in a separate Markdown editor.

1. Right-click a note and choose **Share live…**. Choose the network address your guest can reach, then **Start sharing**.
2. Choose **Copy invite** and give the code privately to the person you want to edit with. The first person to redeem it can edit the note. The invite expires in ten minutes or when you stop sharing.
3. On the other computer, choose **+** beside Projects, then **Join live note…**. Paste the code and choose **Join**.
4. Each person sees the other cursor. Changes save to the host's file. Wait for **Saved on host** before leaving. If you lose the connection with unconfirmed edits, check **Local drafts** on the guest computer.

The host can end the session at any time. Start another session to reconnect. No relay service is included. A firewall that blocks direct connections can prevent joining. The live editor accepts notes up to 262,144 characters. Incompatible changes are preserved as local copies for review.

## Build locally

Install the .NET 10 SDK for Windows. To launch the app directly, run this command in PowerShell from the repository root.

```powershell
dotnet run --project src/Notes.csproj
```

To run the tests and build the installer, use the build script.

```powershell
.\build.ps1
```

The build script tests the storage and installer in a temporary profile. It produces **build\ContextLeaf.exe** and **build\ContextLeafSetup.exe**. Keep the setup filename when sharing the installer.

To remove the app, close ContextLeaf, remove its shortcuts, and delete the **ContextLeaf** program folder under %LOCALAPPDATA%\Programs. The library stays in its own folder.
