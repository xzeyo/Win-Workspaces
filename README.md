# Workspaces

Lightweight, Linux-style **independent per-monitor virtual workspaces** for Windows 10/11.

Windows' built-in Virtual Desktops switch all monitors at once. **Workspaces** lets each monitor maintain its own independent set of workspaces—or toggle back to synced Global mode whenever you want—with hardware-accelerated GPU transitions, a flat blurred workspace overview, hover previews, 16+ themes, session restore, and an in-app updater.

---

## Features

* **Independent & Global Modes:** Switch workspaces on a single monitor (targeted by cursor or focused window) or sync all enabled monitors together (`Ctrl + Alt + M`).
* **Workspace Content Swapping:** Swap all windows and focus history between workspaces via hotkeys (`Ctrl + Alt + 1..N`, `Alt + Shift + Right`/`Left`) or by right-clicking any workspace card in the Overview.
* **Per-Monitor Control:** Auto-detects connected monitors (mixed DPI and portrait/landscape supported) with an interactive display topology map in Settings to enable or disable workspaces per monitor.
* **Flat Blurred Workspace Overview (`Alt + O`):** Compact floating panel backed by single-pass native DWM Acrylic/Mica blur, showing scaled mini-layouts with app icons, **drag-and-drop window moving between workspaces**, click-to-focus windows, inline pin/unpin buttons, `1–9` direct keyboard switching, and right-click workspace swapping—adapting automatically to horizontal and vertical monitors.
* **Switch Indicator (OSD) & Persistent Workspace Bar:**
  * Click-through switch OSD with configurable position (`Bottom`, `Top`, `Left`, `Right`, `Center`) and orientation (`Auto`, `Horizontal`, `Vertical`), using a slim profile on left/right edges.
  * Optional floating clickable workspace bar per monitor (`Top` or `Bottom`) with **Auto-Hide on hover** and **Workspace Hover Previews** showing a flat single-workspace mini-layout directly beneath (or above) the hovered pill.
* **Hardware-Accelerated Dual-Frame GPU Animations:** Reusable Direct3D transition overlays using fast Win32 `BitBlt` + `WDA_EXCLUDEFROMCAPTURE` at native monitor VSync (`60`–`600` ms), supporting 10 styles (`Slide`, `SlideVertical`, `SlideAuto`, `Parallax`, `Deck`, `Spring`, `Wipe`, `SlideZoom`, `Zoom`, `Fade`) plus `None` for instant switching.
* **Fluent Settings UI & Real Blur:** Frameless multi-tab Settings window (`General`, `Appearance`, `Animations`, `OSD & Bar`, `Monitors`, `Keybinds`, `App Rules`, `Updates`) with Windows 11 Acrylic / Mica / Mica Alt / Solid backdrops, backdrop tint strength and overlay opacity sliders, and a themed system tray menu.
* **16 Curated Themes + Custom Theme Builder:** `Midnight`, `CatppuccinMocha`, `CatppuccinLatte`, `TokyoNight`, `Nord`, `Dracula`, `RosePine`, `Everforest`, `GruvboxDark`, `OneDark`, `GitHubDark`, `SolarizedDark`, `Kanagawa`, `Synthwave84`, `Monochrome`, and `Light`, plus a **Custom** theme (`Base`, `Canvas`, `Text`, `Accent`) with live preview.
* **App-to-Workspace Pinning & App Rules:** Pin apps to a specific workspace (and optional monitor) under **Settings → App Rules** or via **Tray → Pin Active App to This Workspace** so launching or re-opening them from Start Menu/taskbar automatically switches to their workspace. Also supports pinning individual windows across all workspaces (`Alt + P`) and configuring `PinnedProcesses` / `IgnoredProcesses`.
* **Session Save & Auto-Restore:** Debounced background saving to `session.json` restores window-to-workspace assignments on startup (toggleable in Settings, plus manual snapshot from the tray menu).
* **In-App GitHub Releases Updater:** Automatically detects whether you are running the **Portable** or **Installed (Setup)** edition, checks GitHub Releases on startup or on demand, shows release notes and download progress, verifies the binary, and updates + relaunches seamlessly.
* **Crash-Safe & Hot-Plug Ready:** Single-instance guard, **disk-journaled hidden-window crash recovery (`hidden-journal.json`)** that rescues hidden apps even after a hard process kill, automatic window restoration on exit/crash, monitor disconnect rescue, and per-workspace focus restoration.

---

## Default Keybinds

All keybinds can be customized in **Settings → Keybinds** (double-click the tray icon) or in `config.json`.

