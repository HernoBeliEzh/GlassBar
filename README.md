# GlassBar

**A floating taskbar for Windows 11.** Launch an app, switch windows or pull the music player onto your desktop. When you move away, the dock folds into a thin line that moves to your music.

[**Download for Windows 11 x64**](https://github.com/HernoBeliEzh/GlassBar/releases/latest/download/GlassBar.Desktop-win-Setup.exe) · [Release notes and checksums](https://github.com/HernoBeliEzh/GlassBar/releases/latest) · [Widget SDK](project/GlassBar.WidgetSdk) · [На русском](docs/README.md)

![GlassBar with app search, media controls, system load and keyboard layout](docs/preview/dock.png)

## Get started

1. Download **GlassBar.Desktop-win-Setup.exe** from Releases. Version 1.0.0 is unsigned. Windows may show an unknown publisher warning. The release includes SHA-256 checksums. Setup may need internet access to install the .NET 8 Desktop Runtime and Visual C++ runtime.
2. Pick a language and a graphics profile. **Fast** turns off blur and spectrum rendering. **Balance** keeps transitions and limits the spectrum to 30 fps. **Perfect** adds acrylic blur and light that follows your pointer.
3. Open **Super** on the left of the dock for apps, Wi-Fi, Bluetooth, power and settings. Launch GlassBar again to open the desktop controls.

GlassBar hides the Windows taskbar while active. Switch the dock off in GlassBar Desktop or choose **Quit GlassBar** to restore the previous taskbar. A separate recovery process handles unexpected exits.

| Appearance | Widgets |
| --- | --- |
| ![Twelve glass themes](docs/preview/themes.png) | ![Built-in widgets and the Focus example](docs/preview/widgetsOn.png) |

## Make it yours

- Choose a theme, tune transparency and adjust the dock and folded line independently.
- Keep each display clear or give it GlassBar or the Windows taskbar. Set fullscreen exceptions for games.
- Drag a widget by its label onto another window. Drag it back to the dock to reattach it.
- Control media, adjust volume and switch keyboard layouts. Brightness, battery and connectivity controls depend on the device and Windows permissions.

## Build a widget

Widgets are local .NET 8 plug-ins that run inside GlassBar. Install only code you trust. To try the [25-minute Focus timer](project/Samples/Focus/Focus.cs), run these commands from the repository root in PowerShell 7 with the .NET SDK installed.

```powershell
./project/tools/New-GlassWidget.ps1 -Name Focus -Destination $HOME
Copy-Item ./project/Samples/Focus/Focus.cs "$HOME/Focus/Widget.cs"
& "$HOME/Focus/Install-GlassWidget.ps1"
```

In **GlassBar Desktop → Widgets**, click **Update** and enable **Focus**. To start your own widget, generate a project with a different name and edit the generated `Widget.cs`. GlassBar renders the controls and provides theme, language and visibility events. See [WidgetBase](project/GlassBar.WidgetSdk/WidgetBase.cs), the [counter template](project/WidgetTemplate/ExampleWidget.cs) and the [music player](project/GlassBar.Music/MusicWidget.cs).

## Build the app

Use Windows 11 x64 with the Windows SDK, .NET SDK 10 and .NET 8 Desktop Runtime x64. Running the unpackaged development build also requires Windows App Runtime 1.8 x64. The installer bundles the Windows App SDK.

```powershell
cd project
dotnet build ./GlassBar -c Release
dotnet run --project ./Checks -c Release
& ./GlassBar/bin/Release/net8.0-windows10.0.22621.0/win-x64/GlassBar.exe
```

To package a local installer, run `./tools/Publish-GlassBar.ps1 -Version 1.0.0` from `project`. Local builds have no update source unless you supply `-Repository owner/repo`. See [release instructions](docs/releases.md).

## Data and updates

Settings and plug-ins live under `%LOCALAPPDATA%\GlassBar`. The music spectrum analyzes system playback locally. Optional lyrics send the track title and artist to LRCLIB. The official installer configures update checks against GitHub Releases on startup and every six hours. Automatic installation is off by default.

[MIT license](LICENSE) · C# and WinUI 3
