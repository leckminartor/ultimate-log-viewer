# Security Policy

## Supported versions

| Version | Supported |
| --- | --- |
| 1.0.x | Yes |

## Report a security problem

Please do not report security problems in a public issue.

Use the private vulnerability reporting on GitHub:

1. Open the [Security](https://github.com/leckminartor/ultimate-log-viewer/security)
   tab.
2. Click **Report a vulnerability**.
3. Describe the problem, the steps to reproduce it and the app version.

You get a reply as soon as possible. If the report is valid, a fix is prepared
and published as a new release.

## Scope

Ultimate Log Viewer runs as a normal desktop app. It reads `.log` files and
writes only its own cache file in `%LOCALAPPDATA%\UltimateLogViewer\`. The
optional full fast scan reads the NTFS file table and needs administrator
rights. It does not change files on the drives.
