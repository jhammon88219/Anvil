# DragDock checklist

Goal: DragDock works in any app, is easy for a developer to add, is well documented, and is ready to be its own repo
when DevJohn decides to do that. Anvil progress is on a break meanwhile.

From the check of 2026-12-30. DragDock has no Anvil code in it, and it built alone with a tiny new app (built, not run).

How to use it: tick a box when the item is done and checked, and add the date. Anything new goes in "Found along the way".
Line numbers are from 2026-12-30 and will drift; search for the words. Paths are inside `DragDock/` unless they say Anvil.

## 1. Clean the comments

No behavior changes. Keep each reason and drop only where it came from: a warning about a WinUI trap still helps the next reader.

They name Anvil:

- [x] 1.1 `DragDock.Core/DockItem.cs:14` - "Anvil's docs/research" (done 2026-12-30)
- [x] 1.2 `DragDock.Core/DragDock.Core.csproj:5` - "Anvil.Core" (done 2026-12-30)
- [x] 1.3 `DragDock.WinUI/DockFloatingWindows.cs:36` - "Anvil's docs/bugs.md, U22 to U24" (done 2026-12-30)
- [x] 1.4 `DragDock.WinUI/DockFloatingWindows.cs:53` - "Anvil's docs/research DragDock write-up" (done 2026-12-30)

They only make sense inside Anvil:

- [x] 1.5 `DragDock.WinUI/DockCornerGrip.xaml.cs:175` - docs/bugs.md U22 (done 2026-12-30)
- [x] 1.6 `DragDock.WinUI/DockSplitter.xaml.cs:169` - docs/bugs.md U22 (done 2026-12-30)
- [x] 1.7 `DragDock.Tests/DockLayoutSetTests.cs:161` - bugs.md (done 2026-12-30)
- [x] 1.8 `DragDock.WinUI/DockLineTrace.cs:8` - PastCast's Activity (gone anyway if 2.7 deletes the file) (done 2026-12-30)
- [x] 1.9 `DragDock.WinUI/DockList.xaml:2` - canvas option 9A, "the user's pick" (done 2026-12-30)
- [x] 1.10 `DragDock.WinUI/SectionEdgeScroller.xaml:3` - "the user's design; mock-up canvas row 8" (done 2026-12-30)

Smaller:

- [x] 1.11 Dated history notes: `DockFloatingWindows.cs:31`, `DockGuidesWindow.cs:20`, `DockTrace.cs:9`, `DockLineTrace.cs:7-11` (done 2026-12-30)
- [x] 1.12 Test sample names "Warning Cards" and "NowCast": 17 lines in `DockItemTests.cs` and `DockLayoutTests.cs`; also "Storm Reports", now Notes and Files (done 2026-12-30)
- [x] 1.13 Search all of DragDock once more for Anvil, its mode names, bugs.md, docs/ and canvas (this file aside) (done 2026-12-30)

## 2. Fix what would trip up another developer

- [x] 2.1 **Default colors.** `DockHost.SurfaceBrush` and `FrameBrush` start as null, so sections are see-through with no frame
  until the app sets both. (done 2026-12-30: WinUI's own colors, from a Style in `DockHost.xaml`; checked in light and dark in a
  small test app, not in high contrast or a floating window)
- [x] 2.2 **Add a section later.** One added after `DockHost.Layout` is set and `DockFloatingWindows.Attach` is called is not
  followed: it does not refresh or float. (done 2026-12-30: `DockLayout.ItemAdded`, which the host and the floating windows follow;
  checked in a small test app, not by dragging a late section by hand)
- [x] 2.3 **Remove a section.** There is no way to. An app with open documents needs 2.2 and 2.3. (done 2026-12-30:
  `DockLayout.Remove(item, forget)` and `ItemRemoved`; forget also clears it from the layouts per mode and the named layouts;
  checked in a small test app, memory included, not by removing one in the middle of a drag)
- [x] 2.4 **Say what is wrong.** A missing or misspelled `DockItem<id>` template gives no error, and neither does an item that is
  missing from the starting layout (`SetDefault`). Templates must be in the Application's resources, which nothing says.
  (done 2026-12-30: the section shows the first one in its place, and both go to Visual Studio's Output window, once each; the
  resources rule is on `DockHost.Layout` too; checked in a small test app)
- [x] 2.5 **One "save now" event.** Saving takes four (`Changed`, `Tree.Changed`, `Floats.Changed`, `Arranged`) and an
  `IsArranging` check, while `DockLayout`'s own comment says to listen to `Changed` only. (done 2026-12-30:
  `DockLayout.SaveNeeded`; Anvil and `DockNamedLayouts` use it; the four stay for other uses; checked by tests, not by hand)
- [x] 2.6 **Wording the app can set.** Fixed in English now:
  - Buttons: "Float in its own window", "Dock back in place", "Make it the background", "Bring it back", "More tabs"
  - `DockMenu`: "Put back in the middle", "Float", "Dock", "Hide", "Make it the background"
  - Elsewhere: "Behind a tab" (`DockList`), "drag to move, right-click for more" (`DockHostCell`), the names screen readers say
  - `DockItem.Title` cannot change after `Add`, so no renaming and no change of language
  - (done 2026-12-30: `DockHost.Words`, a `DockWords` with every phrase, which took over the host's four hints; `DockItem.Title` can
    be set at any time; both checked in a small test app, not in Anvil by hand)
