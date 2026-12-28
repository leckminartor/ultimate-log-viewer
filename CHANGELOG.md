# Changelog

All notable changes to this project are listed in this file.

The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/).
This project uses [Semantic Versioning](https://semver.org/).

## [Unreleased]

### Added

- GitHub Actions workflow that builds the app and attaches `UltimateLogViewer.exe`
  to a GitHub release when a version tag like `v1.0.1` is pushed.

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
