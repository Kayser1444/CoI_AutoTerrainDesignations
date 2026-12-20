// Auto Terrain Designations
// Copyright (c) 2026 Kayser
// Licensed under the MIT License.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using AutoTerrainDesignations.Clipboard;
using Newtonsoft.Json;
using Kind = AutoTerrainDesignations.Clipboard.TerrainDesignationKind;

namespace AutoTerrainDesignations.Blueprints;

internal sealed class NewerTerrainLibraryException : IOException
{
    public NewerTerrainLibraryException() : base("Update ATD to open this terrain blueprint library.") { }
}

/// <summary>Version 1 uses tile offsets and signed NW, NE, SE, SW deltas. Only complete captures belong here.</summary>
internal static class TerrainLibraryJson
{
    private const int Version = 1;
    internal const int MaxBytes = 32 * 1024 * 1024;
    internal static readonly UTF8Encoding Utf8 = new(false, true);

    // Stream the rows directly. A JSON object graph per cell costs much
    // more memory than the whole pattern, especially when sharing folders.
    public static byte[] Write(TerrainLibraryItem root, bool share = false)
    {
        using var buffer = new MemoryStream();
        using (var stream = new StreamWriter(buffer, Utf8, 16384, leaveOpen: true))
        using (var writer = new JsonTextWriter(stream))
        {
            if (!share)
            {
                writer.WriteStartObject();
                writer.WritePropertyName("version");
                writer.WriteValue(Version);
                writer.WritePropertyName("root");
            }
            WriteItem(writer, root);
            if (!share) writer.WriteEndObject();
        }
        if (buffer.Length > MaxBytes) throw new IOException("Terrain library exceeds 32 MiB.");
        return buffer.ToArray();
    }

    private static void WriteItem(JsonTextWriter writer, TerrainLibraryItem item)
    {
        void Text(string key, string value)
        {
            writer.WritePropertyName(key);
            writer.WriteValue(value);
        }

        writer.WriteStartObject();
        Text("id", item.Id.ToString("N"));
        Text("kind", item.IsFolder ? "folder" : "blueprint");
        Text("name", item.Name);
        Text("description", item.Description);
        if (item.Pattern is { } pattern)
        {
            Text("gameVersion", item.GameVersion);
            Text("atdVersion", item.AtdVersion);
            writer.WritePropertyName("width");
            writer.WriteValue(pattern.Width);
            writer.WritePropertyName("height");
            writer.WriteValue(pattern.Height);
            writer.WritePropertyName("cells");
            writer.WriteStartArray();
            foreach (var cell in pattern.Cells)
            {
                writer.WriteStartArray();
                writer.WriteValue(cell.RelativeOrigin.X);
                writer.WriteValue(cell.RelativeOrigin.Y);
                writer.WriteValue(cell.OriginalType switch
                {
                    Kind.Mining => "Mining",
                    Kind.Dumping => "Dumping",
                    Kind.Leveling => "Leveling",
                    Kind.Farmland => "Farmland",
                    _ => throw new InvalidDataException("Unknown designation type.")
                });
                writer.WriteValue(cell.Deltas.NW);
                writer.WriteValue(cell.Deltas.NE);
                writer.WriteValue(cell.Deltas.SE);
                writer.WriteValue(cell.Deltas.SW);
                writer.WriteEndArray();
            }
        }
        else
        {
            writer.WritePropertyName("children");
            writer.WriteStartArray();
            foreach (var child in item.Children) WriteItem(writer, child);
        }
        writer.WriteEndArray();
        writer.WriteEndObject();
    }

    public static TerrainLibraryItem Read(byte[] data, bool share = false)
    {
        if (data.Length > MaxBytes) throw new IOException("Terrain library exceeds 32 MiB.");
        try
        {
            if (!share) CheckVersion(data);
            using var reader = OpenReader(data);
            var decoder = new Decoder(reader, share);
            var result = share ? decoder.Item(0) : decoder.Library();
            if (reader.Read()) throw new InvalidDataException("Unexpected text after the document.");
            return result;
        }
        catch (Exception ex) when (ex is JsonException or DecoderFallbackException)
        {
            throw new InvalidDataException("Invalid terrain JSON. " + ex.Message, ex);
        }
    }

