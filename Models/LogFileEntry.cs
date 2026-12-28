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
