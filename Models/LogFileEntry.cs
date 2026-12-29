namespace UltimateLogViewer.Models;

public sealed record LogFileEntry(
    string FullPath,
    string FileName,
    string FolderPath,
    long Length,
    DateTime LastWriteTimeUtc)
{
    public override string ToString()
    {
        return $"{FileName} — {FolderPath}";
    }
}

/// <summary>
/// Header row above the files of one app when the list is grouped by app.
/// </summary>
public sealed record LogGroupHeader(string Name, int Count);
