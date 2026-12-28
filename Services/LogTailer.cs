using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace UltimateLogViewer.Services;

public enum TailChangeKind
{
    Initial,
    Reloaded,
    Appended,
    Missing,
    Error,
    None,
}

public sealed record TailChange(
    TailChangeKind Kind,
    string Text,
    long FileLength,
    DateTime LastWriteTimeUtc,
    bool StartsMidFile = false,
    string? Message = null);

/// <summary>
/// Reads a log file without blocking the writing program. Keeps the last read
/// position and returns only new bytes on each poll. Detects truncation and
/// file replacement, and waits for a missing file to come back.
/// </summary>
public sealed class LogTailer : IDisposable
{
    public const int InitialTailBytes = 1_000_000;
    private const int MaxAppendBytesPerPoll = 4_000_000;
    private const int EncodingSampleBytes = 4096;

    private readonly string _path;
    private Encoding _encoding = new UTF8Encoding(false, false);
    private Decoder _decoder = new UTF8Encoding(false, false).GetDecoder();
    private FileKey? _identity;
    private long _offset;
    private int _bomLength;
    private bool _initialized;
    private bool _disposed;

    public LogTailer(string path)
    {
        _path = path;
    }

    public async Task<TailChange> LoadAsync(CancellationToken cancellationToken)
    {
        ThrowIfDisposed();
        cancellationToken.ThrowIfCancellationRequested();

        try
        {
            using var stream = OpenShared();
            return await LoadFromStreamAsync(stream, TailChangeKind.Initial, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return FromException(ex);
        }
    }

    public async Task<TailChange> PollAsync(CancellationToken cancellationToken)
    {
        ThrowIfDisposed();
        cancellationToken.ThrowIfCancellationRequested();

        if (!_initialized)
        {
            try
            {
                using var stream = OpenShared();
                return await LoadFromStreamAsync(stream, TailChangeKind.Reloaded, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                return FromException(ex);
            }
        }

        try
        {
            using var stream = OpenShared();
            FileKey? identity = GetFileKey(stream.SafeFileHandle);
            long length = stream.Length;

            bool replaced = _identity.HasValue && identity.HasValue && !_identity.Value.Equals(identity.Value);
            if (replaced || length < _offset)
            {
                return await LoadFromStreamAsync(stream, TailChangeKind.Reloaded, cancellationToken).ConfigureAwait(false);
            }

            if (length == _offset)
            {
                return new TailChange(TailChangeKind.None, string.Empty, length, SafeLastWriteTime());
            }

            int wanted = (int)Math.Min(length - _offset, MaxAppendBytesPerPoll);
            byte[] buffer = new byte[wanted];
            stream.Position = _offset;

            int total = 0;
            while (total < wanted)
            {
                int read = await stream.ReadAsync(buffer.AsMemory(total, wanted - total), cancellationToken).ConfigureAwait(false);
                if (read == 0)
                {
                    break;
                }

                total += read;
            }

            if (total == 0)
            {
                return new TailChange(TailChangeKind.None, string.Empty, length, SafeLastWriteTime());
            }

            _offset += total;
            string text = Decode(buffer, total);
            return new TailChange(TailChangeKind.Appended, text, length, SafeLastWriteTime());
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return FromException(ex);
        }
    }

    private async Task<TailChange> LoadFromStreamAsync(FileStream stream, TailChangeKind kind, CancellationToken cancellationToken)
    {
        long fileLength = stream.Length;
        (Encoding encoding, int bomLength) = await DetectEncodingAsync(stream, cancellationToken).ConfigureAwait(false);
        Decoder decoder = encoding.GetDecoder();

        long start;
        bool startsMidFile = false;
        if (fileLength > bomLength + InitialTailBytes)
        {
            start = AlignDown(fileLength - InitialTailBytes, bomLength, encoding);
            startsMidFile = true;
        }
        else
        {
            start = Math.Min(bomLength, fileLength);
        }

        int wanted = checked((int)(fileLength - start));
        byte[] buffer = new byte[wanted];
        stream.Position = start;

        int total = 0;
        while (total < wanted)
        {
            int read = await stream.ReadAsync(buffer.AsMemory(total, wanted - total), cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            total += read;
        }

        string text = DecodeWith(decoder, encoding, buffer, total);
        if (startsMidFile)
        {
            // The tail starts in the middle of a line. Drop that partial first line.
            int newline = text.IndexOf('\n');
            if (newline >= 0)
            {
                text = text.Substring(newline + 1);
            }
        }

        _encoding = encoding;
        _decoder = decoder;
        _bomLength = bomLength;
        _identity = GetFileKey(stream.SafeFileHandle);
        _offset = start + total;
        _initialized = true;

        return new TailChange(kind, text, fileLength, SafeLastWriteTime(), startsMidFile);
    }

    private static async Task<(Encoding Encoding, int BomLength)> DetectEncodingAsync(FileStream stream, CancellationToken cancellationToken)
    {
        int sampleLength = (int)Math.Min(EncodingSampleBytes, stream.Length);
        byte[] sample = new byte[sampleLength];
        stream.Position = 0;

        int n = 0;
        while (n < sampleLength)
        {
            int read = await stream.ReadAsync(sample.AsMemory(n, sampleLength - n), cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            n += read;
        }

        var utf8 = new UTF8Encoding(false, false);

        if (n >= 4 && sample[0] == 0xFF && sample[1] == 0xFE && sample[2] == 0x00 && sample[3] == 0x00)
        {
            return (new UTF32Encoding(false, false, false), 4);
        }

        if (n >= 4 && sample[0] == 0x00 && sample[1] == 0x00 && sample[2] == 0xFE && sample[3] == 0xFF)
        {
            return (new UTF32Encoding(true, false, false), 4);
        }

        if (n >= 3 && sample[0] == 0xEF && sample[1] == 0xBB && sample[2] == 0xBF)
        {
            return (utf8, 3);
        }

        if (n >= 2 && sample[0] == 0xFF && sample[1] == 0xFE)
        {
            return (new UnicodeEncoding(false, false, false), 2);
        }

        if (n >= 2 && sample[0] == 0xFE && sample[1] == 0xFF)
        {
            return (new UnicodeEncoding(true, false, false), 2);
        }

        if (n == 0)
        {
            return (utf8, 0);
        }

        // No byte order mark: UTF-16 text without a BOM has many zero bytes in one lane.
        int oddZeros = 0;
        int evenZeros = 0;
        int zeroCount = Math.Min(n, 512);
        for (int i = 0; i < zeroCount; i++)
        {
            if (sample[i] == 0)
            {
                if ((i & 1) == 1)
                {
                    oddZeros++;
                }
                else
                {
                    evenZeros++;
                }
            }
        }

        if (zeroCount >= 4 && oddZeros > zeroCount / 4 && oddZeros > evenZeros * 3)
        {
            return (new UnicodeEncoding(false, false, false), 0);
        }

        if (zeroCount >= 4 && evenZeros > zeroCount / 4 && evenZeros > oddZeros * 3)
        {
            return (new UnicodeEncoding(true, false, false), 0);
        }

        // Prefer UTF-8. If the sample is not valid UTF-8, use the Windows ANSI code page.
        int validLength = n;
        int lastNewline = Array.LastIndexOf(sample, (byte)'\n', n - 1);
        if (lastNewline >= 0)
        {
            validLength = lastNewline + 1;
        }
        else
        {
            int trim = 0;
            while (trim < 3 && trim < validLength && (sample[validLength - 1 - trim] & 0xC0) == 0x80)
            {
                trim++;
            }

            if (trim < validLength && sample[validLength - 1 - trim] >= 0xC0)
            {
                trim++;
            }

            validLength -= trim;
        }

        try
        {
            new UTF8Encoding(false, true).GetCharCount(sample, 0, validLength);
            return (utf8, 0);
        }
        catch (DecoderFallbackException)
        {
            int codePage = CultureInfo.CurrentCulture.TextInfo.ANSICodePage;
            return (Encoding.GetEncoding(codePage), 0);
        }
    }

    private static long AlignDown(long start, int bomLength, Encoding encoding)
    {
        int unitSize = encoding is UTF32Encoding ? 4 : encoding is UnicodeEncoding ? 2 : 1;
        if (unitSize == 1)
        {
            return start;
        }

        long relative = start - bomLength;
        if (relative <= 0)
        {
            return start;
        }

        relative -= relative % unitSize;
        return bomLength + relative;
    }

    private string Decode(byte[] bytes, int count)
    {
        return DecodeWith(_decoder, _encoding, bytes, count);
    }

    private static string DecodeWith(Decoder decoder, Encoding encoding, byte[] bytes, int count)
    {
        if (count == 0)
        {
            return string.Empty;
        }

        char[] chars = new char[encoding.GetMaxCharCount(count)];
        int charCount = decoder.GetChars(bytes, 0, count, chars, 0, flush: false);
        return new string(chars, 0, charCount);
    }

    private TailChange FromException(Exception ex)
    {
        if (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            _initialized = false;
            _identity = null;
            return new TailChange(
                TailChangeKind.Missing,
                string.Empty,
                0,
                DateTime.MinValue,
                Message: "File not found or was moved. Waiting for it to come back…");
        }

        string message = ex switch
        {
            UnauthorizedAccessException => "Access denied. Retrying every second…",
            IOException => "The file is busy or cannot be read. Retrying every second…",
            _ => ex.Message,
        };

        return new TailChange(TailChangeKind.Error, string.Empty, 0, DateTime.MinValue, Message: message);
    }

    private DateTime SafeLastWriteTime()
    {
        try
        {
            return File.GetLastWriteTimeUtc(_path);
        }
        catch
        {
            return DateTime.MinValue;
        }
    }

    private FileStream OpenShared()
    {
        return new FileStream(
            _path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete,
            bufferSize: 64 * 1024,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
    }

    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
    }

    public void Dispose()
    {
        _disposed = true;
        GC.SuppressFinalize(this);
    }

    private readonly record struct FileKey(uint VolumeSerial, ulong FileIndex);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeFileTime
    {
        public uint Low;
        public uint High;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ByHandleFileInformation
    {
        public uint FileAttributes;
        public NativeFileTime CreationTime;
        public NativeFileTime LastAccessTime;
        public NativeFileTime LastWriteTime;
        public uint VolumeSerialNumber;
        public uint FileSizeHigh;
        public uint FileSizeLow;
        public uint NumberOfLinks;
        public uint FileIndexHigh;
        public uint FileIndexLow;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle fileHandle, out ByHandleFileInformation information);

    private static FileKey? GetFileKey(SafeFileHandle handle)
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        if (GetFileInformationByHandle(handle, out ByHandleFileInformation info))
        {
            ulong index = ((ulong)info.FileIndexHigh << 32) | info.FileIndexLow;
            return new FileKey(info.VolumeSerialNumber, index);
        }

        return null;
    }
}
