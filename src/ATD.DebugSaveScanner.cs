// Auto Terrain Designations
// Copyright (c) 2026 Kayser
// Licensed under the MIT License.
#if DEBUG
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Threading.Tasks;
using Mafi.Core.SaveGame;

namespace AutoTerrainDesignations;

internal static class DebugSaveScanner
{
    // Include other mod-owned world identifiers here as features are added.
    private static IEnumerable<string> WorldSignatures()
    {
        foreach (string id in AtdNotifications.NotificationIds)
            yield return id;
    }

    internal static void Queue(string path)
    {
        _ = Task.Run(() =>
        {
            try
            {
                var hits = Scan(path);
                if (hits.Count > 0)
                    AutoDepthDesignation.s_log.Error($"Save removability: '{path}' contains possible ATD dependencies in world data: {string.Join(", ", hits)}");
                else
                    AutoDepthDesignation.s_log.Info($"Save removability: no ATD references found in world data of '{path}'.");
            }
            catch (Exception ex)
            {
                AutoDepthDesignation.s_log.Warning($"Save removability: could not check '{path}': {ex.Message}");
            }
        });
    }

    internal static HashSet<string> Scan(string path)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var header = SaveHeader.DeserializeCustom(file);
        if (header.DataSize != file.Length - file.Position)
            throw new InvalidDataException("Save size differs from header.");
        using var gzip = header.CompressionType switch
        {
            SaveCompressionType.Gzip => new GZipStream(file, CompressionMode.Decompress),
            SaveCompressionType.NoCompression => null,
            _ => throw new InvalidDataException("Unsupported save compression.")
        };
        return ScanWorld((Stream?)gzip ?? file, header.DataSizeBeforeCompression);
    }

    // GameSaver writes the resolver after the mod list and config cache, where
    // ATD names are legitimate. The eight-byte chunk tags are little endian.
    private static HashSet<string> ScanWorld(Stream payload, long expectedSize)
    {
        const string resolver = "revloseR";
        const string end = "potSevaS";
        const string typePrefix = "AutoTerrainDesignations.";
        int overlap = 256;
        var buffer = new byte[32768];
        var byFirstByte = new List<string>?[128];
        foreach (string id in WorldSignatures())
        {
            if (string.IsNullOrEmpty(id) || id.Length >= buffer.Length || Array.Exists(id.ToCharArray(), c => c > 127))
                throw new InvalidDataException($"Invalid ASCII world signature: {id}");
            (byFirstByte[id[0]] ??= new List<string>()).Add(id);
            overlap = Math.Max(overlap, id.Length);
        }
        var hits = new HashSet<string>(StringComparer.Ordinal);
        long total = 0;
        bool inWorld = false;
        int kept = 0;
        while (true)
        {
            int read = payload.Read(buffer, kept, buffer.Length - kept);
            total += read;
            int length = kept + read;
            int start = 0;
            if (!inWorld)
            {
                int marker = Encoding.ASCII.GetString(buffer, 0, length).IndexOf(resolver, StringComparison.Ordinal);
                inWorld = marker >= 0;
                if (inWorld)
                    start = marker + resolver.Length;
            }

            // Only decode matches. Defer the last window until the next read so
            // split references are reported once, with their full names.
            int limit = read == 0 ? length : Math.Max(start, length - overlap);
            if (inWorld)
            {
                for (int i = start; i < limit; i++)
                {
                    byte first = buffer[i];
                    if (first < byFirstByte.Length && byFirstByte[first] is { } candidates)
                    {
                        foreach (string id in candidates)
                            if (Matches(buffer, i, length, id))
                                hits.Add(id);
                    }
                    if (first == typePrefix[0] && Matches(buffer, i, length, typePrefix))
                    {
                        // Includes BlockedAccess and unfamiliar ATD types.
                        int j = i + typePrefix.Length;
                        while (j < length && j - i < overlap && IsNameByte(buffer[j]))
                            j++;
                        hits.Add(Encoding.ASCII.GetString(buffer, i, j - i));
                    }
                }
            }
            if (read == 0)
            {
                if (!inWorld || total != expectedSize || !Matches(buffer, length - end.Length, length, end))
                    throw new InvalidDataException("Incomplete or unfamiliar world data.");
                return hits;
            }
            kept = length - limit;
            Buffer.BlockCopy(buffer, limit, buffer, 0, kept);
        }
    }

    private static bool IsNameByte(byte value) =>
        value < 128 && (char.IsLetterOrDigit((char)value) || "._+`".IndexOf((char)value) >= 0);

    private static bool Matches(byte[] bytes, int offset, int length, string name)
    {
        if (offset < 0 || offset + name.Length > length)
            return false;
        for (int i = 0; i < name.Length; i++)
            if (bytes[offset + i] != name[i])
                return false;
        return true;
    }
}
#endif
