// Auto Terrain Designations
// Copyright (c) 2026 Kayser
// Licensed under the MIT License.
using System;
using System.IO;
using System.IO.Compression;

namespace AutoTerrainDesignations.Blueprints;

internal sealed partial class TerrainLibrary
{
    private const string SharePrefix = "ATD1:";

    // Recognize a future terrain string too, so the book can route it to the
    // correct tab before showing an unsupported-version message.
    public static bool IsTerrainString(string text)
    {
        text = text.TrimStart();
        if (!text.StartsWith("ATD", StringComparison.Ordinal)) return false;
        int end = 3;
        while (end < text.Length && text[end] is >= '0' and <= '9') end++;
        return end > 3 && end < text.Length && text[end] == ':';
    }

    public string Export(Guid id)
    {
        if (id == Guid.Empty) throw new InvalidOperationException("Select a terrain blueprint or folder.");
        var bytes = TerrainLibraryJson.Write(Find(id), share: true);
        using var buffer = new MemoryStream();
        using (var gzip = new GZipStream(buffer, CompressionMode.Compress, leaveOpen: true))
            gzip.Write(bytes, 0, bytes.Length);
        return SharePrefix + Convert.ToBase64String(buffer.ToArray());
    }

    public Guid Import(Guid destination, string text)
    {
        if (State != TerrainLibraryState.Ready) throw new InvalidOperationException("The terrain library is read-only.");
        var data = Unpack(text.Trim());
        var item = TerrainLibraryJson.Read(data, share: true);
        return Append(destination, item);
    }

    internal static bool SupportsShareVersion(string text) =>
        text.TrimStart().StartsWith(SharePrefix, StringComparison.Ordinal);

    private static byte[] Unpack(string text)
    {
        if (!SupportsShareVersion(text))
            throw new InvalidDataException(IsTerrainString(text)
                ? "Unsupported terrain sharing version." : "Expected a terrain blueprint or folder.");
        if (text.Length > TerrainLibraryJson.MaxBytes * 2) throw new InvalidDataException("Terrain string too large.");
        byte[] bytes;
        try { bytes = Convert.FromBase64String(text.Substring(SharePrefix.Length)); }
        catch (FormatException ex) { throw new InvalidDataException("Invalid Base64 terrain data.", ex); }

        // Some GZipStream implementations return all the JSON even when
        // the gzip trailer is truncated. Require one complete member.
        if (bytes.Length < 18) throw new InvalidDataException("Incomplete compressed terrain data.");
        int trailer = bytes.Length - 4;
        uint size = (uint)(bytes[trailer] | bytes[trailer + 1] << 8 | bytes[trailer + 2] << 16 | bytes[trailer + 3] << 24);
        if (size == 0 || size > TerrainLibraryJson.MaxBytes) throw new InvalidDataException("Invalid terrain data size.");
        using var gzip = new GZipStream(new MemoryStream(bytes), CompressionMode.Decompress);
        using var data = new MemoryStream();
        var buffer = new byte[16384];
        int count;
        while ((count = gzip.Read(buffer, 0, buffer.Length)) > 0)
        {
            if (data.Length + count > size) throw new InvalidDataException("Terrain data exceeds its declared length.");
            data.Write(buffer, 0, count);
        }
        if (data.Length != size) throw new InvalidDataException("Incomplete compressed terrain data.");
        return data.ToArray();
    }
}
