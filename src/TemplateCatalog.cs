using System.IO;

namespace Notes;

// Only the starter goes into a new draft. Examples are read-only, and prompts
// describe the layout without passing along the example's names or results.
internal sealed record NoteTemplate(string Name, string Icon, string Tint, string Purpose,
    string Sample, string Example, string Starter, string Instructions = "", string? CustomPrompt = null)
{
    // Shared Markdown keeps the example and the copied instructions in sync.
    private const string ChecklistKey = """
        ## What the emojis mean

        - ⚠️ **NEEDS APPROVAL** = waiting for your yes
        - 📝 **TODO** = not started
        - 🚧 **DEV** = being built
        - 🔨 **TESTING** = built, being checked
        - ✅ **DONE** = in your exe
        - ⏳ **LATER** = not now
        - ❌ **NO** = you said no
        """;

    private const string ChecklistExample = $"""
        # Trail Atlas · Project checklist

        **Current build** Trail Atlas 1.3 includes online maps and bookmarks.

        **Next build** Version 1.4 adds offline maps. The restart test is still open.

        **Updated** April 8 · 14:30

        {ChecklistKey}

        ## ⚠️ NEEDS APPROVAL

        - [ ] 1. ⚠️ **Data use** Allow updates on cellular networks or only on Wi-Fi?

        ## 🔨 TESTING

        - [ ] 2. 🔨 **R1 · Offline maps** Saved routes open in airplane mode. Repeat after restarting the app.

        ## 📝 TODO

        - [ ] 3. 📝 **R2 · Retry** Keep the previous map when a download stops.

        ## ✅ DONE, in your exe

        - [x] 4. ✅ **Bookmarks** Verified in the 1.3 release on two devices.

        ## ⏳ LATER

        - [ ] 5. ⏳ **Sharing** Send a route to another hiker.

        ## 🎒 FOR YOU TO TRY

        - [ ] Save Cedar Ridge, turn on airplane mode, restart and check the water stop.

        ## Notes

        - R1 and R2 refer to the project spec.
        """;

    private const string ChecklistPrompt = $"""
        Maintain one Markdown project checklist at the path I give you. Ask for the path if it’s missing. Read the existing file first. If it’s new, create it at the agreed path.

        After EVERY task, update and save its status in this same .md file before starting the next task or reporting completion. Also update it when work starts, stalls or needs a decision. Reread before each write, preserve other people’s edits and verify the save. If you can’t save, tell me immediately and give me the exact update.

        If I provide a project spec, read it before each task. Use its requirement IDs in the checklist. Record implementation gaps here. Keep the spec current when decisions change, and never weaken acceptance checks just to mark work complete.

        Start with the project name and checklist number, then summarize the current and next builds. Refresh the Updated line with the local date and time on each save. Put the full emoji key just below that line, before the first task. Use this Markdown layout and replace the placeholders with real project details.

        # [Project name]: checklist [number]

        **Your exe right now:** [Current version, date and what’s included.]

        **The next exe:** [What’s being built or checked and what’s still waiting.]

        **Updated:** [YYYY-MM-DD, HH:mm]

        {ChecklistKey}

        ## ⚠️ NEEDS APPROVAL

        Nothing right now.

        ## 🔨 TESTING

        - [ ] 56. 🔨 **TESTING:** **[Feature]:** [What changed and what still needs checking.]

        ## ⏳ LATER

        - [ ] 72. ⏳ **LATER:** **[Feature]:** [What’s deferred and when to revisit it.]

        ## ✅ DONE, in your exe

        - [x] 54. ✅ **DONE:** **[Feature]:** [Which delivered build contains it and how it was verified.]

        ## 🎮 FOR YOU TO TRY

        - [ ] **[Feature]:** [A quick test I can do and the expected result.]

        ## Notes

        - [Decisions, constraints and useful links.]

        Keep each task’s original number. Assign new requests the next unused number. Move tasks between sections as their status changes, updating the emoji and bold label on the same line. Add 📝 TODO, 🚧 DEV and ❌ NO sections as needed. Keep approval questions on hold until I say yes. Leave declined requests alone unless I reopen them.

        Use native Markdown checkboxes, one per line. To check or uncheck an item, change only the marker between `- [ ]` and `- [x]`. Keep the wording, links and formatting intact. Never add strikethrough or wrap text in double tildes.

        For lists of ideas I can choose from, start new options unchecked. Preserve my selections and let me tick the boxes myself. A check on an idea means I want it. Wait for my go-ahead, then work only on the selected ideas. Track delivery separately.

        For delivery tasks, keep unverified changes unchecked under 🔨 TESTING. Use [x] and ✅ DONE only after verifying that the change is in my delivered build. Never invent test results. Keep the two summaries current and use “Nothing right now.” for an empty approval section. Keep a short reminder in Notes to save after every task.

        The numbers above are examples. For projects without an executable, use the actual deliverable’s name throughout the summary, key and headings. Keep the project’s own terms and existing emoji choices.
        """;

    public string Prompt => CustomPrompt ?? $"""
        Maintain a Markdown note for my project at the path I give you. Ask for the path if it’s missing. Read the current file first and preserve my edits, links and selections.

        {Instructions}

        Use this layout with my project details. Replace the bracketed hints with real information. Leave unknowns open and never invent results.

        # [Title]

        {Starter}

        After EVERY task, reread the file and save the new status or findings in this same .md file before moving on. Verify the save. Tell me if you can’t update it. When checking an item, change only the marker from - [ ] to - [x]. Never add strikethrough.
        """;

    // The files readers can copy from GitHub ship inside the offline app as well.
    private static string Spec(string suffix = "") => Resource($"project-spec{suffix}");

    internal static string AgentInstructions(NoteStore store, NoteFolder folder) =>
        Resource("agent-instructions").Replace("[notes folder]",store.FolderPath(folder));

    private static string Resource(string stem)
    {
        string name = $"Templates.{stem}.md";
        using var input = typeof(NoteTemplate).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"Missing template resource {name}.");
        using var reader = new StreamReader(input);
        return reader.ReadToEnd().ReplaceLineEndings("\n").TrimEnd();
    }

    internal static NoteTemplate[] Catalog()
    {
        static string Sample(string name) => $"# {name}\n\n" + SampleNotes.Examples.First(n => n.Title == name).Body;
        const string blue = "Blue", mint = "Mint", gold = "Gold", lilac = "Lilac";

        return [
            new("Project spec", "\uE8A5", blue, "Give your agent the goal, scope and checks for a finished project.",
                "Hikers can open a saved trail", Spec("-example"), Spec().Split('\n', 3)[2],
                CustomPrompt: Spec("-prompt")),

            new("Project checklist", "\uE9D5", mint, "Track requests, approvals and verified work with your agent.",
                "Saved routes open in airplane mode", ChecklistExample,
                $"""
                **Current build:** [Version and delivered changes]

                **Next build:** [Work in progress]

                **Updated:** [Date and time]

                {ChecklistKey}

                ## ⚠️ NEEDS APPROVAL

                Nothing right now.

                ## 📝 TODO

                - [ ] 1. 📝 **TODO:** [First task]

                ## 🔨 TESTING

                ## ⏳ LATER

                ## ✅ DONE, in your exe

                ## 🎮 FOR YOU TO TRY

                - [ ] [What to check]

                ## Notes

                - Save the status after every task.
                """, CustomPrompt: ChecklistPrompt),

            new("Release checklist", "\uE7C1", blue, "Check what’s ready and what still needs a field test before launch.",
                "Check the elevation profile",
                """
                # Release checklist

                **Trail Atlas** · Spring edition · Version 1.4

                A pocket guide to the north coast. This week we’re testing the offline maps on Cedar Ridge.

                ## Ready for the field

                - [x] Export contour lines for all six routes.
                - [x] Add water stops and shelters to the map legend.
                - [x] Check the elevation profile against the GPS track.

                ## On the trail

                - [ ] 🧭 **Navigation** Walk the west fork with the phone in airplane mode.
                - [ ] 🌲 **Cedar Ridge** Photograph the new sign at the trailhead.
                - [ ] 📷 **Mirror Lake** Pick a cover photo for the route card.
                - [ ] 🥾 **Accessibility** Measure the steps at the footbridge.

                ## Before we publish

                Compare the route distances with the field notes. Keep the printed guide and the offline map on the same revision.

                - [ ] Update the distances in routes.csv.
                - [ ] Send the proof to the trail crew.
                """,
                """
                **Release** [Project and version]

                [What this release should deliver]

                ## Ready to test

                - [ ] [Prerequisite]

                ## In the field

                - [ ] **[Feature]** [Test and expected result]

                ## Before we publish

                - [ ] [Final check]
                """, "Group the release checks by stage. Record the build tested and any blockers. Check a task only after verifying it."),

            new("Ideas", "\uEA80", gold, "Collect options and tick the ones you want to explore.",
                "Test the paper with a fountain pen", Sample("Ideas"),
                """
                ## From the sketchbook

                [An idea worth exploring]

                ## Things to try

                - [ ] [First option]
                - [ ] [Another option]
                """, "Give each idea a short, concrete description. Leave new ideas unchecked. Only I choose options. Wait for my go-ahead before acting on selected ideas and track delivery separately."),

            new("Roadmap", "\uE81D", lilac, "Plan the next milestone and keep later ideas in sight.",
                "Publish the care guide", Sample("Roadmap"),
                """
                ## This month

                - [ ] [Milestone]
                - [ ] [How we’ll measure it]

                ## Up next

                [Next priority and what it depends on]
                """, "Separate committed milestones from future possibilities. Keep priorities in the agreed order. Include one measurable outcome per milestone."),

            new("Bug report", "\uEBE8", gold, "Record how to reproduce a bug and verify the fix.",
                "Switch to Markdown twice",
                """
                # Map jumps on reopen

                **Build** Trail Atlas 1.4 on Windows 11

                ## Steps to reproduce

                - Open the route guide and scroll to Mirror Lake.
                - Switch to Markdown twice, returning to the guide each time.

                ## Expected

                The same section stays in view.

                ## Actual

                The guide jumps back to the first route.

                ## Verify the fix

                - [ ] Repeat the steps on a long route.
                - [ ] Try again with the sidebar hidden.
                """,
                """
                **Build** [Version and environment]

                ## Steps to reproduce

                - [Starting state]
                - [Trigger]

                ## Expected

                [What should happen]

                ## Actual

                [What happened instead]

                ## Verify the fix

                - [ ] [Repeatable check]
                """, "Keep reproduction steps in order. Separate observed behavior from suspected causes. Include a specific regression test and report the build and result when tested."),

            new("Agent handoff", "\uE8AB", mint, "Give the next agent the context and the first thing to do.",
                "Run the offline test",
                """
                # Offline maps handoff

                **Goal** Open the route guide without a connection.

                ## Where we left off

                - [x] Saved the tiles for Cedar Ridge.
                - [ ] Run the offline test at Mirror Lake.

                ## Files to open

                - **routes.csv** lists the routes in the release.
                - **field-notes.md** has the latest checks.

                ## Next step

                Open Mirror Lake in airplane mode and record any missing tiles. Keep the existing route names.
                """,
                """
                **Goal** [Desired outcome]

                ## Where we left off

                - [ ] [Work still open]

                ## Files to open

                - [Path and why it matters]

                ## Next step

                [First action and any constraints]
                """, "Write for an agent starting a fresh session. Include verified progress, remaining work, relevant paths, decisions to preserve and one specific next step."),

            new("Design review", "\uE790", blue, "Turn feedback on a design into a short list of edits.",
                "Check the mobile crop", Sample("Design review"),
                """
                ## [Screen or feature]

                [What works and what’s getting in the way]

                ## Next pass

                - [ ] [Change to try]
                """, "Organize feedback by screen. Pair each issue with a specific change and a way to evaluate it. Keep suggestions separate from approved work."),

            new("Test plan", "\uE73A", mint, "List expected results and keep failed checks easy to find.",
                "Open a saved route offline",
                """
                # Offline test plan

                **Build** Trail Atlas 1.4 · Windows 11

                ## Checks

                - [x] Open a saved route offline. The map and labels appear.
                - [ ] Zoom in twice. Every tile stays visible.
                - [ ] Reopen the app. The last route is still selected.

                ## Findings

                - **Zoom** Two tiles are missing above the lake. Retest after the next export.
                """,
                """
                **Build** [Version and environment]

                ## Checks

                - [ ] [Action and expected result]

                ## Findings

                - [Failed check, actual result and retest plan]
                """, "Write repeatable tests with expected results. Check only tests that actually passed. Distinguish failures from tests that haven’t run, and keep evidence for retesting."),

            new("Release calendar", "\uE787", lilac, "Schedule key dates, release times and follow-ups.",
                "Open the store at 9 AM", Sample("Release calendar"),
                """
                ## [First date]

                [Time, event and owner]

                ## [Follow-up date]

                [Next event and owner]
                """, "Use one heading per date in chronological order. Include confirmed times, time zones and owners when known. Leave tentative dates clearly marked."),

            new("Launch notes", "\uE789", gold, "Keep the final launch tasks and announcement together.",
                "Review the checkout flow", Sample("Launch notes"),
                """
                ## Before we go live

                - [ ] [Final check]
                - [ ] [Approval]

                ## Announcement draft

                [What’s new, who it helps and where to find it]
                """, "List the launch blockers first. Write a short announcement using confirmed features only. Keep it in draft form until I approve it."),

            new("Field notes", "\uE70F", mint, "Log observations from a visit and flag what to check next.",
                "Save the GPS track",
                """
                # Field notes

                **Cedar Ridge** · Saturday · 8.4 km

                ## West fork

                The trail splits just after the second switchback. Take the narrow path on the left, past the old cedar.

                - The new sign is visible from both directions.
                - GPS stayed within 6 m of the track under the trees.
                - The route opened offline on both phones.

                ## Footbridge

                We counted **four steps** on the north approach. The ramp on the south side ends at a gravel path.

                ## Follow-up

                - [x] Save the GPS track.
                - [ ] Add the bridge photo to the guide.
                - [ ] Check the alternate route after rain.
                """,
                """
                **[Place]** · [Date] · [Conditions]

                ## [First stop]

                - [Observation or measurement]

                ## [Next stop]

                - [Observation or measurement]

                ## Follow-up

                - [ ] [What to check next]
                """, "Group observations by location. Preserve measurements, units and dates exactly. Keep open questions and follow-up tasks separate from observed facts."),

            new("Map legend", "\uE707", blue, "Explain the symbols, colors and routes used on a map.",
                "Blue circles mark water stops",
                """
                # Map legend

                **Trail Atlas** · North coast

                ## Symbols

                - Blue circles mark water stops.
                - Green squares mark shelters.
                - A small camera marks a viewpoint.

                ## Routes

                - A solid line follows the main trail.
                - A dashed line shows a side path.

                ## Notes

                The same symbols appear on the printed guide and the offline map.
                """,
                """
                **[Map or project]** · [Edition]

                ## Symbols

                - [Symbol, color and meaning]

                ## Routes

                - [Line style and meaning]

                ## Notes

                [Exceptions or usage guidance]
                """, "Describe each symbol by shape, color and meaning. Preserve the actual map conventions and flag any conflicting or unknown symbols.")
        ];
    }
}