    private static JsonTextReader OpenReader(byte[] data) =>
        new(new StreamReader(new MemoryStream(data), Utf8, detectEncodingFromByteOrderMarks: false))
        { DateParseHandling = DateParseHandling.None, MaxDepth = 128 };

    // The writer puts the version first, but a JSON editor may reorder
    // properties. Never interpret the tree before ruling out a newer version.
    private static void CheckVersion(byte[] data)
    {
        using var reader = OpenReader(data);
        if (!reader.Read() || reader.TokenType != JsonToken.StartObject) throw new InvalidDataException("Missing library header.");
        while (reader.Read() && reader.TokenType == JsonToken.PropertyName)
        {
            if ((string)reader.Value! == "version")
            {
                if (!reader.Read() || reader.Value is not long version) throw new InvalidDataException("Invalid library version.");
                if (version > Version) throw new NewerTerrainLibraryException();
                if (version != Version) throw new InvalidDataException($"Unsupported terrain library version {version}.");
                return;
            }
            reader.Skip();
        }
        throw new InvalidDataException("Missing library version.");
    }

    private sealed class Decoder(JsonTextReader reader, bool share)
    {
        private readonly HashSet<Guid> m_ids = new();

        private void Expect(JsonToken token)
        {
            if (!reader.Read() || reader.TokenType != token)
                throw new InvalidDataException($"Expected {token} at {reader.Path}.");
        }

        private string Text()
        {
            Expect(JsonToken.String);
            return (string)reader.Value!;
        }

        private int Number()
        {
            Expect(JsonToken.Integer);
            if (reader.Value is long n && n >= int.MinValue && n <= int.MaxValue) return (int)n;
            throw new InvalidDataException($"Integer out of range at {reader.Path}.");
        }

        internal TerrainLibraryItem Library()
        {
            Expect(JsonToken.StartObject);
            TerrainLibraryItem? root = null;
            bool versionSeen = false;
            while (reader.Read() && reader.TokenType == JsonToken.PropertyName)
            {
                switch ((string)reader.Value!)
                {
                    case "version" when !versionSeen: versionSeen = Number() == Version; break;
                    case "root" when root == null: root = Item(0); break;
                    default: throw new InvalidDataException("Unknown or repeated library field.");
                }
            }
            if (!versionSeen || reader.TokenType != JsonToken.EndObject || root == null || !root.IsFolder || root.Id != Guid.Empty)
                throw new InvalidDataException("Invalid library root.");
            return root;
        }

