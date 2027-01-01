<h1 align="center"><img src="docs/icon.png" width="48" height="48" alt=""><br>ContextLeaf</h1>

<p align="center">A local Markdown notebook for Windows, from everyday lists to long-running software projects.</p>

<p align="center">
  <a href="https://github.com/NicolasSolley/ContextLeaf/releases/latest/download/ContextLeafSetup.exe"><strong>Download ContextLeaf for Windows</strong></a><br>
  <sub>Windows 10 or 11 · x64 · Unsigned preview · Includes the .NET runtime</sub>
</p>

![ContextLeaf showing a project checklist with links, emoji and editable tasks](docs/screenshots/overview.png)

## Get started

1. [Download ContextLeafSetup.exe](https://github.com/NicolasSolley/ContextLeaf/releases/latest/download/ContextLeafSetup.exe).
2. Run it and select **Install & open**.
3. Press **Ctrl+N** for a new note, or **Ctrl+O** to import one or more Markdown files.

Notes save automatically as ordinary `.md` files. **Settings → Open folder** shows where they live. No account or API key is required.

[All 28 screenshots](docs/gallery.md) · [User guide](docs/guide.md) · [Build from source](docs/guide.md#build-locally) · [Releases and checksums](https://github.com/NicolasSolley/ContextLeaf/releases)

## One folder for a project

A long chat makes it hard to find the last decision or see which tasks still need testing. Keep the project notes in a folder that you and your tools can both read. When a teammate or agent edits a file, ContextLeaf shows the changes while you read. Click a mark beside the scrollbar to jump to an update.

![A project spec beside a checklist, with a decision waiting for approval and separate testing and completed tasks](docs/screenshots/spec-and-checklist.png)

### Give an AI the folder

1. In the sidebar, open the folder’s **…** menu and choose **Copy agent prompt**. To use the entire workspace, choose **+ → Copy agent prompt** beside Projects.
2. Paste the instructions into your project or chat. The folder path is filled in. The [general prompt](docs/templates/agent-instructions.md) leaves filenames and the format up to you and your agent.
3. Give the agent access to that folder if you want it to save changes. In a new session, ask it to read the relevant notes before continuing.

This works with file-capable tools such as Codex, Claude or ChatGPT when they can reach the folder. Pasting a path alone grants no access. For a chat that only accepts attachments, attach the notes you want to share and save the revised files yourself. ContextLeaf has no built-in AI connection.

### When a project gets bigger

Open **Templates** to browse 13 examples with copyable prompts. Two work particularly well together.

- **Project spec** records who the work is for, what’s in scope and how to check the result. Its [agent prompt](docs/templates/project-spec-prompt.md) asks the agent to review it after each task and update it when decisions change. [Blank spec](docs/templates/project-spec.md) · [Example](docs/templates/project-spec-example.md)
- **Project checklist** tracks what needs a decision, what’s being built, what’s in testing and what’s actually delivered. Its prompt asks for a saved update after every task. Match requirement IDs across the two notes so each task points back to a goal.

Choose **Use template**, pick a folder or **Unfiled notes**, then select **Start note**. Once it has a title, **Ctrl+Shift+C** copies the file path. Send that path with the template’s **Agent prompt** when you want help with that particular note.

| Template gallery | Live changes |
| --- | --- |
| [![Thirteen template cards](docs/screenshots/templates.png)](docs/screenshots/templates.png) | [![External changes highlighted in the note and beside the scrollbar](docs/screenshots/live-edits.png)](docs/screenshots/live-edits.png) |

## Everyday notes

Keep a journal, plan a trip or make a shopping list. Check off an item and the text stays readable. Search across folders, star notes you come back to and drag up to four notes into view together. **Ctrl+E** switches between the formatted note and Markdown source. Use **−** and **+** in the bottom right to [adjust the zoom](docs/gallery.md#note-zoom). Click the percentage to reset it to **100%**.

Import several `.md` or `.markdown` files with **Ctrl+O** or drag them from Explorer onto a folder. ContextLeaf copies the notes, keeps the originals and numbers duplicate filenames. [How importing works](docs/guide.md#bring-in-existing-files)

| Import a batch | Write in light mode |
| --- | --- |
| [![Dinner ideas and garden notes imported together](docs/screenshots/import.png)](docs/screenshots/import.png) | [![Field notes in the light theme](docs/screenshots/light-note.png)](docs/screenshots/light-note.png) |

For two people on a private network or VPN, [share one live note](docs/guide.md#edit-with-a-second-person). Sharing is off until you start a session.
