# Flare Plug-In API — what we know (from Flare 2026 docs)

Source: https://help.madcapsoftware.com/flare2026/Content/Flare/Plug-In-API/Plugin-API.htm
Treat `docs/api-dump.txt` (reflection over the real DLL) as authoritative where they differ.

## Lifecycle
- Class library, **.NET Framework 4.0** per docs — but Flare 22's DLL targets **4.8**, so we build net48; references `B3.PluginAPIKit.dll` (ships inside
  `Flare.app`).
- Implement `IPlugin`: `IsActivated` (bool prop), `GetVersion()`, `GetAuthor()`,
  `GetDescription()`, `GetName()`, `Initialize(IHost)`, `Execute()`, `Stop()`.
- `Initialize` should only stash the `IHost`. Get contexts in `Execute()`.
- `Stop()`: detach events, revert UI, call `host.Dispose()`, set `IsActivated = false`.
- Deploy to `Flare.app\Plugins\<PluginName>\` (assemblies + resources). Enable via
  File > Options > Plugins; restart Flare.
- Relative paths passed to API methods resolve from the `Plugins` folder.
- **Plugin folder: at most ONE junction hop (verified Flare 2026, 2026-10-22).** With `Plugins\FlareAI` a junction to
  a folder that is itself a junction, Flare dies while creating its main window (TargetInvocationException from
  `B3.WpfKit.WpfMain.RunAsync` -> `Activator.CreateInstance`; the plugin's `Execute` never runs), 3/3 launches. A plain
  folder, or a single junction to a real folder, loads fine. The per-user install therefore keeps
  `%LOCALAPPDATA%\HouseStyle\current` a real folder and swaps it by renaming (`UpdateLayout`, `UpdateSwap`,
  `scripts/release/Install.ps1`). Don't reintroduce `current` -> `versions\<ver>` as a junction.

## IHost
- `GetCompany()`, `GetName()`, `GetEditorContext()`, `GetNavContext()`, `Dispose()`.

## IEditorContext
- `GetActiveDocument()` → `IDocument`; `GetDocuments()`; `OpenDocument(path[, EditorView])`
- `GetMadCapSchema()` → `XmlSchema` of MadCap element names
- event `DocumentSwitched`
  - Not enough to follow the writer (verified Flare 2026 build 9643, `tests/e2e/tests/pane-follow.ps1`). On a tab click,
    and on opening a topic while the editor has the focus, it is raised while `GetActiveDocument()` still returns the topic
    being left, and often not again. The plugin also polls the active editor (`B3.AppKit.Editor.MainRootEditor.FindActiveEditor().CurrentUrl`).
- `IHost.GetEditorContext()` builds a new context on every call (disassembled from `B3.PluginEngineKit`, Flare 2026
  build 9643 and r2 build 9819). Each one subscribes three events on the root editor and wraps every open topic in an
  `IDocument` that subscribes about 20 more on that editor. The context is `IDisposable`, and `Dispose` removes both.
  The plugin keeps one context until `Stop`.
- A kept context's `GetDocuments()` adds on `ContainedEditorAdded` and removes on close, and hands out the same
  wrapper each time. Its `GetActiveDocument()` can lag a switch, so the plugin matches the active editor's
  `CurrentUrl.ToSystemUri().LocalPath` against `GetSourceUrl()`.
- `Editor.Open` pumps messages while the file loads (half a second or more, verified Flare 2026), so timers and clicks
  can run inside it. The new editor is active before the context lists it, and listed by the time `Open` returns.
- `ContainedEditorAdded` is raised only from `Editor.OpenContainedEditor`. `LoadPaneView`, `BuildSplitView` and
  `MainNewContainedEditor` add editors without it (disassembled), which would leave a kept context blind to a topic. It
  did not happen on real Flare (2026 build 9643 and r2 build 9819): after Reset Layout, Reload Layout, floating a topic
  window and docking it, splitting the view, closing and reopening the project, opening a second project and restarting
  Flare with topics open, the visible topic was found and Lint Topic and the pane follow worked. Layouts move the
  existing editors, and reopened documents go through `OpenContainedEditor`.
- `OpenDocument(path)` returns a new, untracked wrapper on every call. It is `MainRootEditor.Open(new B3.CoreKit.Url(path))`
  plus that wrapper, so the plugin calls `Open` itself and takes the context's wrapper.

### What an open editor holds, saved or not (#524, verified Flare 2026 on HSFACTORY)
- In the XML Editor view, `IDocument.GetXmlDocument()` holds the unsaved changes, for the active tab and the others.
- In the **Text Editor view, `IDocument` is stale.** `GetXmlDocument()`, `GetDocumentXml()` and `GetDocumentText()` keep
  what the XML view had before the writer switched. `CurrentEditorView` says `Text`. The text is in the editor's
  `SplitViewEditor` (a `B3.CodeEditorKit.CodeEditor`), and `IsSplitViewEditorActive` is true.
- A file opened with **Open with > Internal Text Editor** is a `CodeEditor` of its own. `GetDocuments()` doesn't list it
  and `GetActiveDocument()` is null while it is active.
- `Editor.SaveToMemory(url)` returns what a save would write, for all of these. It writes nothing to disk and the tab
  stays marked unsaved. `MainRootEditor.ContainedEditors` lists every open editor, floating windows included.
- So Lint Project and Lint Folders read the editors (`FlareOpenTopics`), on the UI thread, not `GetDocuments()`.
- The API can't change or select text in a Text Editor view, and writing through `IDocument` there goes into the hidden
  XML view. So the plugin refuses Change, Change All and Go To for a file open as text (`IDocumentAdapter.TextView`).
- A block insert through `IDocument` while the Text Editor view holds unsaved typing replaces that typing. Every command
  that changes the topic therefore refuses before its AI call (`Plugin.TopicToChange`, `TextViews.RequireWritable`), and
  `FlareDocumentAdapter`'s writers refuse too. Lint Topic and questions read the editor's copy (`ActionRunner.PickBlocks`)
  (`tests/e2e/tests/ai-text-view-refused.ps1`).
- Verified on HSFACTORY (2026-12-25, `tests/e2e/tests/project-internal-text.ps1` and `project-unsaved.ps1`): the
  Internal Text Editor is found in `ContainedEditors`, Lint Project runs while it is active, a floating XML Editor
  window is read and can be changed, and half-typed XML makes the check use the saved file.
- `MainRootEditor.Open` on a file that is in the Internal Text Editor opens a second copy of it in the XML Editor,
  without the unsaved text. So Go To and Change look for that case before they open anything.
- Seen on HSFACTORY (2026-12-25): a block inserted through `IDocument` while the Text Editor held unsaved typing
  replaced that typing. A block write to a file open as text loses the writer's work, so refuse it too.
- The view (XML or Text Editor) is remembered for the next topic and the next Flare session.

## IDocument
Props: `CurrentEditorView`, `EnableLocks`, `Selection` (ISelection), `ShowChanges`, `ShowLocks`
Methods:
- `GetXmlDocument()` → `XmlDocument`; `GetDocumentXml()` → string; `GetDocumentText()`;
  `GetSourceUrl()`; `GetCursorPosition()`/`SetCursorPosition(int)`
- `InsertDocumentNode(XmlNode parent, XmlNode newNode, int index, bool trackChange)`
- `ReplaceDocumentNode(XmlNode old, XmlNode new, bool trackChange)`
- `RemoveDocumentNode(XmlNode node, bool trackChange)`
- `StartOperation(string name)` / `EndOperation()` — one undo entry
- `Select(string text)` / `Select(XmlNode)`; `Save()`; `UpdateView()`; `Close()`
- `ApplyStylesheet(path)` / `RemoveStylesheet(path)`; `LookupVariableValue(set, name)`
- `GetUserPendingContextMenuItems()` → `List<ToolStripItem>` (context-menu extension point)
Events (real names per dump): `ContentChanged`, `Saving/Saved/SavingAs/SavedAs`, `Closing`, `CurrentEditorViewChanged`,
mouse/key events, `Printing`, `CheckingIn`.
- **`Closing` doesn't always mean the writer closed the topic** (verified Flare 22, #248). When the plugin writes a
  closed or background topic, as a Change from Lint Project does, Flare raises `Closing` on its open document and
  opens it again a moment later. Before dropping a topic's state, check that it's really gone from
  `GetEditorContext().GetDocuments()`.

## ISelection
- `GetText()`, `GetXmlNodeList()` → `IList<XmlNode>`, `ReplaceText(string)`,
  `SetSelectionLength(int)`, `TrackChange` (get/set), formatting helpers
  (`Bold()`, `FormatStyle(css)`, `GetStyle()`, colors, fonts).

## INavContext / ribbon (WPF)
```csharp
IRibbon ribbon = navContext.GetRibbon();
IRibbonTab tab = ribbon.AddNewRibbonTab("PluginTab", "P");       // (label, keytip)
IRibbonGroup group = tab.AddNewRibbonGroup("PluginGroup");
Button b = group.AddRibbonButton(new RibbonControlData {
    Label = "Search and Highlight", Command = new ButtonCommand(), KeyTip = "S" });
