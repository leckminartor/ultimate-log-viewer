# Changelog

All notable changes to this project are listed in this file.

The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/).
This project uses [Semantic Versioning](https://semver.org/).

## [Unreleased]

### Added

- Toggle that hides cache logs from browsers, game launchers and web views by default.
- Grouped file list by app folder, with group headers that show the file count.
- Options dialog to choose drives to scan, exclude folders and add the app to
  the Explorer "Open with" list for `.log` files.
- Quick file actions: open in Explorer, open in the default editor and copy the
  path, from the toolbar and from the right-click menu.
- Find box for the open log with highlighted matches, match count and
  previous/next navigation.
- Level colors: error lines in red and warning lines in yellow.
- Pause/Resume, Top and Bottom controls for the live viewer. Jumping to a
  search match pauses automatic scrolling.
- Open a file directly with **Open…**, drag and drop, or a file path on the
  command line.
- **Run as admin** button that restarts the app with administrator rights.
- Opt-in **Check for updates** link in the About dialog that reads the latest
  GitHub release.
- Automated tests for the services, run by the build and release workflows.
- Windows smoke test in the build workflow that starts the published app and
  checks that its main window opens.
- GitHub Actions workflow that builds the app and attaches `UltimateLogViewer.exe`
  to a GitHub release when a version tag like `v1.0.1` is pushed.

### Fixed

- The **Add to Open with** and **Remove from Open with** buttons in the Options
  dialog change the registry at once and the status text matches the real
  state. **Save** and **Cancel** do not undo this switch.
- Buttons no longer run their click action twice for one mouse click. This
  broke toggles such as **Pause** and **Add to Open with**.
- A file opened from the command line, a drag and drop, or **Open…** now
  starts the viewer at once. Before, the file was selected but the viewer
  stayed empty.
- Files outside the scan scope no longer stay in the saved list after an
  options change or when a scan is stopped.
- A cache-noise file opened directly stays visible in the list, even when it
  is already in the saved list.
- Moving from an active search match past the highlight limit no longer
  leaves two yellow matches, and inactive matches keep the level color of
  their line.
- Adding a parent folder as an excluded folder removes all excluded folders
  below it.
- Tooltips and empty-list hints now say "the chosen drives" instead of "all
  local drives", so they match a restricted scan scope. Long excluded folder
  paths in the Options dialog can be scrolled sideways.
- The main window now always opens centered on the primary screen, also when
  another screen has the mouse pointer. On small screens it shrinks to fit
  inside the screen.

## [1.0.0] - 2026-12-28

### Added

- Single self-contained Windows app that finds `.log` files on all local drives.
- Live viewer that follows the selected file and refreshes every second.
- Handling for growing, truncated, replaced and missing log files.
- Fast opening of large files: the viewer starts at the end of the file.
- Filter box that filters the list by file name or folder.
- Saved list at startup, with a background rescan when "Scan on startup" is on.
- Optional full fast scan with the NTFS file table when running as
  administrator, with a safe per-drive skip.
- Windows Search index first pass and parallel folder scan without
  administrator rights.
- Stop control for a running scan.
- Dark theme and per-monitor DPI support.
- About dialog with the app version, author, donation link and repository link.

[Unreleased]: https://github.com/leckminartor/ultimate-log-viewer/compare/v1.0.0...HEAD
[1.0.0]: https://github.com/leckminartor/ultimate-log-viewer/releases/tag/v1.0.0
