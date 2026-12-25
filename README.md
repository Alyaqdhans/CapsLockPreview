<p align="center"><img src="docs/icon.png" width="64" alt="CapsLockPreview icon"></p>

<h1 align="center">CapsLockPreview</h1>

<p align="center">See whether Caps Lock is on: an icon by the clock, and a small toast when it switches.</p>

<p align="center"><a href="https://github.com/Alyaqdhans/CapsLockPreview/actions/workflows/build.yml"><img src="https://github.com/Alyaqdhans/CapsLockPreview/actions/workflows/build.yml/badge.svg" alt="Build status"></a></p>

<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/toast-on-dark.png">
    <img src="docs/toast-on-light.png" width="200" alt="The toast saying Caps Lock on, with an A on the accent color">
  </picture>
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/toast-off-dark.png">
    <img src="docs/toast-off-light.png" width="200" alt="The toast saying Caps Lock off, with an a on gray">
  </picture>
</p>

---

Many keyboards have no Caps Lock light, so you only find out from what you've just typed. CapsLockPreview is a tiny tray app that shows it.

## Features

- **Tray icon** shows the state all the time: <img src="docs/icon.png" width="16"> Caps Lock is on, <img src="docs/icon-off.png" width="16"> it's off.
- **Toast on switch:** appears for a moment on the screen you're using. It never takes the focus, and clicks go through it.
- **Works in every window**, including the ones of apps that run as administrator, without running as administrator itself.
- **Follows Windows:** your accent color, dark or light mode, display scaling, and language (English or Arabic).
- **Doesn't read what you type:** there is no keyboard hook, and it never asks Windows which key was pressed.
- **Light:** it sleeps until a key is pressed, and uses about 10 MB of memory.
- **One 37 KB exe:** no installer, no files written. Settings are kept in the registry.

## Requirements

Windows 10 or 11 (tested on Windows 10 22H2 and Windows 11 25H2). There is nothing else to install.

## Download and run

1. Download `CapsLockPreview.exe` from the [latest release](../../releases/latest).
2. Put it wherever you like, for example in `Documents`, and run it.
3. Windows may show "Windows protected your PC", because the exe isn't code-signed. Click **More info → Run anyway**.

Some antivirus apps are suspicious of new apps that aren't code-signed and may flag the exe by mistake. The full source is here, and you can [build it yourself](#build-from-source).

The icon appears in the notification area. It may be hidden behind the **^** arrow; drag it onto the taskbar to keep it visible.

## Using it

Right-click the tray icon:

<img src="docs/menu.png" width="202" alt="The tray menu in dark mode: Show toast on switch (ticked), Start with Windows (ticked) and Exit">

- **Show toast on switch:** untick it to have only the icon.
- **Start with Windows:** runs the app when you sign in. Unticking it disables the startup entry the same way Task Manager does, so it shows there as Disabled. **Exit** removes the entry completely until you open the app again, so deleting the exe leaves nothing behind. If you move the exe, the app updates its startup entry the next time it starts.
- **Click the icon** to see the state in the toast.

## Good to know

- **The toast can appear somewhere else.** Its usual place is at the bottom, in the middle. Windows keeps a few of its own windows above every app, such as the Start menu, and Task Manager with "Always on top". If one of them is in the way, the toast appears where you can see it, for example next to the clock.
- **Two popups?** Some laptops come with software that shows its own Caps Lock popup. Turn that one off, or untick **Show toast on switch** and keep the icon.

## Uninstall

1. Right-click the icon and click **Exit**. This also takes it out of startup.
2. Delete `CapsLockPreview.exe`.
3. Optional: delete its settings, `HKEY_CURRENT_USER\Software\CapsLockPreview`, in the Registry Editor.

## How it works

- **Noticing a switch:** Windows tells the app that some key was pressed ([raw input](https://learn.microsoft.com/windows/win32/inputdev/raw-input)), without saying which one unless the app asks. It doesn't ask. It only checks whether Caps Lock is on now.
- **Administrators' windows:** Windows hides key presses made in them from normal apps. While such a window is focused, and only then, the app checks Caps Lock 10 times a second instead.
- **Small and fast:** it's plain Windows calls in C#, without Windows Forms or other libraries. The icon and the toast are drawn in code at the exact size each screen needs.

## Build from source

You only need Windows: the C# compiler that comes with the .NET Framework is enough, with no SDK or Visual Studio.

```
build.cmd
```

This builds `CapsLockPreview.exe` from `CapsLockPreview.cs`. To change how the icon or the toast looks, edit the `Drawing` class, run `make-images.ps1`, then build again. `test.ps1` tests the exe by really pressing Caps Lock.

The exe in each release is built on GitHub's servers from this source by [GitHub Actions](.github/workflows/build.yml), with a signed record of where it came from. To check that a downloaded exe is exactly that build, use the [GitHub CLI](https://cli.github.com/):

```
gh attestation verify CapsLockPreview.exe --repo Alyaqdhans/CapsLockPreview
```

| File | What it is |
|---|---|
| `CapsLockPreview.cs` | The whole app |
| `build.cmd` | Builds the exe with the Windows-included `csc.exe` |
| `app.manifest` | Windows 10 and 11 compatibility, DPI awareness, visual styles |
| `make-images.ps1` | Draws `CapsLockPreview.ico` and the pictures of the icon and the toast |
| `test.ps1` | Presses Caps Lock and checks the icon and the toast |
| `.github/workflows/build.yml` | Builds the exe on GitHub and tests it on Windows 11 for every change, and attaches it to a draft release for each version tag |

## License

[MIT](LICENSE)
