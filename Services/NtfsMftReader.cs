using System.Buffers.Binary;
using Microsoft.Win32.SafeHandles;

namespace UltimateLogViewer.Services;

internal readonly record struct NtfsVolumeGeometry(
    int BytesPerSector,
    int ClusterSize,
    int RecordSize,
    long MftStartOffset);

internal readonly record struct NtfsExtent(long Lcn, long LengthClusters);

/// <summary>
/// Reads the NTFS file table ($MFT) straight from the volume. The $MFT data
/// runs are read from record 0, then every record is parsed in order to get
/// folder names, .log file names, and parent links. Reads are cluster aligned
/// and done in large sequential chunks.
/// </summary>
internal static class NtfsMftReader
{
    private const uint AttrFileName = 0x30;
    private const uint AttrData = 0x80;
    private const uint AttrEnd = 0xFFFFFFFF;
    private const int ChunkSize = 4 * 1024 * 1024;
    private const int MaxExtents = 1_000_000;

    public static bool ReadExactly(SafeFileHandle handle, byte[] buffer, long offset, int count)
    {
        int total = 0;
        while (total < count)
        {
            int read = RandomAccess.Read(handle, buffer.AsSpan(total, count - total), offset + total);
            if (read <= 0)
            {
                return false;
            }

            total += read;
        }

        return true;
    }

    public static bool TryParseBoot(byte[] boot, out NtfsVolumeGeometry geometry)
    {
        geometry = default;
        if (boot.Length < 512 ||
            boot[3] != (byte)'N' || boot[4] != (byte)'T' || boot[5] != (byte)'F' || boot[6] != (byte)'S')
        {
            return false;
        }

        int bytesPerSector = BinaryPrimitives.ReadUInt16LittleEndian(boot.AsSpan(0x0B));
        int sectorsPerCluster = boot[0x0D];
        if (!IsPowerOfTwo(bytesPerSector) || bytesPerSector < 256 || bytesPerSector > 8192 ||
            !IsPowerOfTwo(sectorsPerCluster) || sectorsPerCluster < 1 || sectorsPerCluster > 128)
        {
            return false;
        }

        int clusterSize = bytesPerSector * sectorsPerCluster;
        long mftLcn = BinaryPrimitives.ReadInt64LittleEndian(boot.AsSpan(0x30));
        sbyte clustersPerRecord = unchecked((sbyte)boot[0x40]);
        if (mftLcn < 0 || clustersPerRecord == 0 || clustersPerRecord < -24)
        {
            return false;
        }

        long recordSize = clustersPerRecord > 0
            ? (long)clustersPerRecord * clusterSize
            : 1L << -clustersPerRecord;
        if (recordSize < 256 || recordSize > 65536 || !IsPowerOfTwo((int)recordSize))
        {
            return false;
        }

        geometry = new NtfsVolumeGeometry(
            bytesPerSector,
            clusterSize,
            (int)recordSize,
            mftLcn * clusterSize);
        return true;
    }

    public static bool ReadFileTable(
        SafeFileHandle handle,
        NtfsVolumeGeometry geometry,
        NtfsFileTableIndex index,
        CancellationToken cancellationToken)
    {
        // Record 0 is the $MFT itself. Its $DATA data runs tell where the table is.
        byte[] record = new byte[geometry.RecordSize];
        if (!ReadExactly(handle, record, geometry.MftStartOffset, record.Length))
        {
            return false;
        }

        if (!HasFileMagic(record, 0) ||
            !TryFixup(record, 0, geometry.RecordSize, geometry.BytesPerSector) ||
            !TryFindMftData(record, 0, geometry, out List<NtfsExtent> extents, out long dataSize))
        {
            return false;
        }

        int chunkSize = Math.Max(
            geometry.ClusterSize,
            ChunkSize / geometry.ClusterSize * geometry.ClusterSize);
        byte[] chunk = new byte[chunkSize];
        byte[] pending = new byte[geometry.RecordSize];
        int pendingLength = 0;
        long remaining = dataSize;
        ulong recordNumber = 0;

        foreach (NtfsExtent extent in extents)
        {
            cancellationToken.ThrowIfCancellationRequested();
            long extentBytes = extent.LengthClusters * geometry.ClusterSize;
            long extentOffset = 0;
            long extentStart = extent.Lcn * geometry.ClusterSize;

            while (extentOffset < extentBytes && remaining > 0)
            {
                cancellationToken.ThrowIfCancellationRequested();

                int toRead = (int)Math.Min(chunkSize, extentBytes - extentOffset);
                if (!ReadExactly(handle, chunk, extentStart + extentOffset, toRead))
                {
                    return false;
                }

                int processCount = (int)Math.Min(toRead, remaining);
                int offset = 0;

                if (pendingLength > 0)
                {
                    int need = geometry.RecordSize - pendingLength;
                    int take = Math.Min(need, processCount);
                    Buffer.BlockCopy(chunk, 0, pending, pendingLength, take);
                    pendingLength += take;
                    offset += take;
                    if (pendingLength == geometry.RecordSize)
                    {
                        ParseRecord(pending, 0, geometry, recordNumber++, index);
                        pendingLength = 0;
                    }
                }

                while (offset + geometry.RecordSize <= processCount)
                {
                    ParseRecord(chunk, offset, geometry, recordNumber++, index);
                    offset += geometry.RecordSize;
                }

                if (offset < processCount)
                {
                    pendingLength = processCount - offset;
                    Buffer.BlockCopy(chunk, offset, pending, 0, pendingLength);
                }

                remaining -= processCount;
                extentOffset += toRead;
            }

            if (remaining <= 0)
            {
                break;
            }
        }

        return true;
    }

