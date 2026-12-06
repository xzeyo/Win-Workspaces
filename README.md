# Workspaces

Lightweight, Linux-style **independent per-monitor virtual workspaces** for Windows 10/11.

Windows' built-in Virtual Desktops switch all monitors at once. **Workspaces** lets each monitor maintain its own independent set of workspaces—or toggle back to synced Global mode whenever you want—with live configuration, switch animations, a visual workspace overview, and automatic session restore.

---

## Features

* **Independent & Global Modes:** Switch workspaces on a single monitor (targeted by cursor or focused window) or sync all enabled monitors together.
* **Per-Monitor Control:** Auto-detects connected monitors (mixed DPI and portrait/landscape supported) and lets you disable workspaces on specific displays.
* **Workspace Overview (`Alt + O`):** Displays a scaled mini-layout of every workspace on the active monitor with app icons, window positions, and click-to-switch support—automatically adapting its grid for vertical and horizontal displays.
* **Frosted-Glass UI:** The switch indicator, persistent bar and overview blur and tint whatever is behind them (the overview dims and blurs the whole desktop), while Settings uses native Windows 11 Acrylic / Mica. Corner radii, edges and spacing come from shared tokens so every surface looks the same.
* **Switch Indicator (OSD) & Persistent Bar:**
  * Fade-out switch OSD with configurable position (`Bottom`, `Top`, `Left`, `Right`, `Center`) and orientation (`Auto`, `Horizontal`, `Vertical`).
  * Optional always-visible, clickable workspace pill bar per monitor (`Top` or `Bottom`).
* **Switch Animations:** Smooth `Slide` or `Fade` transitions (configurable `60`–`600` ms duration) or `None` for instant switching.
* **16 Curated Themes + Custom:** `Midnight`, `CatppuccinMocha`, `CatppuccinLatte`, `TokyoNight`, `Nord`, `Dracula`, `RosePine`, `Everforest`, `GruvboxDark`, `OneDark`, `GitHubDark`, `SolarizedDark`, `Kanagawa`, `Synthwave84`, `Monochrome`, and `Light` — all verified against their official palette specs — plus a **Custom** theme where you pick Background / Canvas / Text / Accent and everything else derives automatically (live preview, persisted in config.json).
* **Pinned Windows & App Rules:** Pin any window across all workspaces (`Alt + P`) or configure `PinnedProcesses` and `IgnoredProcesses` in Settings / `config.json`.
* **Session Save & Auto-Restore:** Optionally saves your window-to-workspace layout to `session.json` and restores it on startup (can be disabled in Settings).
* **Crash-Safe & Hot-Plug Ready:** Automatically restores all hidden windows on exit or crash, rescues windows if a monitor disconnects, and remembers the last focused window per workspace.

---

## Default Keybinds

All keybinds can be customized in **Settings** (double-click the tray icon) or in `config.json`.

| Action | Default Keybind |
| :--- | :--- |
| Switch to workspace `1..N` | `Alt + 1..4` |
| Move active window to workspace `1..N` | `Alt + Shift + 1..4` |
| Next / Previous workspace | `Ctrl + Alt + Right` / `Left` |
| Move active window to Next / Previous monitor | `Ctrl + Alt + Shift + Right` / `Left` |
| Pin / Unpin active window | `Alt + P` |
| Toggle Workspace Overview | `Alt + O` |
| Toggle Independent / Global mode | `Ctrl + Alt + M` |
| Restore all hidden windows (failsafe) | `Ctrl + Alt + R` |

---

## Installation

### Download Pre-Built Binary
1. Go to the **Releases** page (or the latest **Actions** workflow run) and download `Workspaces.exe`.
2. Run `Workspaces.exe`—it is a self-contained single-file executable and does not require the .NET runtime.
3. Look for the **Workspaces** icon in the system tray. Double-click it (or right-click → **Settings...**) to configure.

### Build from Source
Requires the **.NET 9 SDK** on Windows:

```bash
dotnet publish Workspaces.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o publish