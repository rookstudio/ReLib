using System.Buffers.Binary;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;

namespace ReLib.Meta.Sources.Upstream.Shared;

/// <summary>Result of a ranged lookup inside a remote ZIP archive.</summary>
internal sealed class RangeZipLookup
{
    /// <summary>Name of the entry that matched, or null when the archive was read successfully
    /// but contains none of the requested names.</summary>
    public string? Name { get; init; }

    /// <summary>Decompressed bytes of the matched entry; null when <see cref="Name"/> is null.</summary>
    public byte[]? Content { get; init; }
}

/// <summary>
/// Reads a single small entry out of a remote ZIP archive with HTTP range requests instead of
/// downloading the whole file. A Forge installer JAR is ~6 MB and the only thing wanted from it
/// is a ~16 KB <c>version.json</c> that sits at the very end, so this costs about 70 KB and three
/// requests: the archive tail (end-of-central-directory plus, in practice, the whole central
/// directory), the entry's local header, and the entry's compressed bytes.
///
/// Every unexpected condition returns null, which means "this path is unusable, download the file
/// normally" — a server without range support, a ZIP64 or split archive, an encrypted or oddly
/// compressed entry. Transport exceptions are deliberately NOT caught: the caller already maps
/// them onto its own error contract, and swallowing them here would hide a dead Maven mirror.
/// </summary>
internal static class RangeZipReader
{
    /// <summary>End-of-central-directory record: 22 fixed bytes plus up to 65535 of comment.</summary>
    private const int MaxEocdSize = 22 + 65535;

    /// <summary>Refuse to buffer an entry larger than this; version.json is ~16 KB.</summary>
    private const long MaxEntrySize = 16 * 1024 * 1024;

    private const uint EocdSignature = 0x06054B50;
    private const uint CentralHeaderSignature = 0x02014B50;
    private const uint LocalHeaderSignature = 0x04034B50;

    /// <summary>Sentinel written into 32-bit ZIP fields whose real value lives in a ZIP64 record.</summary>
    private const uint Zip64Marker = 0xFFFFFFFF;

    /// <summary>
    /// Read the first of <paramref name="candidateNames"/> that the remote archive contains.
    /// </summary>
    /// <param name="http">HttpClient used for the range requests.</param>
    /// <param name="url">Absolute URL of the ZIP archive.</param>
    /// <param name="candidateNames">Entry names to look for, in priority order.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The lookup result, or null when the ranged path cannot be used and the caller
    /// should fall back to downloading the whole archive.</returns>
    public static async Task<RangeZipLookup?> TryReadEntryAsync(
        HttpClient http,
        string url,
        IReadOnlyList<string> candidateNames,
        CancellationToken ct = default)
    {
        // Suffix range: no HEAD request needed, and Content-Range hands back the total length.
        var tail = await GetRangeAsync(http, url, new RangeHeaderValue { Unit = "bytes", Ranges = { new RangeItemHeaderValue(null, MaxEocdSize) } }, ct)
            .ConfigureAwait(false);
        if (tail == null) return null;

        var (tailBytes, tailStart, totalLength) = tail.Value;
        if (!TryFindEocd(tailBytes, out var eocd)) return null;

        var entryCount = BinaryPrimitives.ReadUInt16LittleEndian(tailBytes.AsSpan(eocd + 10));
        var centralSize = BinaryPrimitives.ReadUInt32LittleEndian(tailBytes.AsSpan(eocd + 12));
        var centralOffset = BinaryPrimitives.ReadUInt32LittleEndian(tailBytes.AsSpan(eocd + 16));

        // Split archives and ZIP64 are out of scope — a Maven installer JAR is neither.
        if (BinaryPrimitives.ReadUInt16LittleEndian(tailBytes.AsSpan(eocd + 4)) != 0) return null;
        if (entryCount == ushort.MaxValue || centralSize == Zip64Marker || centralOffset == Zip64Marker) return null;
        if (centralSize == 0 || centralSize > MaxEntrySize) return null;
        if ((long)centralOffset + centralSize > totalLength) return null;

        var central = await ReadCentralDirectoryAsync(
            http, url, tailBytes, tailStart, centralOffset, centralSize, ct).ConfigureAwait(false);
        if (central == null) return null;

        if (!TryFindCentralEntry(central, entryCount, candidateNames, out var found))
            return new RangeZipLookup();

        var content = await ReadEntryBytesAsync(http, url, found, totalLength, ct).ConfigureAwait(false);
        return content == null ? null : new RangeZipLookup { Name = found.Name, Content = content };
    }

