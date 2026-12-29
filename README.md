# Ultimate Log Viewer

[![Build](https://github.com/leckminartor/ultimate-log-viewer/actions/workflows/build.yml/badge.svg)](https://github.com/leckminartor/ultimate-log-viewer/actions/workflows/build.yml)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)
[![Platform: Windows](https://img.shields.io/badge/platform-Windows%2010%20%7C%2011-lightgrey.svg)](#requirements)

A fast, dark-themed log viewer for Windows. It finds `.log` files on all local
drives, lists them in one place, and follows the file you select live, with a
refresh every second.

The app is a single self-contained `.exe`. It does not need a .NET install.

## Screenshots

Main window with a live log file, grouped by app:

![Ultimate Log Viewer main window](docs/screenshots/main-window.png)

About dialog:

![About Ultimate Log Viewer dialog](docs/screenshots/about.png)

## Features

- **Finds log files on all local drives.** It searches fixed drives for `*.log`
  files and skips folders that never hold user logs, such as `WinSxS`,
  `node_modules`, `.git` and package caches.
- **Live viewer.** Select a file and the viewer shows its content and adds new
  lines as they are written. It refreshes every second.
- **Handles growing and rotating logs.** The viewer keeps its read position,
  detects when a file is truncated or replaced, and waits for a file that is
  missing to come back.
- **Large files open fast.** The viewer starts at the end of a large file
  instead of loading the whole file.
- **Filter.** Type in the search box to filter the list by file name or folder.
- **Cache logs hidden by default.** Cache logs from browsers, game launchers and
  web views are hidden so the list shows application logs first. Turn off
  **Hide cache logs** to show them.
- **Group by app.** Files are grouped under their app or folder. Turn off
  **Group by app** to show one flat list.
- **Scan options.** Open **Options** at the bottom of the sidebar to choose the
  drives to scan and to exclude folders. Excluded folders and their subfolders
  are not scanned or listed.
- **Quick file actions.** Use **Folder**, **Editor** and **Copy path** above the
  log, or right-click a file in the list for the same actions.
- **Find in log.** Search inside the open file. Matches are highlighted and
  counted, and **Prev** / **Next** move between them. Jumping to a match pauses
  automatic scrolling.
- **Level colors.** Lines with `ERROR`, `FATAL`, `CRITICAL`, `EXCEPTION` or
  `FAIL` show in red. Lines with `WARN` show in yellow.
- **Pause and jump.** **Pause** stops automatic scrolling while new lines still
  load. **Top** and **Bottom** jump to the start or to the newest lines.
- **Open a file directly.** Press **Open…**, drop a file on the window, or pass
  a file path on the command line. **Options** can also add the app to the
  Explorer "Open with" list for `.log` files.
- **Run as admin.** The **Run as admin** button restarts the app with
  administrator rights, so **Full fast scan** can be used.
- **Update check.** **About** has a **Check for updates** link. It asks GitHub
  for the latest release only when you click it.
- **Saved list at startup.** The app shows the log files from the last scan at
  once and then scans again in the background (when "Scan on startup" is on).
- **Optional full fast scan.** When the app runs as administrator, it can read
  the NTFS file table directly and find all `.log` files much faster than a
  folder walk. Without administrator rights, the app uses the Windows Search
  index as a fast first pass and then scans the folders in parallel.
- **Per-drive skip.** A drive is skipped on later fast scans only when its
  volume serial number, USN journal ID and next USN all match the saved values.
  Otherwise the drive is read in full.
- **Stop a scan.** A running scan can be stopped at any time.
- **Dark theme and DPI support.** The window scales with the display DPI.

## Requirements

- Windows 10 or Windows 11 (64-bit).
- No .NET runtime is needed to run the published `.exe`.
- To build from source: [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0).
- Administrator rights are optional. They are only needed for the full fast scan.

## Download

1. Open the [Releases](https://github.com/leckminartor/ultimate-log-viewer/releases)
   page.
2. Download `UltimateLogViewer.exe`.
3. Run the file. No installer is needed.

## Usage

1. Start `UltimateLogViewer.exe`. The app shows the saved list from the last
   scan and, if "Scan on startup" is on, searches the chosen drives again.
2. Press **Scan again** to search the chosen drives at any time. Press
   **Stop scan** to end a running scan.
3. Type in the filter box to narrow the list by file name or folder. Use
   **Hide cache logs** and **Group by app** to change how the list looks.
4. Select a log file. The viewer shows the file and follows it live. The
   **LIVE** badge and "Updates every second" show that the viewer is following
   the file.
5. Use **Pause** to stop automatic scrolling, **Top** to go to the start, and
   **Bottom** to return to the newest lines.
6. Type in **Find in log…** to search the open file. Press **Enter** or **F3**
   for the next match and **Shift+Enter** or **Shift+F3** for the previous one.
7. Use **Folder**, **Editor** and **Copy path** for the selected file, or
   right-click it in the list.
8. Press **Open…** to open a file directly. You can also drop a file on the
   window or start the app with a file path.
9. Press **Run as admin** to restart with administrator rights. Turn
   **Full fast scan** on or off. This switch is only active when the app runs
   as administrator.
10. Open **Options** at the bottom of the sidebar to choose drives, exclude
    folders, or add the app to the Explorer "Open with" list. The "Open with"
    button applies at once, also when you close the dialog with **Cancel**.
11. Open **About** at the bottom of the sidebar to see the version, the author,
    the links and **Check for updates**.

### Keyboard shortcuts

| Key | Action |
| --- | --- |
| `Ctrl+O` | Open a file |
| `Ctrl+F` | Focus the list filter |
| `Ctrl+Shift+F` | Focus **Find in log…** |
| `F3` / `Shift+F3` | Next / previous match in the open log |
| `F5` | Scan again or stop the scan |

## How the scan works

### Full fast scan (administrator)

With administrator rights and "Full fast scan" on, the app reads the NTFS file
table (`$MFT`) of each local NTFS drive directly. This finds all `.log` files
on the drive in one pass, including files that the Windows Search index does
not know.

The app saves the found files and a small per-drive marker to
`%LOCALAPPDATA%\UltimateLogViewer\scan-cache.json`. On the next fast scan, a
drive is skipped only when the volume serial number, the USN journal ID and the
next USN all match the saved values. If one value differs, or the volume
information cannot be read, the app reads the whole drive again.

### Standard scan (no administrator rights)

Without administrator rights, or with "Full fast scan" off, the app:

1. shows the files that the Windows Search index already knows, then
2. scans the folders of all fixed drives with several workers in parallel.

Windows Search can be off or have no index. In that case the folder scan
still finds the files.

### Startup and saved list

The app shows the saved list at once on start. If "Scan on startup" is on, it
scans in the background and updates the list. If the app is not running as
administrator, or the full fast scan is off, the saved per-drive markers are
cleared.

## Privacy

- The app works fully offline. It sends no data unless you click **Check for
  updates** in the About dialog. That check asks GitHub for the latest release
  number. It does not send your file list or log content.
- The only file it writes is `%LOCALAPPDATA%\UltimateLogViewer\scan-cache.json`.
  This file holds the list of found log files, the scan switches, the display
  switches, the scan options and the per-drive markers. It never holds log
  file content.
- The app opens a web link only when you click it.
- If you press **Add to Open with** in the Options dialog, the app writes one
  entry for itself under `HKEY_CURRENT_USER` in the registry at once, so
  Explorer offers it in the "Open with" list for `.log` files. It does not
  change the default program for `.log` files. **Remove from Open with**
  deletes this entry again. **Save** and **Cancel** do not undo this switch;
  they only apply or discard the drives and excluded folders.

## Build from source

```powershell
git clone https://github.com/leckminartor/ultimate-log-viewer.git
cd ultimate-log-viewer
dotnet build UltimateLogViewer.csproj -c Release
dotnet test tests/UltimateLogViewer.Tests/UltimateLogViewer.Tests.csproj -c Release
dotnet publish UltimateLogViewer.csproj -c Release -r win-x64 --self-contained true -o dist
```

The published single-file app is `dist\UltimateLogViewer.exe`. The tests cover
the log tail reader, the NTFS path index, the scan scope, the cache file, the
cache noise rules, the app grouping, the level and match rules and the version
comparison, a button click that must run once, and a file opened directly that
must start the viewer. The `Build` workflow runs the tests, publishes the app,
starts the published `.exe` on Windows with a file path, checks that the main
window and the viewer open for that file, and closes the app again.

### Releases

The `Release` workflow builds and publishes a new version when you push a
version tag like `v1.0.1`. It creates a GitHub release for the tag, attaches
`UltimateLogViewer.exe` and adds the SHA-256 checksum to the release notes.
The tag version is set as the app version, so the About dialog shows it.

## Project structure

| Path | Content |
| --- | --- |
| `Program.cs` | App entry point. |
| `MainForm.cs` | Main window: header, file list, filter, viewer, scan control and `About` link. |
| `AboutDialog.cs` | About dialog with version, author, donation and repository links, and the update check. |
| `OptionsDialog.cs` | Options dialog: drives to scan, excluded folders and the Explorer "Open with" entry. |
| `Theme.cs` | Colors, fonts and DPI helpers. |
| `Controls/Controls.cs` | Custom controls: buttons, toggles, search box, log list, badges, banners and empty states. |
| `Models/LogFileEntry.cs` | One log file record: path, name, folder, size and last write time. |
| `Services/LogScanner.cs` | Drive scan: NTFS file table, Windows Search first pass, parallel folder scan. |
| `Services/NtfsFileTableFinder.cs` | Reads the NTFS `$MFT` per drive and checks the per-drive skip marker. |
| `Services/NtfsMftReader.cs` | Low-level `$MFT` reader: boot sector, record runs and record parsing. |
| `Services/WindowsSearchFinder.cs` | Queries the Windows Search index for `.log` files. |
| `Services/LogTailer.cs` | Follows a log file, reads new bytes and detects truncation or replacement. |
| `Services/ScanCache.cs` | Saves and loads the scan cache file, including the display switches and scan options. |
| `Services/LogNoise.cs` | Finds cache log files from browsers, launchers and web views. |
| `Services/AppGroup.cs` | Finds the app or folder name that a log file belongs to. |
| `Services/LogFormat.cs` | Level colors and match search for log text. |
| `Services/ScanScope.cs` | Drive limit and excluded folders for scans. |
| `Services/ShellIntegration.cs` | Open in Explorer, open in the default editor and the per-user "Open with" entry. |
| `Services/UpdateChecker.cs` | Reads the latest GitHub release for the update check. |
| `tests/UltimateLogViewer.Tests/` | Automated tests for the services. |
| `UltimateLogViewer.csproj` | Project file: .NET 8 WinForms, single-file publish, version and product data. |
| `app.ico` | App icon. |
| `docs/screenshots/` | Screenshots used in this README. |

## Contributing

Ideas and bug reports are welcome. Read [CONTRIBUTING.md](CONTRIBUTING.md)
first.

## Security

Read [SECURITY.md](SECURITY.md) for how to report a security problem.

## License

This project uses the MIT License. See [LICENSE](LICENSE).

## Author

Klaus Perner

Donations: https://paypal.me/klausminator