    private static bool TryFindMftData(
        byte[] record,
        int offset,
        NtfsVolumeGeometry geometry,
        out List<NtfsExtent> extents,
        out long dataSize)
    {
        extents = new List<NtfsExtent>();
        dataSize = 0;
        int recordSize = geometry.RecordSize;
        int pos = ReadU16(record, offset + 0x14);

        while (pos + 16 <= recordSize)
        {
            int attr = offset + pos;
            uint type = BinaryPrimitives.ReadUInt32LittleEndian(record.AsSpan(attr));
            if (type == AttrEnd)
            {
                break;
            }

            int length = BinaryPrimitives.ReadInt32LittleEndian(record.AsSpan(attr + 4));
            if (length < 16 || pos + length > recordSize)
            {
                break;
            }

            // The unnamed $DATA attribute of $MFT is a non-resident attribute.
            if (type == AttrData && record[attr + 8] != 0 && record[attr + 9] == 0)
            {
                long lowestVcn = BinaryPrimitives.ReadInt64LittleEndian(record.AsSpan(attr + 16));
                long attrDataSize = BinaryPrimitives.ReadInt64LittleEndian(record.AsSpan(attr + 48));
                int runOffset = ReadU16(record, attr + 32);
                if (lowestVcn != 0 || runOffset < 64 || runOffset >= length || attrDataSize <= 0)
                {
                    return false;
                }

                int p = attr + runOffset;
                int end = attr + length;
                long lcn = 0;

                while (p < end)
                {
                    byte header = record[p++];
                    if (header == 0)
                    {
                        break;
                    }

                    int lengthBytes = header & 0x0F;
                    int offsetBytes = header >> 4;
                    if (lengthBytes == 0 || lengthBytes > 8 || offsetBytes > 8 ||
                        p + lengthBytes + offsetBytes > end)
                    {
                        return false;
                    }

                    long runLength = ReadUnsigned(record, p, lengthBytes);
                    p += lengthBytes;
                    long delta = offsetBytes == 0 ? 0 : ReadSigned(record, p, offsetBytes);
                    p += offsetBytes;

                    // $MFT is never sparse, so a run without clusters means the data is not usable.
                    if (offsetBytes == 0 || runLength <= 0)
                    {
                        return false;
                    }

                    lcn += delta;
                    if (lcn < 0 || extents.Count >= MaxExtents)
                    {
                        return false;
                    }

                    extents.Add(new NtfsExtent(lcn, runLength));
                }

                if (extents.Count == 0)
                {
                    return false;
                }

                dataSize = attrDataSize;
                return true;
            }

            pos += length;
        }

        return false;
    }