IRibbonComboBox combo = group.AddRibbonCombobox(new RibbonMenuData { ... });
```
- `RibbonControlData.LargeImage` is a WPF `BitmapImage`; `Command` is an `ICommand`.
- Ribbon tab is only visible in Ribbon UI mode (not Tool Strip mode).
- Also available: `ICustomToolBar`, `IToolStripMenuItem` for toolbar/menu items.

### Split buttons (#253)
- `IRibbonGroup.AddRibbonSplitMenuButton` and `IRibbonMenu.AddMenuItem` are called by reflection (not in the `ref/` stubs). Menu items take no key tip or tooltip.
- Lint Topic and Help use them (`Commands.SplitMenus`). If Flare has no split button, Lint Topic stays a plain button and its two items become plain buttons.
- `AddRibbonSplitMenuButton` returns Flare's wrapper `B3.PluginEngineKit.PluginRibbonMenu`, not a WPF control. Its public methods are those of `IRibbonMenu` (see "Ribbon menu items can be replaced"). It has no public property or field for the WPF control, which is in one private field, `mMenuButton`, a `Microsoft.Windows.Controls.Ribbon.RibbonMenuButton`. Lint Topic's tooltip is set through `FrameworkElement.ToolTip` on that field's value, found by type.
- In UI Automation the menu items are `MenuItem` controls with no Invoke pattern, so the e2e harness clicks them (`Invoke-RibbonMenu`). The split button's menu opens through the expand pattern or its drop-down child button.

## The open project (B3.AppKit, checked in real Flare 2026 on 2026-12-25)
- `B3.AppKit.Editor` (the form from `INavContext.GetParentForm()`) has public `ProjectSourceUrl` and `ProjectRootUrl`
  (`IUrl`). In the Flare 22 DLL's IL, `ProjectSourceUrl` is `RootEditor.GetCurrentProject().SourceUrl` and
  `ProjectRootUrl` is `ProjectSourceUrl.ToFolder()`, so neither depends on a topic being open (inspected 2026-12-25).
- Neither is in the plugin API (`api-dump.txt`). `Plugin.OpenProject` logs what both return to diag.log
  (`open project:` lines). `tests/e2e/tests/lint-no-topic.ps1` is the live check.
- With a project open, `ProjectSourceUrl` is the `.flprj` and `ProjectRootUrl` its folder. After File > Close > Close
  Project both are null. With no project open the main window's title is just "MadCap Flare 2026".

## Source control with Git (checked in real Flare 2026 on 2026-12-25, local bare repository)
- Project Properties > Source Control > Bind Project > Git makes an ordinary `.git` folder in the project folder, a
  `.gitignore` (`/Output`, `/Analyzer`, `/FileSync`, `/Project/Users`, `/.svn`, `**/Thumbs.db`) and the first commit.
  `Project\HouseStyle\` and `Content\Resources\StyleGuide\` are not ignored.
- A Windows folder path typed as the remote in Bind Project was not kept (seen once). A `file:///` address added under
  Manage Remotes worked, and the first Synchronize pushed the branch.