| Action | Default Keybind |
| :--- | :--- |
| Switch to workspace `1..N` | `Alt + 1..4` |
| Move active window to workspace `1..N` | `Alt + Shift + 1..4` |
| Swap current workspace with `1..N` | `Ctrl + Alt + 1..4` |
| Next / Previous workspace | `Ctrl + Alt + Right` / `Left` |
| Swap with Next / Previous workspace | `Alt + Shift + Right` / `Left` |
| Move active window to Next / Previous monitor | `Ctrl + Alt + Shift + Right` / `Left` |
| Pin / Unpin active window | `Alt + P` |
| Toggle Workspace Overview | `Alt + O` |
| Toggle Independent / Global mode | `Ctrl + Alt + M` |
| Restore all hidden windows (failsafe) | `Ctrl + Alt + R` |

---

## Installation

Download the latest release from the **Releases** page (no separate .NET runtime required):

### Option 1: Windows Setup Installer (Recommended)
1. Download **`Workspaces-Setup-win-x64.exe`**.
2. Run the installer—defaults to a per-user install in `%LocalAppData%\Programs\Workspaces` (no admin rights required, with an option for system-wide install).
3. Includes Start Menu shortcut, optional Desktop shortcut, optional **Start with Windows**, and standard Add/Remove Programs uninstallation.

### Option 2: Portable Executable
1. Download **`Workspaces-Portable-win-x64.exe`**.
2. Place it anywhere and run it directly—single-file self-contained executable with zero installation.

Verify downloads against **`SHA256SUMS.txt`** attached to each release.

### Updating
Workspaces checks GitHub Releases automatically on startup (configurable under **Settings → Updates** or via **Tray Menu → Check for Updates...**):
* **Installed edition** downloads and runs `Workspaces-Setup-win-x64.exe` silently and relaunches.
* **Portable edition** downloads `Workspaces-Portable-win-x64.exe`, replaces your executable in-place (with `.bak` rollback safety), and relaunches.

### Build from Source
Requires the **.NET 9 SDK** on Windows (and optionally **Inno Setup 6** to build the installer):

```powershell
# Publish Portable single-file EXE
dotnet publish Workspaces.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o publish

# Optional: Build Windows Setup Installer
ISCC.exe /DAppVersion=1.3.0 /Odist Installer\Workspaces.iss
```

---

## Configuration

Settings are stored at `%AppData%\Workspaces\config.json` with **live hot-reload**—saving changes applies immediately without restarting. Session data (when enabled) is stored alongside it in `%AppData%\Workspaces\session.json`.

```json
{
  "Mode": "Independent",
  "TargetMode": "Cursor",
  "WorkspaceCount": 4,
  "WrapAround": true,
  "Theme": "Midnight",
  "Backdrop": "Acrylic",
  "PanelOpacity": 70,
  "ScrimOpacity": 60,
  "WindowOpacity": 40,
  "CustomTheme": {
    "Base": "#10141C",
    "Canvas": "#0B0F16",
    "Text": "#F2F5FB",
    "Accent": "#4F8CFF"
  },
  "ShowOsd": true,
  "OsdPosition": "Bottom",
  "OsdOrientation": "Auto",
  "ShowPersistentBar": false,
  "AutoHidePersistentBar": false,
  "ShowBarHoverPreview": true,
  "PersistentBarPosition": "Bottom",
  "AnimationStyle": "Slide",
  "AnimationDurationMs": 180,
  "StartWithWindows": false,
  "SaveAndRestoreSession": true,
  "DisabledMonitors": [],
  "Keybinds": {
    "SwitchModifier": "Alt",
    "MoveModifier": "Alt+Shift",
    "SwapModifier": "Ctrl+Alt",
    "SwapNextWorkspace": "Alt+Shift+Right",
    "SwapPrevWorkspace": "Alt+Shift+Left",
    "NextWorkspace": "Ctrl+Alt+Right",
    "PrevWorkspace": "Ctrl+Alt+Left",
    "MoveToNextMonitor": "Ctrl+Alt+Shift+Right",
    "MoveToPrevMonitor": "Ctrl+Alt+Shift+Left",
    "TogglePin": "Alt+P",
    "Overview": "Alt+O",
    "ToggleMode": "Ctrl+Alt+M",
    "RestoreAll": "Ctrl+Alt+R"
  },
  "Rules": {
    "IgnoredProcesses": [],
    "PinnedProcesses": [],
    "WorkspaceApps": [
      {
        "ProcessName": "Spotify",
        "Workspace": 4,
        "MonitorDeviceName": "",
        "SwitchToWorkspace": true
      }
    ]
  },
  "Updates": {
    "CheckOnStartup": true,
    "IncludePrereleases": false,
    "Repository": "ZeyoYT/Win-Workspaces"
  }
}
```

### Notes
* **Elevated Windows:** Due to Windows UIPI, running without Administrator privileges cannot hide windows owned by elevated processes (e.g., Task Manager). Those windows are skipped safely.
* **Startup:** Enable **Start with Windows** in Settings (or during Setup) to register `Workspaces.exe` under `HKCU\SOFTWARE\Microsoft\Windows\CurrentVersion\Run`.