    /// <summary>Slice the central directory out of the tail window, or fetch it separately when
    /// the window (65 KB) did not reach far enough back.</summary>
    private static async Task<byte[]?> ReadCentralDirectoryAsync(
        HttpClient http,
        string url,
        byte[] tailBytes,
        long tailStart,
        uint centralOffset,
        uint centralSize,
        CancellationToken ct)
    {
        if (centralOffset >= tailStart)
        {
            var start = (int)(centralOffset - tailStart);
            if (start + centralSize > tailBytes.Length) return null;
            return tailBytes.AsSpan(start, (int)centralSize).ToArray();
        }

        var range = new RangeHeaderValue(centralOffset, centralOffset + centralSize - 1);
        var fetched = await GetRangeAsync(http, url, range, ct).ConfigureAwait(false);
        if (fetched == null) return null;

        var (bytes, _, _) = fetched.Value;
        return bytes.Length == centralSize ? bytes : null;
    }

    /// <summary>Fetch one entry's local header, then its compressed bytes, and inflate them.</summary>
    private static async Task<byte[]?> ReadEntryBytesAsync(
        HttpClient http,
        string url,
        CentralEntry entry,
        long totalLength,
        CancellationToken ct)
    {
        // The local header repeats the name and may carry a different extra field than the central
        // one, so its own lengths decide where the compressed bytes start.
        const int LocalHeaderSize = 30;
        if (entry.LocalOffset + LocalHeaderSize > totalLength) return null;

        var headerRange = new RangeHeaderValue(entry.LocalOffset, entry.LocalOffset + LocalHeaderSize - 1);
        var header = await GetRangeAsync(http, url, headerRange, ct).ConfigureAwait(false);
        if (header == null) return null;

        var (headerBytes, _, _) = header.Value;
        if (headerBytes.Length != LocalHeaderSize) return null;
        if (BinaryPrimitives.ReadUInt32LittleEndian(headerBytes) != LocalHeaderSignature) return null;

        var nameLength = BinaryPrimitives.ReadUInt16LittleEndian(headerBytes.AsSpan(26));
        var extraLength = BinaryPrimitives.ReadUInt16LittleEndian(headerBytes.AsSpan(28));
        var dataOffset = entry.LocalOffset + LocalHeaderSize + nameLength + extraLength;
        if (dataOffset + entry.CompressedSize > totalLength) return null;

        var dataRange = new RangeHeaderValue(dataOffset, dataOffset + entry.CompressedSize - 1);
        var data = await GetRangeAsync(http, url, dataRange, ct).ConfigureAwait(false);
        if (data == null) return null;

        var (compressed, _, _) = data.Value;
        if (compressed.Length != entry.CompressedSize) return null;

        return await InflateAsync(compressed, entry.Method, entry.UncompressedSize, ct).ConfigureAwait(false);
    }

    /// <summary>Decompress an entry payload, rejecting anything whose size does not match the
    /// central directory — a mismatch means the ranges did not line up and the bytes are not
    /// trustworthy.</summary>
    private static async Task<byte[]?> InflateAsync(byte[] compressed, ushort method, uint uncompressedSize, CancellationToken ct)
    {
        if (method == 0)
            return compressed.Length == uncompressedSize ? compressed : null;

        using var input = new MemoryStream(compressed, writable: false);
        using var output = new MemoryStream((int)uncompressedSize);
        try
        {
            var deflate = new DeflateStream(input, CompressionMode.Decompress);
            await using (deflate.ConfigureAwait(false))
            {
                await deflate.CopyToAsync(output, ct).ConfigureAwait(false);
            }
        }
        catch (InvalidDataException)
        {
            return null;
        }

        return output.Length == uncompressedSize ? output.ToArray() : null;
    }

