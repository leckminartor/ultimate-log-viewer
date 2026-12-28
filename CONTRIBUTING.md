# Contributing

Thank you for your interest in Ultimate Log Viewer.

## Report a bug

Open an issue on the
[Issues](https://github.com/leckminartor/ultimate-log-viewer/issues) page and
include:

- the app version (see the **About** dialog),
- your Windows version,
- whether the app ran as administrator,
- what you did, what you expected, and what happened.

## Suggest a feature

Open an issue and describe the problem the feature should solve.

## Send a change

1. Fork the repository and create a branch from `main`.
2. Keep changes small and focused on one topic.
3. Follow the style of the existing code.
4. Build the project with `dotnet build UltimateLogViewer.csproj -c Release`
   and make sure there are no warnings or errors.
5. Open a pull request and describe what changed and why.

## Rules for the scan code

Changes in `Services/NtfsFileTableFinder.cs`, `Services/LogScanner.cs` and
`Services/ScanCache.cs` must keep the per-drive skip safe: a drive is skipped
only when the volume serial number, the USN journal ID and the next USN all
match the saved values.
