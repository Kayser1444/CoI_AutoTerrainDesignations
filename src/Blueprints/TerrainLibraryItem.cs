// Auto Terrain Designations
// Copyright (c) 2026 Kayser
// Licensed under the MIT License.
using System;
using System.Collections.Generic;
using System.Linq;
using AutoTerrainDesignations.Clipboard;

namespace AutoTerrainDesignations.Blueprints;

/// <summary>One immutable entry. Identity survives moves and renames. Only the library root has an empty ID.</summary>
internal sealed class TerrainLibraryItem
{
    internal static readonly TerrainLibraryItem Root = new(Guid.Empty, "Terrain", "", null, "", "", Array.Empty<TerrainLibraryItem>());

    public Guid Id { get; }
    public string Name { get; }
    public string Description { get; }
    public TerrainDesignationPattern? Pattern { get; }
    public bool IsFolder => Pattern == null;
    public string GameVersion { get; }
    public string AtdVersion { get; }
    public IReadOnlyList<TerrainLibraryItem> Children { get; }

    private TerrainLibraryItem(Guid id, string name, string description, TerrainDesignationPattern? pattern,
        string gameVersion, string atdVersion, IReadOnlyList<TerrainLibraryItem> children)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Enter a name.", nameof(name));
        Id = id;
        Name = name;
        Description = description ?? throw new ArgumentNullException(nameof(description));
        Pattern = pattern;
        GameVersion = gameVersion;
        AtdVersion = atdVersion;
        Children = children;
    }

    public static TerrainLibraryItem Folder(string name, string description = "", Guid? id = null) =>
        new(id ?? Guid.NewGuid(), name, description, null, "", "", Array.Empty<TerrainLibraryItem>());

    public static TerrainLibraryItem Blueprint(string name, string description, TerrainDesignationPattern pattern,
        string gameVersion, string atdVersion, Guid? id = null) =>
        new(id ?? Guid.NewGuid(), name, description, pattern ?? throw new ArgumentNullException(nameof(pattern)),
            gameVersion, atdVersion, Array.Empty<TerrainLibraryItem>());

    internal TerrainLibraryItem WithDetails(string name, string description) =>
        new(Id, name, description, Pattern, GameVersion, AtdVersion, Children);

    internal TerrainLibraryItem WithChildren(IEnumerable<TerrainLibraryItem> children)
    {
        if (!IsFolder) throw new InvalidOperationException("Choose a folder.");
        return new TerrainLibraryItem(Id, Name, Description, null, "", "", Array.AsReadOnly(children.ToArray()));
    }
}