- [x] 2.7 **Leftover tracing.** `DockTrace` (public) and `DockLineTrace` were added to chase two bugs. See decision A.
  (done 2026-12-30: both deleted, and Anvil's code that wrote the file)
- [x] 2.8 (2026-12-30) **Several main windows.** `DockFloatingWindows` keeps two static lists (`s_byItem`, `s_prepareAsked`) that are never
  cleared when a main window closes. A small leak. Now a closed main window lets go of its sections, its layout and its `DockWords`,
  and is freed. Its layout can be shown again in a new window. An app that refuses to close keeps its floating windows.

## 3. General work still in Anvil

- [x] 3.1 (2026-12-30) **The background as a section.** Anvil's `MainWindow.Layout.cs` `PlaceMap()` keeps the map in its section's room. Every
  app with a background section would have to write that again. Now `DockHost` keeps its `BackgroundElement` there, and whatever says
  `DockHost.BackgroundOf`. `PlaceMap()` is gone.
- [x] 3.2 (decided 2026-12-30: stays in Anvil) **Named layouts.** The list behind the Layouts menu (Anvil's `NamedLayoutsViewModel`) has nothing about weather in it.
  The menu and its Save / Manage / Unsaved dialogs could come too. But they are about how one menu and one dialog look, and
  `DockNamedLayouts` already does the work, so apps get an example menu to copy instead (4.4).
- [x] 3.3 (2026-12-30) **Floating templates.** Anvil's `DockItemTemplates.xaml` repeats a `DockItemFloating<id>` wrapper that only adds a
  background and padding. Now `DockHost.FloatingPadding` does it: 12 of the 13 are gone. Map Tools keeps one, for 3 px more at its sides.

## 4. Document it

After sections 2 and 3, so the guide does not have to explain workarounds.

- [x] 4.1 (2026-12-30) README: what it is, a picture, what it can do, what it needs, and the least code to start with (built and run as written)
- [ ] 4.2 Getting started: from an empty WinUI app to two docked sections
- [ ] 4.3 How-to pages: saving, floating windows, a background, a layout per mode, named layouts, sections that change shape with
  their size, snap sizes, keys, colors
- [x] 4.4 (2026-12-30) **Sample app.** `DragDock.Sample`: set it as the startup project and press F5. Two work modes, documents that open as
  sections, a background page, a tool strip, saving, and a Layouts menu to copy (3.2). `Workspace.cs` is the part to read first.
  It uses only what is public. Run by a script, not yet by hand (4.5).
- [ ] 4.5 Run the sample and try everything by hand: DragDock has never been run outside Anvil
- [ ] 4.6 Doc comments for the 11 public members without one: `DockCorners` (constructor, `IsShownProperty`), `DockNodeKind`'s 4
  values, `DockSide`'s 5 values. Then turn on `GenerateDocumentationFile` in both projects so the build reports new gaps.
- [ ] 4.7 Bring over what is worth keeping from Anvil's `docs/`, which git ignores so it would not move with the code:
  - `../docs/research/DragDock_ Building Pull-Out, Float and Put-Back Docking for WinUI 3.md`
  - `../docs/research/WinUI 3 Resize Handle_ Keeping the Resize Cursor for the Whole Drag.md`
  - the docking bugs in `../docs/bugs.md` (U22 to U24 and others)
  - the docking rules in `../docs/ui-temporal.md`

## 5. Its own repo (when DevJohn decides)

- [ ] 5.1 The license. See decision C.
- [ ] 5.2 DevJohn creates the repo; then its solution file and `.gitignore`
- [ ] 5.3 Package details in both projects: id, version, description, PACKAGE.md
- [ ] 5.4 Build and run the tests there, with no Anvil beside it
- [ ] 5.5 Anvil uses the package in place of the project reference

## Decisions for DevJohn

- [x] A. (decided 2026-12-30: delete both) Tracing (2.7): delete it, or keep it as an official troubleshooting switch? `DockLineTrace` was to stay until you confirm
  that no section shuts by itself any more.
- [x] B. (decided 2026-12-30: 3.1 and 3.3 move, 3.2 stays) Which of section 3 moves into DragDock, and do the Layouts menu and dialogs come along or only the list behind them?
- [ ] C. The license. Anvil's is the AGPL, which generally requires apps built on the code to share their source too, so many
  developers would pass on it.

## Found along the way

- [x] F.1 (2026-12-30) **A closed floating window stayed in memory.** WinUI never lets go of the `Closed` and `Activated` handlers of a
  closed `Window`, and ours held its frame. A floating window now takes its own handlers off as it closes (`MakeWindow` in
  `DockFloatingWindows.cs`). A new handler on a `Window` that refers to its content must be taken off the same way.
- [x] F.2 (2026-12-30) **One view for many sections.** A view was found by the section's id only, so an app with documents had to add the
  same template again under each document's name while it ran. Now `DockLayout.Add` takes a `view` name that sections can share
  (`DockItem.View`), and the sample's documents use it.
- [x] F.3 (2027-01-01) **Freeze a style.** A view with several styles asks `DockSlotWatcher.StyleFor(bySize)`, and its section gets a small
  switch (`DockStyleSwitch`, title rows 240 px wide or more) and a line in its menu. The frozen style's name is saved with the layout, so each
  mode and named layout has its own, and Reset lets go of it. Only the copy of a view that is on screen says which style the section has:
  floating windows are made ahead, with a view in them. Hide's button is an X now. Tried in the sample by a script, in dark only.
  The sections how-to (4.3) should cover it.
