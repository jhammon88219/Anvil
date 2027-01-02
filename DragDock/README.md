# DragDock

Docking for WinUI 3 apps. Your app's window is made of sections, and the people who use it can arrange them: drag one to another
side, put two in tabs, pull one out into a window of its own, or hide it. It works much like the tool windows in Visual Studio.

![The sample app: files on the left, a tool strip on top, documents in tabs, and a details section floating in its own window](docs/images/sample.png)

DragDock was made for [Anvil](../README.md), a weather app, and has nothing about weather in it. It is still being prepared for a
first release: there is no NuGet package yet, and names in the code can still change.

## What it can do

**For the people who use your app**

- Dock a section on any side of the window or of another section, or drop it on another one for tabs. Arrows show where it will go.
- Float a section, or a whole group of tabs, in a window of its own. A floating window can hold tabs and splits too.
- Resize by dragging the gap between two sections. It can take hold at sizes you choose, and Ctrl goes past them.
- Hide a section and bring it back where it was.
- Freeze a section's look: one that changes its style with its size can be told to keep the one it has, with a small switch in its title.
- Do it from the keyboard, with Visual Studio's keys: Ctrl+Tab lists the sections, Alt+F6 goes to the next one, and Shift+Esc hides
  the one in use.

**For you**

- Save where everything is, and put it back at the next start. DragDock gives you plain data, and you decide where to keep it.
- Put a map, a page or a drawing behind the sections. The user can turn it into a section too, if you allow it.
- Give each work mode in your app an arrangement of its own.
- Let users save layouts under names, and pick one with Ctrl+Alt+1 to 9.
- Add and remove sections while the app runs, such as open documents. They can share one view.
- Make a section that gets as thin as a toolbar, and changes shape with its size.
- Give a section several styles. Ask `DockSlotWatcher.StyleFor` which one to show, and it gets the switch that freezes one. The sample's
  [FilesView](DragDock.Sample/Views/FilesView.xaml.cs) does.
- Change its colors, its sizes, and every word it shows.

## What it needs

- .NET 10 and the Windows App SDK 2.6.5 or later
- Windows 10 version 1809 or later. So far it has only been run on Windows 11.

The part that keeps the layout, `DragDock.Core`, has no WinUI in it and needs only .NET 8, so your view models can use it too.

## What it looks like in code

Until there is a package, add a project reference to `DragDock.WinUI`. Then it takes three steps.

**1. A view for each section**, in the resources of `App.xaml`. The name is `DockItem` and the section's id.

```xml
<DataTemplate x:Key="DockItemfiles">
    <TextBlock Text="Your files go here" Margin="12"/>
</DataTemplate>
<DataTemplate x:Key="DockItemnotes">
    <TextBox PlaceholderText="Your notes go here" AcceptsReturn="True" Margin="8"/>
</DataTemplate>
```

**2. A `DockHost`** in your window, where the sections should be.

```xml
<Window x:Class="MyApp.MainWindow"
        xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
        xmlns:dd="using:DragDock.WinUI">
    <Grid Background="{ThemeResource SolidBackgroundFillColorBaseBrush}">
        <dd:DockHost x:Name="Sections" Layout="{x:Bind Layout}"/>
    </Grid>
</Window>
```

**3. The sections**, and where they are the first time.

```csharp
using DragDock;
using DragDock.WinUI;
using Microsoft.UI.Xaml;

namespace MyApp;

public sealed partial class MainWindow : Window
{
    private readonly DockFloatingWindows _floating = new();

    public MainWindow()
    {
        Layout.Add("files", "Files", viewModel: null);
        Layout.Add("notes", "Notes", viewModel: null);

        // Side by side. The numbers are shares of the window: files gets a quarter.
        Layout.Tree.SetDefault(DockNodeState.Row(
            DockNodeState.Tabs(1, "files"),
            DockNodeState.Tabs(3, "notes")));

        InitializeComponent();
        _floating.Attach(this, Layout, Sections); // floating windows, and the keys
    }

    public DockLayout Layout { get; } = new();
}
```

To keep the arrangement, save what `Layout.Save()` returns, for example as JSON, whenever `Layout.SaveNeeded` is raised. At the next
start, hand it to `Layout.Load()` after adding the sections and setting the default.

## Good to know

- **A section's view is made again when it moves** to another place or window. Keep what must last, such as typed text, in its view
  model.
- **Views go in the app's resources**, not in a window's or a page's. A section without one shows a message that says so.
- **Floating windows belong to the main window.** They stay above it, and close with it.

## Try the sample

`DragDock.Sample` is a small app with nearly all of the above. Open `Anvil.slnx` in Visual Studio, set `DragDock.Sample` as the startup
project, and press F5. Its first page lists things to try.

To copy from it, start with [Workspace.cs](DragDock.Sample/Workspace.cs), which has nearly all of the setup in numbered steps.

## What is in here

| Folder | What it is |
| --- | --- |
| `DragDock.Core` | The layout: which sections there are, where each one is, and saving. No WinUI. |
| `DragDock.WinUI` | What you see: `DockHost`, the floating windows, dragging, and the keys. |
| `DragDock.Sample` | The sample app. |
| `DragDock.Tests` | The tests for `DragDock.Core`. Run them with `dotnet test DragDock.Tests/DragDock.Tests.csproj`. |

## License

DragDock is part of Anvil for now, under [Anvil's license](../LICENSE.txt), the GNU AGPL version 3. Its own license is not decided yet.