    internal static void ParseRecord(
        byte[] buffer,
        int offset,
        NtfsVolumeGeometry geometry,
        ulong recordNumber,
        NtfsFileTableIndex index)
    {
        if (!HasFileMagic(buffer, offset) ||
            !TryFixup(buffer, offset, geometry.RecordSize, geometry.BytesPerSector))
        {
            return;
        }

        int recordSize = geometry.RecordSize;
        int flags = ReadU16(buffer, offset + 0x16);
        if ((flags & 0x01) == 0)
        {
            return;
        }

        // Extension records point to their base record. The base record holds $FILE_NAME.
        if (BinaryPrimitives.ReadInt64LittleEndian(buffer.AsSpan(offset + 0x20)) != 0)
        {
            return;
        }

        bool isDirectory = (flags & 0x02) != 0;
        int pos = ReadU16(buffer, offset + 0x14);
        int used = BinaryPrimitives.ReadInt32LittleEndian(buffer.AsSpan(offset + 0x18));
        int limit = used > 0 ? Math.Min(recordSize, used) : recordSize;

        while (pos + 16 <= limit)
        {
            int attr = offset + pos;
            uint type = BinaryPrimitives.ReadUInt32LittleEndian(buffer.AsSpan(attr));
            if (type == AttrEnd)
            {
                break;
            }

            int length = BinaryPrimitives.ReadInt32LittleEndian(buffer.AsSpan(attr + 4));
            if (length < 16 || pos + length > recordSize)
            {
                break;
            }

            if (type == AttrFileName && buffer[attr + 8] == 0 && buffer[attr + 9] == 0)
            {
                int valueLength = BinaryPrimitives.ReadInt32LittleEndian(buffer.AsSpan(attr + 16));
                int valueOffset = ReadU16(buffer, attr + 20);
                if (valueOffset >= 24 && valueLength >= 0x42 && valueOffset + valueLength <= length)
                {
                    int value = attr + valueOffset;
                    byte nameSpace = buffer[value + 0x41];
                    int chars = buffer[value + 0x40];

                    // Namespace 2 is the short 8.3 alias. It would duplicate the long name.
                    if (nameSpace != 2 && chars > 0 && 0x42 + chars * 2 <= valueLength)
                    {
                        int nameStart = value + 0x42;
                        if (isDirectory || EndsWithLog(buffer, nameStart, chars))
                        {
                            string name = System.Text.Encoding.Unicode.GetString(buffer, nameStart, chars * 2);
                            ulong parent = (ulong)BinaryPrimitives.ReadInt64LittleEndian(buffer.AsSpan(value)) & NtfsFileTableIndex.RecordNumberMask;
                            uint attributes = BinaryPrimitives.ReadUInt32LittleEndian(buffer.AsSpan(value + 0x38));
                            if (isDirectory)
                            {
                                attributes |= NtfsFileTableIndex.FileAttributeDirectory;
                            }

                            index.AddRecord(recordNumber, parent, name, attributes);
                        }
                    }
                }
            }

            pos += length;
        }
    }

    private static bool EndsWithLog(byte[] buffer, int nameStart, int chars)
    {
        if (chars < 4)
        {
            return false;
        }

        int p = nameStart + (chars - 4) * 2;
        return buffer[p] == (byte)'.' &&
            (buffer[p + 2] == (byte)'l' || buffer[p + 2] == (byte)'L') &&
            (buffer[p + 4] == (byte)'o' || buffer[p + 4] == (byte)'O') &&
            (buffer[p + 6] == (byte)'g' || buffer[p + 6] == (byte)'G') &&
            buffer[p + 1] == 0 && buffer[p + 3] == 0 && buffer[p + 5] == 0 && buffer[p + 7] == 0;
    }

    private static bool HasFileMagic(byte[] buffer, int offset)
    {
        return buffer[offset] == (byte)'F' && buffer[offset + 1] == (byte)'I' &&
            buffer[offset + 2] == (byte)'L' && buffer[offset + 3] == (byte)'E';
    }

    /// <summary>
    /// Applies the update sequence array. The last two bytes of each sector hold
    /// a sequence number; the real bytes are stored in the array. The check also
    /// rejects records that were torn by a write.
    /// </summary>
    private static bool TryFixup(byte[] buffer, int offset, int recordSize, int bytesPerSector)
    {
        int usaOffset = ReadU16(buffer, offset + 4);
        int usaCount = ReadU16(buffer, offset + 6);
        if (usaCount < 2 || usaOffset < 0x2A || usaOffset + usaCount * 2 > recordSize)
        {
            return false;
        }

        int sectors = recordSize / bytesPerSector;
        if (usaCount - 1 > sectors)
        {
            return false;
        }

        for (int i = 1; i < usaCount; i++)
        {
            int sectorEnd = offset + i * bytesPerSector - 2;
            if (sectorEnd + 2 > offset + recordSize)
            {
                return false;
            }

            if (buffer[sectorEnd] != buffer[offset + usaOffset] ||
                buffer[sectorEnd + 1] != buffer[offset + usaOffset + 1])
            {
                return false;
            }

            buffer[sectorEnd] = buffer[offset + usaOffset + i * 2];
            buffer[sectorEnd + 1] = buffer[offset + usaOffset + i * 2 + 1];
        }

        return true;
    }

    private static long ReadUnsigned(byte[] buffer, int offset, int count)
    {
        long value = 0;
        for (int i = 0; i < count; i++)
        {
            value |= (long)buffer[offset + i] << (8 * i);
        }

        return value;
    }

    private static long ReadSigned(byte[] buffer, int offset, int count)
    {
        long value = ReadUnsigned(buffer, offset, count);
        if (count < 8 && (buffer[offset + count - 1] & 0x80) != 0)
        {
            value |= -1L << (8 * count);
        }

        return value;
    }

    private static int ReadU16(byte[] buffer, int offset)
    {
        return BinaryPrimitives.ReadUInt16LittleEndian(buffer.AsSpan(offset));
    }

    private static bool IsPowerOfTwo(int value)
    {
        return value > 0 && (value & (value - 1)) == 0;
    }
}