- A clone opens already bound.
- `IDocument.CheckingIn` fires on a Git commit (and on Bind Project's first commit) for every open document, whether
  or not the commit includes it. It gives nothing for files that are not open.
- A HouseStyle file a plugin writes to disk shows in Pending Changes at the next refresh with no plugin call.
- An unaccepted tracked change is committed as markup (`MadCap:changeData` with the Windows user name). A `madbuild`
  HTML5 build of that commit publishes the original wording.
- A conflict makes Synchronize stop before pushing ("No files pushed due to initial conflicts") and open Resolve
  Conflicts. The file on disk has no conflict markers. In the merge tool neither side's lines are kept until clicked.

## Flare topic XML shape (what the validator assumes)
```xml
<?xml version="1.0" encoding="utf-8"?>
<html xmlns:MadCap="http://www.madcapsoftware.com/Schemas/MadCap.xsd" MadCap:lastBlockDepth="2" ...>
  <head>...</head>
  <body>
    <h1>Title</h1>
    <p>Text with <MadCap:variable name="General.CompanyName" /> and
       <MadCap:xref href="Other.htm">link</MadCap:xref>.</p>
    <MadCap:snippetBlock src="../Resources/Snippets/Note.flsnp" />
    <MadCap:dropDown><MadCap:dropDownHead>..</MadCap:dropDownHead><MadCap:dropDownBody>..</MadCap:dropDownBody></MadCap:dropDown>
  </body>
</html>
```
- XHTML elements are in **no namespace**; MadCap elements are in the MadCap namespace.
- Conditions: `MadCap:conditions="Default.Print"` attributes on any element.
- A rule limited to condition tags ("Only in topics tagged") matches the tags of the line's element and its ancestors,
  including a topic-wide tag on the root `html` element. That Topic Properties writes the topic's tags there has not been
  checked in real Flare.

## Docked panes (public API from Flare 22.1, from the API, not yet tried in real Flare)
Read from `B3.PluginAPIKit.dll` 22.1.0.0 (Flare file version 22.1.9819.37450) with a reflection-only load on 2026-12-28.
Compared with the 22.0.0.0 DLL, one type and one method are new. No public type or member was removed or changed.

```csharp
namespace B3.PluginAPIKit
{
    public interface INavContext
    {
        // new member
        IPluginPane RegisterDockablePane(string name, string title, System.Windows.Forms.Control content);
    }

    public interface IPluginPane   // new type
    {
        bool IsVisible { get; }
        void Show();
        void Hide();
        void Unregister();
    }
}
```

No parameter is optional. MadCap's local Flare 2026 help does not mention either name. The test VM notes below are from
22.0.9643, and the 22.0.0.0 DLL has neither, so the VM needs Flare 2026 r2 before this can be tried.

What it appears to offer, set against `UI/PanelHost.cs` (`FlarePane`) today:

| Today (internal `B3.AppKit`) | Public API |
|---|---|
| Casts `GetParentForm()` to `B3.AppKit.Editor`, builds a `Pane` and a `PaneView` subclass, calls `PaneDock.InstallPane` | `RegisterDockablePane` takes any WinForms `Control`. One container holding the two `FindingsPanel`s could be that control |
| Reinstalls the pane when it is gone from `dock.Panes` (Flare's close button uninstalls it) | `Show()`. Whether it brings back a pane the writer closed, or one Reset Layout removed (#506), is unknown |
| `BringPaneToFront(true)` | `Show()`. Whether it also selects the pane's tab in a group is unknown |
| `PerformClose`, then `UninstallPane` | `Hide()` to close, `Unregister()` to remove (likely in `Stop()`) |
| Sets `Pane.Title` to the shown panel's title | The title is given at registration. There is no setter |
| Floating, size (`UndockedSize`, `FloatPane`), used by the e2e hook | Nothing for dock side, floating or size |
| No close event is used | No events at all. `IsVisible` is the only state, and what it reports for a background tab is unknown |

A Flare 22.0 install has no `RegisterDockablePane`, so calling it there would throw `MissingMethodException`.

To try in real Flare first: the pane after Window > Reset Layout, Reload Layout and a restart (with the same `name`),
close then `Show()`, docking, floating, tab switching and `IsVisible`, focus and keyboard in the WinForms content, and
registering the same `name` twice.

## Docked panes (internal API, verified Flare 22)
- `INavContext.GetParentForm()` is a `B3.AppKit.Editor`; its `PaneDock` (`IPaneDock`) hosts every pane.
- A plugin pane = `new B3.AppKit.Pane { Name, Title, View = <subclass of B3.AppKit.PaneView (a Panel)> }`,
  then `dock.InstallPane(pane)` + `dock.PinPane(pane, DockStyle.Right)` (Flare still puts it in the left group).
  `UninstallPane` removes it. Pane names in `dock.Panes`: ContentExplorer, ProjectExplorer, HelpDynamic, StartPage, Document.
- `InstallPane(pane, parent, InstallPaneAction.Install)` *replaces* the parent's view (Dynamic Help vanished). Don't.
- Controls added to an already-visible pane never get `VisibleChanged`; start work explicitly.
- Not public API: keep every use in `UI/PanelHost.cs` (`FlarePane`), JIT-isolated, with the floating-window fallback.

- **List view groups in the pane (2026-12-29, WinForms, seen in the unit tests with visual styles on, as Flare has them).** Each group heading takes about a row. A row added while `ShowGroups` is false gets no group in the Windows list, so turning the headings back on leaves it undrawn and `ListViewItem.Bounds` throws: set each row's `Group` again after turning them on.

## Saved window layout (verified Flare 22.0.9643 on HSFACTORY, 2026-12-29)
- The layout is `%APPDATA%\MadCap Software\Flare\CatapultMdiEditor\PaneLayoutsWpf v.9\Flare\Default.panelayoutwpf`
  (XML: `PaneContainer` elements holding `Pane Name=...`). `HKCU\Software\MadCap Software\Flare\CatapultMdiEditor\UI` has
  `PaneConfiguration` (the layout's name) and `AutoSavePaneLayout`. Flare reads the file as it starts.
- Flare's layout docks Dynamic Help (`HelpDynamic`) on the right. On the VM it can't reach online Help, and shows a
  blank pane or a white error page. The e2e harness writes its own layout without it before each launch.

## Variables and redo (verified Flare 22)
- Any tracked *node* operation whose content includes a `MadCap:variable` (InsertDocumentNode of a variable, or a
  ReplaceDocumentNode of an element containing one) undoes fine but **crashes Flare on Redo** ("specified node cannot
  be inserted… wrong type"). The same replacement without a variable redoes fine.
  The plugin never takes this path: `NodeWrites.Refusal` (Core) refuses any `ReplaceBlocks` whose old or new blocks hold a
  variable (restructure, alt text), and `FlareDocumentAdapter.ReplaceBlocks` refuses it again (#110).
- `ISelection.ReplaceText("<MadCap:variable …/>")` inserts the markup as literal text.
- **Redo-safe route (verified 2026-11-05, #421).** Run Flare's own Insert Variable command on the editor control:
  `B3.AppKit.CommandRouter.Shared.TryInvoke(boxView, null, new B3.XmlTextApi.TextVariableInsertCommand(name), name)`.
  The types are public but not in the plugin API, so `FlareDocumentAdapter.TryInsertVariable` finds them by reflection:
  `boxView` is the private field `mBoxView` of the `IDocument` implementation (`B3.PluginEngineKit.EditorDocument`).
  It inserts at the caret, or replaces the selection. It is tracked only when `BoxView.TrackChanges` is true (set that property by
  reflection around the call and restore it; `ISelection.TrackChange` does not do it). Checked by hand and by the
  `variable-insert` E2E test: caret insert and replace-a-phrase, tracked, Ctrl+Z / Ctrl+Y several times, Accept All and
  Reject All (and Undo/Redo after them), no crash. If a reflection lookup fails the plugin falls back to selecting the text
  and asking the author to use Insert ▸ Variable. Node-level inserts of variables still crash on Redo and stay refused.
- Inside one operation Flare writes `MadCap:change` elements immediately but adds their `changeData` ids to the head
  only at `EndOperation`: don't use head ids to recognise changes made in the current operation. They can come later still:
  after a Fix All on HSFACTORY (2026-12-31) the pane read the deleted words as text when the operation had ended, and a second later they
  were gone. After a write, check that the ids are listed (`TrackedChanges.UnlistedIds`) before you compare the text with an earlier count.
- A tracked replacement puts the new text first: `<MadCap:change MadCap:changes="2">C</MadCap:change><MadCap:change
  MadCap:changes="1">Please c</MadCap:change>lick here`. While the ids aren't listed, that reads "CPlease click here".
- Flare's live DOM keeps some whitespace beside inline elements as `XmlCDataSection` (`<a>page</a><![CDATA[ ]]>`). Read text as
  `XmlCharacterData` (not comments), never `XmlText` alone, or the space is lost.
- A tracked `ReplaceText` of a word that starts a text node after an element and a space leaves an empty `<![CDATA[]]>` between
  the inserted and the deleted `MadCap:change`, and saves it. Lint Change does the same as Fix Grammar. It holds no characters.
- `InstallPane` handles waiting messages before it returns, so `WinForms.Timer` ticks and editor events run inside it.
  Code that reacts to "the pane is open" must wait until the panel is on screen (`PanelHost.Showing`). Without that,
  following the active topic replaced and disposed the panel mid-install, and Flare showed its own crash dialog. Seen
  when a topic had just been opened before the first lint.
- `IPaneDock.PinPane` means auto-hide (the pane collapses when the editor gets focus); `InstallPane` alone docks it.

## Verified write behavior (Flare 22, tested live 2026-10-08)
- `ReplaceDocumentNode(target, new, …)` keeps `target` (same object) and copies `new`'s content and
  attributes into it. Node references survive; `new` is never attached.
  So a replacement by a **different element** (`ul` → `table`, `p` → `ul`) would keep the old tag around the new
  content. Replacing it as tracked insert-new + remove-old in one operation is **unverified; refused**: `NodeWrites.Refusal`
  refuses any `ReplaceBlocks` whose first new block isn't the same element as the block it replaces, and the writer is
  told to make that change by hand or ask for an edit that keeps the element (#111). Additional new blocks are inserted
  after it (`p` → `p` + `ul` is applied). Verify insert + remove in the adapter self-test before lifting this.
- `ReplaceDocumentNode` on a **text node** throws ("Cannot set the 'InnerXml'…"). Element targets only.
- Untracked replacement **strips** `MadCap:change` markup and `MadCap:changeData`: you cannot write tracked
  changes as markup yourself (the text of both sides stays inline — corrupts the topic).
- Tracked replacement of a small wrapper element gives word-level changes, but Flare's **Redo** of that
  operation throws inside `TextChange.Do`. Don't.
- `ISelection.ReplaceText` with `TrackChange = true` after `Select(...)` gives native word-level changes that
  undo **and redo** cleanly. It leaves `<SelectionMarker/>` (and Start/End) elements in the DOM — remove them
  untracked after each edit or they are saved into the topic and misplace the next replacement.
- **A tracked `ReplaceText` at the start of a text node that follows an element corrupts the block** (verified Flare 2026,
  2026-12-27). The new text lands in a `<p MadCap:changes>` nested in the `p`, `h2`, `td` or `div`. It happened after
  `MadCap:xref`, `MadCap:variable`, `MadCap:keyword`, `img`, `br`, `i`, `b` and a comment, with or without a leading
  space in the replacement, and in a `p` inside an `li`. Text directly in an `li` or `dd` was written correctly. A
  collapsed selection writes nothing, and only an untracked replacement adds a space there. `ReplaceSpan` refuses
  (`TextRuns.SplitsBlockAtStart`). A space before an element, at the end of a run, works.
  **Not tried in real Flare:** the first text inside bold or another inline element that itself directly follows an
  element (`<a/><b>text</b>`). It is refused the same way until it is.
- `Select(string)` selects the first match; checking `Selection.GetXmlNodeList()` contains the intended text node
  only pins the node, not the offset. Search on until the wanted match inside the node (`TextSearch.Occurrence` counts the
  earlier ones), or "you" will hit the "you" inside "your". Every edit splits text nodes: re-locate before each edit, right-most
  first. An issue's place is its element and the offset in that element's text as it was when found (`IssuePlace`, which leaves out
  changes tracked since), because identical list items and sentences have the same text and context.
- One `StartOperation/EndOperation` around many edits = one Ctrl+Z. Flare assigns one Add/Remove change id
  pair per operation.

- **A paragraph that starts with a variable** (verified Flare 22, 2026-12-27, tests/e2e/tests/variable-first-fix.ps1). Once it
  holds a tracked change, `Select(XmlNode)` on the `p` leaves no selection, and `Selection.SetSelectionLength(0)` throws
  `NullReferenceException`. `SelectText` then puts the caret at the start of the topic and searches from there.
- **A topmost notice and focus** (same day). A WinForms form with the `TopMost` property set became the active window on
  `Show`, despite `ShowWithoutActivation` and `WS_EX_NOACTIVATE`, and Ctrl+Z didn't reach the editor until it closed. The
  notice gets `WS_EX_TOPMOST` in `CreateParams` instead.

## Selecting an element, then searching (#550, verified Flare 22, tested live 2026-12-25)
- `Select(XmlNode)` on a `p` (also in a table cell or drop-down body) or an `li` (also nested) selects the element's whole text,
  replacing any selection. `GetCursorPosition()` then returns the element's start.
- A following `Select(string)` searches from the end of that selection, so it passes over every match inside the element and lands on
  the next one further down. It doesn't wrap, and leaves the selection as it was when there is none. `SelectText` therefore
  collapses the selection (`SetSelectionLength(0)`) before it searches, and searches again from the top of the topic if that
  misses (`TextSearch`).
- `tests/e2e/tests/ai-rewrite-selected-text.ps1` covers a paragraph, a numbered step, a nested step and a table cell.
  `twin-change.ps1` covers identical steps, paragraphs and sentences, and `ai-twin-rewrite.ps1` a rewrite of the second of two
  identical steps.

## Inserting new blocks (verified Flare 22, tested live 2026-11-05, tests/e2e/tests/insert-spike.ps1)
- `IDocument.InsertDocumentNode(body, node, index, true)` for new `p` and `ul` blocks, inside one `StartOperation`/`EndOperation`,
  is one tracked change. Ctrl+Z restores the body exactly (the XML is identical to before), Ctrl+Y restores the inserted version
  exactly, and a second Undo and Redo does the same. Flare keeps responding and the saved topic is well formed.
- **The caret.** With nothing selected, `Selection.GetXmlNodeList()` returns the caret's text node (a `#text` whose parent is the
  `p`), and `GetCursorPosition()` returns its offset. `GetText()` is empty. So the paragraph holding the caret can be found
  without selecting anything.
- **Variables, not settled.** A new `p` that contains a `MadCap:variable`, inserted the same way, also undid and redid cleanly
  once, which is not what the "variables crash on Redo" note above would predict. The earlier crash was seen for a variable
  inserted or replaced inside an existing element. Until that is probed (bare variable inside an existing `p`, redo after save and
  reopen, redo from the toolbar), the plugin still refuses any `MadCap:` element in an insert.

## Selecting an image (verified Flare 22, 2026-11-08, tests/e2e/tests/alt-text-goto-image.ps1)
- `IDocument.Select(XmlNode)` does nothing for an `img`: the selection stays where it was.
- In `GetCursorPosition()` / `SetCursorPosition()` an image, a paragraph boundary and the break between blocks take no room. `Select(string)`
  leaves the position at the start of the text it found, so the position of an image is the start of the text after it (or the end of the
  text before it). Spaces between the image and that text, and a tracked deletion near it, did not move the position.
- `Select(string)` searches on from the current selection, so text that is already selected is passed over. Go back to the top first
  (`SetSelectionLength(0)`, `SetCursorPosition(0)`) when the search fails.
- `SetSelectionLength(1)` at the image's position selects the next character, not the image. A selection that runs from the character
  before the image to the one after it (`SetCursorPosition(at - 1)`, `SetSelectionLength(2)`) reports `#text, img, #text` from
  `GetXmlNodeList()` and shows the image highlighted. This works across a paragraph boundary, so an image alone in its paragraph works too.
- An image with nothing before it (first in the topic) or nothing after it (last) is never reported: a selection that starts at it or
  ends at it lists only the text. A collapsed caret at it, `SetSelectionLength(-1)` and `Select(parent)` did not report it either
  (`SetSelectionLength(-1)` selects the whole topic). Go To selects the text beside the image in that case.
- Flare may return its own copy of an element in `GetXmlNodeList()`, so compare an image by its `src` as well as by reference.
- `FlareDocumentAdapter.SelectNode` and `ImageSelection` (Core) do this: they work out where the image is from the text beside it, try
  selections from that place outwards (a few characters either way) until the image is reported, and select the text beside it when none is.

## Whitespace and line breaks in the editor's DOM (verified Flare 2026 r2, tested live 2026-12-24)
- A space that sits alone between two inline elements (`<i>log</i> <i>in</i>`) is not an `XmlNodeType.Text` node in the document
  `GetXmlDocument()` returns. A walk that reads only `Text` nodes loses it and reads "login". `tests/e2e/tests/space-between-inlines.ps1`
  fails on a build that reads only `Text` nodes and passes once whitespace nodes between inline content count as a space.
- A `<br />` inside a paragraph carries no text. The words on each side touch unless the walk adds a separator
  (`tests/e2e/tests/line-break-lint.ps1`).

## A stylesheet applied to an open topic (verified Flare 2026, 2026-12-25, tests/e2e/tests/marker-folder.ps1)
- If the file of an `ApplyStylesheet` stylesheet is deleted, the next lint's swap makes Flare open its Messages pane
  with "CSS: Missing linked stylesheet". Calling `RemoveStylesheet` on it first does not prevent that. Putting an empty
  file back at the path before the swap does.

## Images changed with Track Changes on (verified Flare 2026, 2026-12-25, tests/e2e/tests/alt-text-tracked.ps1)
- Deleting an image with the Delete key keeps the `img` where it was and adds `MadCap:changes="1"` to it. The id is
  a `MadCap:RemoveChange` (`MadCap:id`, `userName`, `initials`, `timestamp`) in `head/MadCap:changeData`.
- Pasting an image over a selected one saves two siblings: the new `img` with a `MadCap:changes` id listed as a
  `MadCap:AddChange`, then the old `img` with an id listed as a `RemoveChange`.
- A pasted copy keeps the source image's attributes, `alt` included.
- Neither is wrapped in a `MadCap:change` element, which Flare uses for text.

## The name and initials on tracked changes (verified Flare 2026, 2026-12-26, on the test VM)
- Flare writes them to each change as `userName` and `initials`. A writer sets them in Review > Review Options (the
  Review tab of File > Options). On first start Flare takes the Windows user name and its first two letters.
- They are the `UserName` and `Initials` values of `HKCU\Software\MadCap Software\Shared\Review`. Set them while Flare is
  closed. `tests/e2e/vm/guest/media.ps1` does this for the docs captures and puts the old values back.

## Files written from outside an open editor (verified Flare 22.0.9643, 2026-12-27, on the test VM)
How it was tested: files written with plain file IO, by a separate process and by the plugin from Flare's process, while the
project was open, then read from screenshots, `ContainedEditors` and the files (throwaway E2E hook verbs, not committed).
- **A new topic** shows in the Content Explorer by itself (within 4 seconds, the first look), in an existing folder and in a
  folder that did not exist. `MainRootEditor.Open` opens it in the XML Editor, and editing and saving it work. The project
  file needs no entry.
- **`IDocument.Save()` also answers true when it didn't save** (seen in Flare 2026 on HSFACTORY, 2026-12-31). With the file held by
  another program, Flare shows its own message "Failed to write file ... being used by another process". After OK, `Save()` answers
  true and the file is as it was. `Close()` then asks "Save changes to ...?" with Yes, No and Cancel. After Cancel the topic
  stays open with its changes. So the plugin closes a topic it changed only when the file was written and `Modified` is 0
  (`FlareDocumentAdapter.SaveAndClose`), and otherwise leaves it open. Read-only files never get that far, because House Style skips them.
- **Save, close, rewrite, reopen.** After `IDocument.Save()` and `Close()`, a file rewritten on disk opens with the new text
  and no prompt. Closing leaves the keyboard focus on the WinForms parking window, though another tab is shown.
  `MainRootEditor.Open` then puts the focus in the reopened topic.
- **A TOC (`.fltoc`)** edited on disk while closed opens with the change. Open and saved in the TOC Editor, it reloads by
  itself, and the selection is lost. Open with unsaved changes, Flare asks "has been changed outside the editor. Do you
  want to discard the changes and reload?". After No, the next save overwrites the outside edit. Flare rewrites the whole
  file in its own layout when it saves.
- **Unsaved TOC changes can be read.** `MainRootEditor.ContainedEditors` lists a `B3.CatapultTocEditorKit.CatapultTocEditor`
  whose `Modified` is above 0. `MainRootEditor.Open` on a `.fltoc` opens the TOC Editor.
- TOC tests: `Main.fltoc` of the DigitalBanking corpus project rewritten by a guest PowerShell script (`vm.ps1 run`), an
  entry moved by hand for the unsaved case, `Modified` read with a throwaway hook verb, the rest read from screenshots.
- Not tested: clicking Yes on the reload prompt, read-only files (topic or TOC), and files under source control.

## Topic descriptions (verified Flare 22.0.9643, 2026-12-27, on the test VM)
How it was tested: throwaway hook verbs that insert or replace the `meta` through the document adapter and return the head,
Ctrl+Z, Ctrl+Y, Next Change, Accept All, Reject All and Properties driven with `vm.ps1 ui`, and the saved files read.
- Flare's Properties > Meta Tags writes `<meta name="description" content="…" />` in `<head>` (tested with no meta tag set).
  A variable picked there is saved in the value as `[%=General.ProductName%]`.
- Properties reads the file on disk, so it does not show a description that is not saved yet. After OK it writes the file,
  and the open topic takes the new head.
- `InsertDocumentNode(head, meta, n, false)` and `ReplaceDocumentNode(oldMeta, meta, false)` in one operation undo and redo
  cleanly, leave one `<head>`, and after a save show in Properties > Meta Tags.
- Confirmed the same day through Topic Metadata: `RemoveDocumentNode` on a `meta` in `head` works and undoes and redoes,
  a second `description` tag can be removed and put back in one operation each, the write marks the topic modified without
  saving it, and an HTML5 build fills a `[%=Set.Name%]` in the value.
- **Make every new element before `StartOperation`.** A `CreateElement` followed by `SetAttribute` (or a `CloneNode`) inside
  an operation is recorded as its own insert of the attribute. Undo works, and Ctrl+Y then crashes Flare with
  "The specified node cannot be inserted as the valid child of this node" (`XmlNodeWrapper.InsertChildAt`). It crashed for
  a new tag and for a replaced one, with the plugin's window or without it. The same insert with the element made first
  redoes cleanly.
- **Never track a head change.** With `trackChange: true` Flare writes `MadCap:changes` on the `meta` and an `AddChange` or
  `AttributesChange` (old value) in `head/MadCap:changeData`, and Undo and Redo work. But Next Change says the topic contains
  no changes, Accept All and Reject All leave the head change as it was (body changes in the same topic are rejected), and
  Properties does not show the tracked tag. Adding a description there then writes a second `description` tag.
- MadCap's Meta Tags guide says system variables can go in a meta tag. Not tested: what `LookupVariableValue` returns for
  one, so House Style allows `System.*` without a value. Heading variables are for page layouts and are refused.
- Not tested: meta tag sets (a description that comes from one, or writing one with a set applied).

## Ribbon menu items can be replaced while Flare runs (verified Flare 22.0.9643, 2026-12-27, on the test VM)
How it was tested: a throwaway hook verb that calls the methods by reflection on Rewrite's menu, then the menu opened and
its items clicked (`Invoke-RibbonMenu`, `vm.ps1 ui`), with screenshots and a log written by the new items.
- The object `AddRibbonSplitMenuButton` returns (`B3.PluginEngineKit.PluginRibbonMenu`) has public `Clear()`,
  `AddMenuItem(label, command, parameter, imagePath)` and `AddSeparator()`, the three in `docs/api-dump.txt`'s `IRibbonMenu`. Clear and refill worked twice on Rewrite's menu,
  before and after the menu had been opened, and the new items ran their commands.
- `_` in a label is taken as an access key and disappears (`Probe_Two` shows as `ProbeTwo`). `&` shows as written.
- Not tested: `AddSeparator` after a `Clear`, items with images, and the Lint Topic and Help menus.

## Template folders (verified Flare 22.0.9643, 2026-12-27, on the test VM)
How it was tested: a folder with one topic in `Content\` added in Tools > Manage Templates (`vm.ps1 ui`), then a throwaway
hook verb that lists the folders, and the registry read with `vm.ps1 run`. The folder was removed afterwards.
- `B3.CatapultProjectTemplateKit.TemplateFolderManager.Shared.AllTemplateFolders` (by reflection, from the plugin) lists
  `TemplateFolder` objects with `Name` and `Url`: "Factory Templates" (`Flare.app\Resources\English\Templates\`) and each
  folder added in Tools > Manage Templates. A folder added there while Flare ran was listed at once.
- The added folders are stored in `HKCU\Software\MadCap Software\Shared\TemplateFolders`. The list has no entry of its own
  for the open project.
- Not tested: reading the open project's own Templates folder, and a template folder on a network share.

## Condition tags in a build, and edits inside drop-downs and tables (verified Flare 22.0.9643, 2026-12-27, on the test VM)
How it was tested: a topic written on disk with one block per case. For builds, `madbuild` HTML5 on copies of the
DigitalBanking corpus project with the target's condition expression changed. For edits, the E2E hook's `replace` verb with
Ctrl+Z and Ctrl+Y. Both ran from uncommitted `vm.ps1 run` scripts.
- A block tagged `Default.Print,Default.ScreenOnly` came out like this.

  | Target expression | The block with both tags |
  |---|---|
  | `exclude[Default.Print]` | dropped |
  | `exclude[Default.ScreenOnly]` | dropped |
  | `include[Default.ScreenOnly]` | kept |
  | `include[Default.ScreenOnly] exclude[Default.Print]` | kept |

  So an `exclude` of one tag drops the block only when the target does not also include its other tag. Merging two
  paragraphs' tags onto one block therefore does not keep the stricter result.
- Variables written on disk in a heading, a paragraph and a table cell open and build.
- One tracked word change (`ReplaceSpan`) inside a `MadCap:dropDownBody` paragraph and inside a numbered step in a table
  cell saves as `MadCap:change` markup in place, and undo and redo restore the body exactly.
- Not tested: other expressions (such as `include[Default.Print]` or excluding both tags), outputs other than HTML5, and an
  AI rewrite or `ReplaceBlocks` inside a drop-down or table.

## Annotations (from Flare 22's schema and the 2026 help, shown in real Flare 2026-12-27)
- `Flare.app\Resources\MadCapSchema.xsd`: `MadCap:annotation` holds text only (no elements) and requires
  `MadCap:createDate`, `MadCap:creator`, `MadCap:initials`, `MadCap:comment`, `MadCap:editor` and `MadCap:editDate`.
- Help, "Inserting Annotations": the editor shades the annotated text and shows the comment beside it, and the shading and
  comment are not part of the output. **The annotated words are part of the output.** Analysis > More Reports > Files With
  Annotations lists the topics that have one.
- New Topic marks a place to fill in as `<strong><MadCap:annotation …>Add details here.</MadCap:annotation></strong>`.
  Real Flare opens one written this way inside `p`, `li` and `td`. With **Review > Changes** selected it shades the words
  and shows the comment beside them. With it cleared the editor shows no mark. Not tested: a build.

## Template folders, what New Topic reads (read in real Flare 2026-12-27)
- New Topic reads `AllTemplateFolders` (above) and lists each folder's `Content\**\*.htm`, or its top-level topics when it
  has no `Content`, under the folder's name. In real Flare the reflection lists the factory templates and a folder added in
  Template Manager, and Based on finds a template in either. Not tested: how Flare's Add Topic dialog groups the same
  templates.

## Project files changed by House Style (2026-12-27, not yet tested in real Flare)
`Editing/XmlSource`, `ProjectChange`, `TocFile` and `TopicLinks` change project files on disk. What is known and what is not.

Read from files that ship with Flare 2026 (`Flare.app\Resources\English\Templates` and `Preview`), not from a test:
- A browse sequence (`.flbrs`) has the TOC format, with `CatapultToc` as its root. `Preview\...\Default.flbrs` is UTF-16.
- A TOC entry can link a bookmark (`Link="/Content/C.htm#A1"`), another TOC (`Link="/Project/TOCs/Secondary.fltoc"`) and
  carries its condition as `conditions="Default.A"`. A bookmark is `<a name="A1"></a>`, often inside the heading.
- A target names topics in `DefaultUrl` and TOCs in `MasterToc`, both from the project root with a leading "/".
- Entries in one TOC are separated by tabs or spaces as the writer or Flare left them.
- `MadCapSchema.xsd` gives `href` on `MadCap:xref` and `src` on `MadCap:snippetBlock`, `MadCap:snippetText` and
  `MadCap:relatedTopic`. Targets, projects and TOC entries name pages, skins, style sheets and page layouts in their own
  attributes, master pages and search proxies use `data-mc-skin`, and a topic names its master page in
  `style="mc-master-page: url('...')"`.

Seen only in this repository's test corpus, not in anything Flare wrote: one `.fltoc` writes a space in a `Link` as
`%20` (`/Content/Getting%20Started/getting-started.htm`). The 223 `Link` values in the TOCs that ship with Flare have no
space and no `%` escape.

Assumed, and to be verified in real Flare:
- A link with a leading "/" is from the project folder; any other is from the folder of the file that holds it.
- Flare reads a TOC that keeps its layout after House Style added or removed entries, including `Title` with
  `[%=System.LinkedTitle%]`.
- A TOC link writes a space as `%20`, `#` in a file name as `%23` and `%` as `%25`, so that `#` after the path is the
  bookmark.
- What Flare does with a space before or after a link (`href="b.htm "`) isn't known, so such a link is reported.
- `conditions` added to an entry that moved up from a removed book publishes as the book's condition did.
- Alias entries are `<Map Link="...">` in a `.flali` (the shipped ones are empty), and a relatedTopic may use `href`.
- Only the attributes listed in `TopicLinks`, `url()` in styles and style sheets, and `@import` are repointed. Any other
  attribute, element text in Flare's project files, a path with a variable, a quoted path in a script or an event
  attribute, and other text files that name a moved file (`.js`, `.md`, `.xhtml` and the like) are reported as found but
  not handled. The forms of `a.htm||b.htm` lists, togglers, concept links, relationship tables,
  global glossary links and variables inside paths are not known. The shipped glossaries have no `Link` on a
  `Definition`, the shipped relationship table is empty, and neither `MadCapSchema.xsd` nor the local help shows either
  format, so links in them are only reported.
- A changed file is put in place with one rename (`MoveFileEx`). Its attributes and its own permissions are carried
  over, its creation time and other named streams are not. The shipped templates have no named streams, and Flare is
  expected not to mind.
- Flare notices files that were changed, created or deleted while they are open (see "Files written from outside an open
  editor" above for what is known).

## The topic list (2026-12-27, not yet tested in real Flare)
- The TOC view reads `Project/TOCs/*.fltoc`, follows a `TocEntry` that links another TOC, and labels `System.LinkedTitle` with the topic `title` and `System.LinkedHeader` with its first heading. Unverified that the labels match the TOC editor, and that a modal WinForms list of check boxes behaves in Flare with the keyboard and a screen reader.

## Text outside a paragraph (verified Flare 2026, 2026-12-29, tests/e2e/tests/ai-empty-topic.ps1)
- A topic can hold text straight in `<body>`. Flare opens it and shows it (the help calls it untagged text,
  `Project-Management/Analysis-Reports/Suggestions/Markup/Customizing-Markup-Suggestions-Shown.md`).
- `SelectText` and `ReplaceText` with Track Changes on work on that text node like on any other.
- What is a block element is defined once, in `BlockSelector.IsBlock`. Everything else in the body (tracked changes,
  links, variables, unknown elements) is part of the sentence around it. Commands that replace blocks never take one
  piece of such a sentence. The Flare help lists no block-level MadCap elements. The list comes from the corpus and
  our code, and only the tracked-change case is checked in real Flare.