        internal TerrainLibraryItem Item(int position)
        {
            string? name = null;
            try
            {
                if (position == 0) Expect(JsonToken.StartObject);
                if (reader.TokenType != JsonToken.StartObject) throw new InvalidDataException("Expected an item.");
                var seen = new HashSet<string>();
                string? idText = null, kind = null, description = null, game = null, atd = null, unknown = null;
                int? width = null, height = null;
                List<TerrainLibraryItem>? children = null;
                List<TerrainDesignationSample>? cells = null;
                while (reader.Read() && reader.TokenType == JsonToken.PropertyName)
                {
                    string key = (string)reader.Value!;
                    if (!seen.Add(key)) throw new InvalidDataException($"Repeated field {key}.");
                    switch (key)
                    {
                        case "id": idText = Text(); break;
                        case "kind": kind = Text(); break;
                        case "name": name = Text(); break;
                        case "description": description = Text(); break;
                        case "gameVersion": game = Text(); break;
                        case "atdVersion": atd = Text(); break;
                        case "width": width = Number(); break;
                        case "height": height = Number(); break;
                        case "children":
                            children = new List<TerrainLibraryItem>();
                            Expect(JsonToken.StartArray);
                            while (reader.Read() && reader.TokenType != JsonToken.EndArray)
                                children.Add(Item(children.Count + 1));
                            break;
                        case "cells": cells = Cells(); break;
                        default:
                            // Keep reading so the error identifies this item even
                            // if the foreign field comes before its name.
                            unknown ??= key;
                            reader.Skip();
                            break;
                    }
                }
                if (unknown != null) throw new InvalidDataException($"Unknown field {unknown}.");
                if (reader.TokenType != JsonToken.EndObject || name == null || description == null)
                    throw new InvalidDataException("Incomplete terrain item.");
                if (!Guid.TryParseExact(idText, "N", out var id) || !m_ids.Add(id)
                    || (id == Guid.Empty && (share || position != 0)))
                    throw new InvalidDataException("Invalid or repeated item ID.");
                if (share) id = Guid.NewGuid();
                if (kind == "folder" && children != null && cells == null && game == null && atd == null
                    && !width.HasValue && !height.HasValue)
                    return TerrainLibraryItem.Folder(name, description, id).WithChildren(children);
                if (kind != "blueprint" || children != null || cells == null || game == null || atd == null
                    || !width.HasValue || !height.HasValue)
                    throw new InvalidDataException("Invalid blueprint or folder contents.");
                var pattern = ValidatePattern(cells, width.Value, height.Value);
                return TerrainLibraryItem.Blueprint(name, description, pattern, game, atd, id);
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidDataException or OverflowException or JsonException)
            {
                var path = (name ?? "Item") + (position == 0 ? "" : $" [{position}]");
                throw new InvalidDataException($"{path}: {ex.Message}", ex);
            }
        }

        private List<TerrainDesignationSample> Cells()
        {
            var cells = new List<TerrainDesignationSample>();
            Expect(JsonToken.StartArray);
            while (reader.Read() && reader.TokenType == JsonToken.StartArray)
            {
                int x = Number(), y = Number();
                var type = Text() switch
                {
                    "Mining" => Kind.Mining,
                    "Dumping" => Kind.Dumping,
                    "Leveling" => Kind.Leveling,
                    "Farmland" => Kind.Farmland,
                    _ => throw new InvalidDataException($"Unknown designation at ({x}, {y}).")
                };
                cells.Add(new TerrainDesignationSample(x, y, type, (Delta(), Delta(), Delta(), Delta())));
                Expect(JsonToken.EndArray);
            }
            if (reader.TokenType != JsonToken.EndArray || cells.Count == 0)
                throw new InvalidDataException("Expected a nonempty array of cells.");
            return cells;
        }

        private int Delta()
        {
            int value = Number();
            if (Math.Abs((long)value) > ushort.MaxValue) throw new InvalidDataException("Invalid corner elevation.");
            return value;
        }

        private static TerrainDesignationPattern ValidatePattern(List<TerrainDesignationSample> cells, int width, int height)
        {
            // Allow long, thin selections and endpoint alignment beyond 512x512.
            const int maxSpan = 512 * 512 + 2 * TerrainDesignationPattern.CellSize;
            if (width is <= 0 or > maxSpan || height is <= 0 or > maxSpan
                || cells.Any(c => c.Origin.X < 0 || c.Origin.Y < 0 || c.Origin.X >= width || c.Origin.Y >= height))
                throw new InvalidDataException("Invalid terrain blueprint bounds.");
            // Reuse Capture for grid, duplication, Farmland and reference checks.
            // A complete saved pattern must already have its reference at zero.
            var pattern = TerrainDesignationPattern.Capture(cells, out var perimeter)!;
            if (pattern.Width != width || pattern.Height != height || perimeter.ReferenceElevation != 0)
                throw new InvalidDataException("Inconsistent bounds or reference elevation.");
            return pattern;
        }
    }
}
