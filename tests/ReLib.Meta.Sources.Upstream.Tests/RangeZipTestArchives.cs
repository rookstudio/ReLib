using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Text;

namespace ReLib.Meta.Sources.Upstream.Tests;

/// <summary>Archive builders shared by the ranged partial-ZIP tests.</summary>
internal static class RangeZipTestArchives
{
    internal static byte[] BuildZip(params (string Name, string Content)[] entries)
    {
        var buffer = new MemoryStream();
        using (var archive = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, content) in entries)
            {
                var entry = archive.CreateEntry(name, CompressionLevel.Optimal);
                using var stream = entry.Open();
                using var writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
                writer.Write(content);
            }
        }

        return buffer.ToArray();
    }

    /// <summary>
    /// Hand-rolled single-entry archive with compression method 0 (stored). ZipArchive gives no
    /// control over the method, and the stored path has its own branch in the reader.
    /// </summary>
    internal static byte[] BuildStoredZip(string name, string content)
    {
        var data = Encoding.UTF8.GetBytes(content);
        var nameBytes = Encoding.UTF8.GetBytes(name);

        using var buffer = new MemoryStream();
        using var writer = new BinaryWriter(buffer, Encoding.UTF8, leaveOpen: true);

        writer.Write(0x04034B50u);                  // local file header signature
        writer.Write((ushort)20);                   // version needed
        writer.Write((ushort)0);                    // flags
        writer.Write((ushort)0);                    // method: stored
        writer.Write((ushort)0);                    // modification time
        writer.Write((ushort)0);                    // modification date
        writer.Write(0u);                           // crc32 (the reader trusts sizes, not the crc)
        writer.Write((uint)data.Length);            // compressed size
        writer.Write((uint)data.Length);            // uncompressed size
        writer.Write((ushort)nameBytes.Length);
        writer.Write((ushort)0);                    // extra field length
        writer.Write(nameBytes);
        writer.Write(data);

        writer.Flush();
        var centralOffset = (uint)buffer.Position;

        writer.Write(0x02014B50u);                  // central directory header signature
        writer.Write((ushort)20);                   // version made by
        writer.Write((ushort)20);                   // version needed
        writer.Write((ushort)0);                    // flags
        writer.Write((ushort)0);                    // method: stored
        writer.Write((ushort)0);                    // modification time
        writer.Write((ushort)0);                    // modification date
        writer.Write(0u);                           // crc32
        writer.Write((uint)data.Length);            // compressed size
        writer.Write((uint)data.Length);            // uncompressed size
        writer.Write((ushort)nameBytes.Length);
        writer.Write((ushort)0);                    // extra field length
        writer.Write((ushort)0);                    // comment length
        writer.Write((ushort)0);                    // disk number start
        writer.Write((ushort)0);                    // internal attributes
        writer.Write(0u);                           // external attributes
        writer.Write(0u);                           // local header offset
        writer.Write(nameBytes);

        writer.Flush();
        var centralSize = (uint)buffer.Position - centralOffset;

        writer.Write(0x06054B50u);                  // end of central directory signature
        writer.Write((ushort)0);                    // this disk
        writer.Write((ushort)0);                    // disk with central directory
        writer.Write((ushort)1);                    // entries on this disk
        writer.Write((ushort)1);                    // entries in total
        writer.Write(centralSize);
        writer.Write(centralOffset);
        writer.Write((ushort)0);                    // comment length
        writer.Flush();

        return buffer.ToArray();
    }

    /// <summary>Deterministic incompressible bytes, so the test archive stays large.</summary>
    internal static string Filler(int length)
    {
        var state = 1u;
        var chars = new char[length];
        for (var i = 0; i < length; i++)
        {
            state = unchecked((state * 1664525u) + 1013904223u);
            chars[i] = (char)(33 + (state >> 24) % 94);
        }

        return new string(chars);
    }
}

/// <summary>Serves byte ranges out of an in-memory body and records what was transferred.</summary>
internal sealed class RangeStubHandler : HttpMessageHandler
{
    private readonly byte[] _body;
    private readonly bool _supportRanges;
    private readonly HttpStatusCode _status;
    private readonly IReadOnlyDictionary<string, string>? _textRoutes;

    public RangeStubHandler(
        byte[] body,
        bool supportRanges = true,
        HttpStatusCode status = HttpStatusCode.OK,
        IReadOnlyDictionary<string, string>? textRoutes = null)
    {
        _body = body;
        _supportRanges = supportRanges;
        _status = status;
        _textRoutes = textRoutes;
    }

    public int RequestCount { get; private set; }

    public long BytesTransferred { get; private set; }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        RequestCount++;

        if (_textRoutes != null
            && request.RequestUri != null
            && _textRoutes.TryGetValue(request.RequestUri.AbsoluteUri, out var text))
        {
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(text),
            });
        }

        if (_status != HttpStatusCode.OK)
            return Task.FromResult(new HttpResponseMessage(_status));

        var range = request.Headers.Range?.Ranges.SingleOrDefault();
        if (range == null || !_supportRanges)
        {
            BytesTransferred += _body.Length;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(_body),
            });
        }

        long start;
        long end;
        if (range.From is { } from)
        {
            start = from;
            end = Math.Min(range.To ?? _body.Length - 1, _body.Length - 1);
        }
        else
        {
            start = Math.Max(0, _body.Length - range.To!.Value);
            end = _body.Length - 1;
        }

        if (start > end || start >= _body.Length)
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.RequestedRangeNotSatisfiable));

        var length = (int)(end - start + 1);
        BytesTransferred += length;

        var content = new ByteArrayContent(_body, (int)start, length);
        content.Headers.ContentRange = new ContentRangeHeaderValue(start, end, _body.Length);
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.PartialContent) { Content = content });
    }
}