    /// <summary>Issue one range request. Returns null unless the server answered 206 with a
    /// parseable Content-Range: a 200 means it ignored the range and served the whole file, which
    /// is exactly the download this class exists to avoid.</summary>
    private static async Task<(byte[] Bytes, long Start, long TotalLength)?> GetRangeAsync(
        HttpClient http,
        string url,
        RangeHeaderValue range,
        CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Range = range;

        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        if (response.StatusCode != HttpStatusCode.PartialContent) return null;

        var contentRange = response.Content.Headers.ContentRange;
        if (contentRange is not { Unit: "bytes", HasRange: true, From: not null, Length: not null })
            return null;

        var bytes = await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
        return (bytes, contentRange.From.Value, contentRange.Length.Value);
    }

    /// <summary>Locate the last end-of-central-directory signature in the tail window.</summary>
    private static bool TryFindEocd(byte[] tail, out int offset)
    {
        for (var i = tail.Length - 22; i >= 0; i--)
        {
            if (BinaryPrimitives.ReadUInt32LittleEndian(tail.AsSpan(i)) == EocdSignature)
            {
                offset = i;
                return true;
            }
        }

        offset = -1;
        return false;
    }

    /// <summary>Walk the central directory and return the highest-priority requested entry.</summary>
    private static bool TryFindCentralEntry(
        byte[] central,
        ushort entryCount,
        IReadOnlyList<string> candidateNames,
        out CentralEntry found)
    {
        const int CentralHeaderSize = 46;
        found = default;
        var bestPriority = int.MaxValue;
        var position = 0;

        for (var i = 0; i < entryCount; i++)
        {
            if (position + CentralHeaderSize > central.Length) break;
            var header = central.AsSpan(position);
            if (BinaryPrimitives.ReadUInt32LittleEndian(header) != CentralHeaderSignature) break;

            var nameLength = BinaryPrimitives.ReadUInt16LittleEndian(header[28..]);
            var extraLength = BinaryPrimitives.ReadUInt16LittleEndian(header[30..]);
            var commentLength = BinaryPrimitives.ReadUInt16LittleEndian(header[32..]);
            var totalSize = CentralHeaderSize + nameLength + extraLength + commentLength;
            if (position + totalSize > central.Length) break;

            var name = System.Text.Encoding.UTF8.GetString(central, position + CentralHeaderSize, nameLength);
            var priority = IndexOfName(candidateNames, name);
            if (priority >= 0 && priority < bestPriority)
            {
                var flags = BinaryPrimitives.ReadUInt16LittleEndian(header[8..]);
                var method = BinaryPrimitives.ReadUInt16LittleEndian(header[10..]);
                var compressedSize = BinaryPrimitives.ReadUInt32LittleEndian(header[20..]);
                var uncompressedSize = BinaryPrimitives.ReadUInt32LittleEndian(header[24..]);
                var localOffset = BinaryPrimitives.ReadUInt32LittleEndian(header[42..]);

                var usable = (flags & 1) == 0                       // not encrypted
                             && (method == 0 || method == 8)        // stored or deflate
                             && compressedSize != Zip64Marker
                             && uncompressedSize != Zip64Marker
                             && localOffset != Zip64Marker
                             && uncompressedSize > 0
                             && uncompressedSize <= MaxEntrySize;

                // An unusable match is not skipped in favour of a lower-priority name: the caller
                // asked for this entry, and a full download would read the same unusable entry.
                if (!usable) return false;

                found = new CentralEntry(name, localOffset, compressedSize, uncompressedSize, method);
                bestPriority = priority;
                if (priority == 0) return true;
            }

            position += totalSize;
        }

        return bestPriority != int.MaxValue;
    }

    /// <summary>Priority of an entry name, or -1 when it was not requested.</summary>
    private static int IndexOfName(IReadOnlyList<string> candidateNames, string name)
    {
        for (var i = 0; i < candidateNames.Count; i++)
        {
            if (string.Equals(candidateNames[i], name, StringComparison.Ordinal))
                return i;
        }

        return -1;
    }

    /// <summary>One central-directory record, reduced to the fields needed to fetch its payload.</summary>
    private readonly record struct CentralEntry(
        string Name,
        uint LocalOffset,
        uint CompressedSize,
        uint UncompressedSize,
        ushort Method);
}
