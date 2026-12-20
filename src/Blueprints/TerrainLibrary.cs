// Auto Terrain Designations
// Copyright (c) 2026 Kayser
// Licensed under the MIT License.
using System;
using System.Collections.Generic;
using System.Linq;
using AutoTerrainDesignations.Clipboard;

namespace AutoTerrainDesignations.Blueprints;

/// <summary>Edits publish a new immutable tree only after its file has been committed.</summary>
internal sealed partial class TerrainLibrary
{
    public TerrainLibraryItem Root { get; private set; } = TerrainLibraryItem.Root;

    public Guid AddFolder(Guid parent, string name, string description = "") =>
        Append(parent, TerrainLibraryItem.Folder(name, description));

    public Guid AddBlueprint(Guid parent, string name, string description, TerrainDesignationPattern pattern,
        string gameVersion, string atdVersion) =>
        Append(parent, TerrainLibraryItem.Blueprint(name, description, pattern, gameVersion, atdVersion));

    public void UpdateBlueprint(Guid id, TerrainDesignationPattern pattern, string gameVersion, string atdVersion)
    {
        var item = Find(id);
        if (item.IsFolder) throw new InvalidOperationException("Select a terrain blueprint to update.");
        if (item.Pattern!.Equals(pattern) && item.GameVersion == gameVersion && item.AtdVersion == atdVersion) return;
        var updated = TerrainLibraryItem.Blueprint(item.Name, item.Description, pattern, gameVersion, atdVersion, id);
        Commit(Replace(Root, updated));
    }

    private Guid Append(Guid parent, TerrainLibraryItem item)
    {
        var folder = Find(parent);
        Commit(Replace(Root, folder.WithChildren(folder.Children.Concat(new[] { item }))));
        return item.Id;
    }

    public TerrainLibraryItem Find(Guid id) =>
        DescendantsAndSelf(Root).FirstOrDefault(item => item.Id == id)
        ?? throw new KeyNotFoundException("The selected terrain library item no longer exists.");

    public TerrainLibraryItem ParentOf(Guid id)
    {
        if (id == Guid.Empty) throw new InvalidOperationException("The library root cannot be edited.");
        return DescendantsAndSelf(Root).FirstOrDefault(folder => folder.Children.Any(child => child.Id == id))
            ?? throw new KeyNotFoundException("The selected terrain library item no longer exists.");
    }

    public IEnumerable<TerrainLibraryItem> Search(Guid folderId, string query)
    {
        var folder = Find(folderId);
        if (!folder.IsFolder) throw new InvalidOperationException("Choose a folder.");
        if (string.IsNullOrWhiteSpace(query)) return folder.Children;
        var term = query.Trim();
        return DescendantsAndSelf(folder).Skip(1).Where(i =>
            i.Name.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0
            || i.Description.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0);
    }

    public void Edit(Guid id, string name, string description)
    {
        if (id == Guid.Empty) throw new InvalidOperationException("The library root cannot be edited.");
        var item = Find(id);
        if (item.Name != name || item.Description != description)
            Commit(Replace(Root, item.WithDetails(name, description)));
    }

    public void Delete(Guid id) => Commit(Detach(id));

    private TerrainLibraryItem Detach(Guid id)
    {
        var source = ParentOf(id);
        return Replace(Root, source.WithChildren(source.Children.Where(i => i.Id != id)));
    }

    // Drop targets identify siblings, not grid positions. Ignore the Up tile, page offset
    // and the gap left by the dragged item when computing the final insertion index.
    internal bool MoveBeside(Guid id, Guid neighbor, bool after)
    {
        if (id == neighbor) return false;
        var parent = ParentOf(id);
        int source = -1, target = -1;
        for (int i = 0; i < parent.Children.Count; i++)
        {
            if (parent.Children[i].Id == id) source = i;
            if (parent.Children[i].Id == neighbor) target = i;
        }
        if (target < 0) throw new InvalidOperationException("The drop target is not in this folder.");
        int index = target + (after ? 1 : 0) - (source < target ? 1 : 0);
        if (index == source) return false;
        Move(id, parent.Id, index);
        return true;
    }

    /// <summary>The index is the desired position in the final list, also when reordering within a folder.</summary>
    public void Move(Guid id, Guid destinationId, int index)
    {
        var item = Find(id);
        if (DescendantsAndSelf(item).Any(i => i.Id == destinationId))
            throw new InvalidOperationException("A folder cannot be moved into itself or its descendants.");
        // Resolve the destination on the edited tree. Using the old ancestor
        // here would reinsert the source when moving an item up a level.
        var detached = Detach(id);
        var destination = DescendantsAndSelf(detached).First(i => i.Id == destinationId);
        var children = destination.Children.ToList();
        children.Insert(index, item);
        Commit(Replace(detached, destination.WithChildren(children)));
    }

    private static IEnumerable<TerrainLibraryItem> DescendantsAndSelf(TerrainLibraryItem item)
    {
        yield return item;
        foreach (var child in item.Children)
        foreach (var descendant in DescendantsAndSelf(child))
            yield return descendant;
    }

    private static TerrainLibraryItem Replace(TerrainLibraryItem current, TerrainLibraryItem replacement)
    {
        if (current.Id == replacement.Id) return replacement;
        for (int i = 0; i < current.Children.Count; i++)
        {
            var changed = Replace(current.Children[i], replacement);
            if (changed == current.Children[i]) continue;
            var children = current.Children.ToArray();
            children[i] = changed;
            return current.WithChildren(children);
        }
        return current;
    }
}
