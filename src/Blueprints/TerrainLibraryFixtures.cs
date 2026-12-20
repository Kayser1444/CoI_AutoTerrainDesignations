#if ATD_REPLAY_LAB
// Auto Terrain Designations
// Copyright (c) 2026 Kayser
// Licensed under the MIT License.
using System;
using System.IO;
using System.Linq;
using AutoTerrainDesignations.Clipboard;
using Kind = AutoTerrainDesignations.Clipboard.TerrainDesignationKind;

namespace AutoTerrainDesignations.Blueprints;

internal static class TerrainLibraryFixtures
{
    internal static void Run()
    {
        RoundTrip();
        Preview();
        VersionAndValidation();
        SaveAndRotate();
        Recovery();
        FailedWrites();
        UpdateBlueprint();
        Management();
        Sharing();
        RejectBrokenShares();
        LargeCapture();
    }

    private static TerrainDesignationPattern Pattern() => TerrainDesignationPattern.Capture(new[]
    {
        new TerrainDesignationSample(0, 0, Kind.Mining, (9, 10, 11, 12)),
        new TerrainDesignationSample(0, 8, Kind.Dumping, (10, 10, 10, 10)),
        new TerrainDesignationSample(8, 0, Kind.Leveling, (10, 11, 10, 9)),
        new TerrainDesignationSample(12, 4, Kind.Farmland, (15, 15, 15, 15))
    }, out _)!;

    private static void Preview()
    {
        var image = new TerrainThumbnail(Pattern(), 64);
        Require(Math.Max(image.Width, image.Height) == 64 && image.Min == -1 && image.Max == 5,
            "The preview exceeded the thumbnail bounds or lost a corner extreme.");
        var ring = TerrainDesignationPattern.Capture(
            from x in Enumerable.Range(0, 5) from y in Enumerable.Range(0, 5)
            where x == 0 || y == 0 || x == 4 || y == 4
            select new TerrainDesignationSample(4 * x, 4 * y, Kind.Leveling, (0, 0, 0, 0)), out _)!;
        var angled = new TerrainThumbnail(ring, 128);
        var pixels = angled.Pixels;
        int center = (angled.Height / 2 * angled.Width + angled.Width / 2) * 4;
        Require(angled.Width > angled.Height && pixels[3] == 0 && pixels[center + 3] == 0,
            "The projection lost the transparent background or filled the ring.");
        int gold = 0, green = 0;
        for (int i = 0; i < pixels.Length; i += 4)
        {
            if (pixels[i] > pixels[i + 1]) gold++;
            if (pixels[i] < pixels[i + 1]) green++;
        }
        Require(gold > 400 && green > 400, "Lost one half of Leveling.");
        TerrainThumbnail Corner(int rise) => new(TerrainDesignationPattern.Capture(new[]
            { new TerrainDesignationSample(0, 0, Kind.Mining, (rise, 0, 0, 0)) }, out _)!, 128);
        Require(Corner(1).Height > Corner(0).Height && Corner(-1).Height < Corner(0).Height,
            "A raised or lowered far corner did not change the projected silhouette.");
        var sparse = TerrainDesignationPattern.Capture(new[]
        {
            new TerrainDesignationSample(0, 0, Kind.Farmland, (0, 0, 0, 0)),
            new TerrainDesignationSample(4096, 0, Kind.Farmland, (0, 0, 0, 0))
        }, out _)!;
        var dots = new TerrainThumbnail(sparse, 128, farmland: new Mafi.ColorRgba(0, 0, 255));
        Require(dots.Pixels.Where((_, i) => i % 4 == 2).Count(b => b > 0) == 2,
            "Distant Farmland cells disappeared or lost the configured color.");

        var settings = new System.Collections.Generic.Dictionary<string, bool>();
        TerrainSelection For(string key) => new(key, k => settings.TryGetValue(k, out bool v) ? v : null,
            (k, v) => settings[k] = v);
        For("BlueprintCapture")[Kind.Dumping] = false;
        For("BlueprintPlace")[Kind.Mining] = false;
        Require(For("Copy")[Kind.Dumping] && For("Cut")[Kind.Mining] && !For("BlueprintCapture")[Kind.Dumping]
            && For("BlueprintCapture")[Kind.Mining] && !For("BlueprintPlace")[Kind.Mining] && For("BlueprintPlace")[Kind.Dumping],
            "Blueprint filters leaked between tools.");
    }

    private static void RoundTrip()
    {
        var original = TerrainLibraryItem.Blueprint("Höjd 斜面", "N\n\"→\" S", Pattern(), "0.8.9", "0.14.2");
        var folder = TerrainLibraryItem.Folder("Ramps").WithChildren(new[] { original, TerrainLibraryItem.Folder("Empty") });
        var root = TerrainLibraryItem.Root.WithChildren(new[] { folder });
        var decoded = TerrainLibraryJson.Read(TerrainLibraryJson.Write(root)).Children.Single();
        var copy = decoded.Children.First();
        Require(decoded.Id == folder.Id && decoded.Name == "Ramps" && decoded.Children.Count == 2
            && decoded.Children[1].IsFolder && decoded.Children[1].Children.Count == 0
            && copy.Id == original.Id && copy.Name == "Höjd 斜面" && copy.Description == "N\n\"→\" S"
            && copy.GameVersion == "0.8.9" && copy.AtdVersion == "0.14.2"
            && Pattern().Equals(copy.Pattern) && copy.Pattern!.Cells[3].Deltas == (5, 5, 5, 5),
            "Lost identity, order, metadata or sparse corner targets.");
    }

    private static void VersionAndValidation()
    {
        var item = TerrainLibraryItem.Blueprint("East", "", Pattern(), "99.9", "77.0");
        var json = TerrainLibraryJson.Utf8.GetString(TerrainLibraryJson.Write(TerrainLibraryItem.Root.WithChildren(new[] { item })));
        Require(TerrainLibraryJson.Read(TerrainLibraryJson.Utf8.GetBytes(json)).Children[0].GameVersion == "99.9",
            "Newer creation metadata blocked a supported format.");
        Reject<NewerTerrainLibraryException>(() => TerrainLibraryJson.Read(TerrainLibraryJson.Utf8.GetBytes(
            "{\"version\":2,\"root\":{\"future\":true}}")));
        foreach (var invalid in new[]
        {
            json.Replace("\"width\":16", "\"width\":12"),
            json.Replace("[12,4,", "[12.5,4,"),
            json.Replace("[12,4,", "[11,4,"),
            json.Replace("\"Mining\"", "\"1\""),
            json.Replace("\"Farmland\",5", "\"Farmland\",4"),
            json.Replace("\"Farmland\",5,5,5,5", "\"Farmland\",2147483647,2147483647,2147483647,2147483647"),
            json.Replace("\"kind\":\"blueprint\"", "\"kind\":\"blueprint\",\"building\":{}")
        })
        {
            var ex = Reject<InvalidDataException>(() => TerrainLibraryJson.Read(TerrainLibraryJson.Utf8.GetBytes(invalid)));
            Require(ex.Message.Contains("East"), "A malformed blueprint must identify itself. " + ex.Message);
        }
        Reject<NewerTerrainLibraryException>(() => TerrainLibraryJson.Read(TerrainLibraryJson.Utf8.GetBytes(
            "{\"root\":{\"future\":true},\"version\":2}")));
        var rootFirst = json.Substring("{\"version\":1,".Length).TrimEnd();
        rootFirst = rootFirst.Substring(0, rootFirst.Length - 1);
        Require(TerrainLibraryJson.Read(TerrainLibraryJson.Utf8.GetBytes("{" + rootFirst + ",\"version\":1}"))
            .Children.Single().Name == "East", "Property order changed a supported library.");
    }

    private static T Reject<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (T ex) { return ex; }
        throw new InvalidOperationException("Expected " + typeof(T).Name + ".");
    }

    private static void SaveAndRotate()
    {
        InSandbox(dir =>
        {
            var library = TerrainLibrary.Open(dir);
            Require(library.State == TerrainLibraryState.Ready && library.Root.Children.Count == 0
                && library.BackupsAvailable == 0 && !Directory.Exists(dir),
                "Opening the book created files.");
            var folder = library.AddFolder(Guid.Empty, "Peaks");
            var vanilla = Path.Combine(dir, "blueprints.data");
            File.WriteAllText(vanilla, "untouched");
            for (int i = 0; i < 7; i++)
                library.AddBlueprint(folder, "Peak " + i, "", Pattern(), "0.8.9", "0.14.2");
            var file = Path.Combine(dir, "TerrainDesignationBlueprints.data");
            Require(library.PathToFile == file && library.BackupsAvailable == 5
                && Directory.GetFiles(dir, "*.data").Length == 2 && File.ReadAllText(vanilla) == "untouched"
                && Directory.GetFiles(dir).Length == 7, "Wrong Auto-Cloud file set or leaked staging files.");
            Require(TerrainLibrary.Open(dir).Root.Children.Single().Children.Count == 7,
                "Opening a new world lost entries.");
            for (int i = 0; i < 5; i++)
                Require(TerrainLibraryJson.Read(File.ReadAllBytes(file + ".bak" + i)).Children.Single().Children.Count == 6 - i,
                    "Unexpected backup order.");
        });
    }

    private static void InSandbox(Action<string> test)
    {
        var path = Path.Combine(Path.GetTempPath(), "ATD-Library-" + Guid.NewGuid().ToString("N"));
        try { test(path); }
        finally
        {
            if (Directory.Exists(path))
            {
                foreach (var file in Directory.GetFiles(path)) File.Delete(file);
                Directory.Delete(path);
            }
        }
    }

    private static void Recovery()
    {
        InSandbox(dir =>
        {
            var book = TerrainLibrary.Open(dir);
            for (int i = 0; i < 4; i++) book.AddFolder(Guid.Empty, "Ramp " + i);
            var file = Path.Combine(dir, "TerrainDesignationBlueprints.data");
            File.WriteAllText(file, "{\"version\":10,\"root\":null}");
            var future = Snapshot(dir);
            var blocked = TerrainLibrary.Open(dir);
            Require(blocked.State == TerrainLibraryState.UpdateRequired && !blocked.BackupDateUtc.HasValue,
                "A newer file offered a downgrade.");
            Reject<InvalidOperationException>(() => blocked.AddFolder(Guid.Empty, "Unexpected"));
            Reject<InvalidOperationException>(blocked.Restore);
            Require(future == Snapshot(dir), "Modified a newer library.");
            File.WriteAllText(file, "bad");
            File.WriteAllText(file + ".bak0", "incomplete");
            var before = Snapshot(dir);
            var damaged = TerrainLibrary.Open(dir);
            Require(damaged.State == TerrainLibraryState.Damaged
                && damaged.BackupDateUtc == File.GetLastWriteTimeUtc(file + ".bak1"),
                "Expected the second backup as the first working candidate.");
            Reject<InvalidOperationException>(() => damaged.AddFolder(Guid.Empty, "Unexpected"));
            Require(before == Snapshot(dir), "Opening or declining the offer wrote to disk.");
            var backup = File.ReadAllBytes(file + ".bak1");
            File.WriteAllText(file + ".bak1", "changed");
            Reject<IOException>(damaged.Restore);
            Require(damaged.State == TerrainLibraryState.Damaged && File.ReadAllText(file) == "bad",
                "A failed restoration enabled edits.");
            File.WriteAllBytes(file + ".bak1", backup);
            var accepted = TerrainLibrary.Open(dir);
            var backups = Snapshot(dir, "*.bak*");
            accepted.Restore();
            Require(accepted.State == TerrainLibraryState.Ready && accepted.Root.Children.Count == 2
                && TerrainLibrary.Open(dir).Root.Children.Count == 2 && Snapshot(dir, "*.bak*") == backups
                && File.ReadAllBytes(file).SequenceEqual(backup), "Restore lost data or rotated damaged bytes.");
            var stale = TerrainLibrary.Open(dir);
            accepted.AddFolder(Guid.Empty, "New");
            var latest = Snapshot(dir);
            Reject<IOException>(() => stale.AddFolder(Guid.Empty, "Stale"));
            Require(Snapshot(dir) == latest && stale.Root.Children.Count == 2, "Overwrote a concurrent edit.");
            foreach (var path in Directory.GetFiles(dir)) File.WriteAllText(path, "{}");
            var lost = TerrainLibrary.Open(dir);
            Require(lost.State == TerrainLibraryState.Damaged && !lost.BackupDateUtc.HasValue, "Expected no recovery.");
            Reject<InvalidOperationException>(lost.Restore);
            Reject<InvalidOperationException>(() => lost.AddFolder(Guid.Empty, "Lost"));
        });
    }

    private static string Snapshot(string dir, string pattern = "*") =>
        string.Join("|", Directory.GetFiles(dir, pattern).OrderBy(f => f)
            .Select(f => f + File.GetLastWriteTimeUtc(f).Ticks + Convert.ToBase64String(File.ReadAllBytes(f))));

    private static void UpdateBlueprint()
    {
        InSandbox(dir =>
        {
            var book = TerrainLibrary.Open(dir);
            var folder = book.AddFolder(Guid.Empty, "Ramps");
            var original = Pattern();
            var replacement = TerrainDesignationPattern.Capture(new[]
            {
                new TerrainDesignationSample(0, 0, Kind.Mining, (1, 2, 2, 1))
            }, out _)!;
            var one = book.AddBlueprint(folder, "Pit", "North", original, "0.8.8", "0.14.1");
            var two = book.AddBlueprint(folder, "Pit", "South", original, "0.8.8", "0.14.1");
            var before = Snapshot(dir);
            var previous = File.ReadAllBytes(book.PathToFile);
            bool? saved = null;
            book.SaveCompleted += success => saved = success;
            Reject<InvalidOperationException>(() => book.UpdateBlueprint(folder, replacement, "0.8.9", "0.14.2"));
            book.UpdateBlueprint(two, original, "0.8.8", "0.14.1");
            Require(saved == null && Snapshot(dir) == before, "A folder or identical update wrote to disk.");
            using (File.OpenRead(book.PathToFile))
                Reject<IOException>(() => book.UpdateBlueprint(two, replacement, "0.8.9", "0.14.2"));
            Require(saved == false && Snapshot(dir) == before && book.Find(two).Pattern == original,
                "A failed update lost the stored blueprint or reported a successful save.");
            book.UpdateBlueprint(two, replacement, "0.8.9", "0.14.2");
            var loaded = TerrainLibrary.Open(dir);
            var next = loaded.Find(two);
            Require(saved == true && File.ReadAllBytes(book.PathToFile + ".bak0").SequenceEqual(previous)
                && loaded.Find(folder).Children.Select(i => i.Id).SequenceEqual(new[] { one, two })
                && loaded.Find(one).Pattern!.Equals(original) && next.Pattern!.Equals(replacement)
                && next.Name == "Pit" && next.Description == "South" && next.GameVersion == "0.8.9" && next.AtdVersion == "0.14.2",
                "Updating a duplicate lost its identity, order, metadata, pattern or backup.");
            var stale = TerrainLibrary.Open(dir);
            book.Edit(two, "New name", "South");
            var renamed = Snapshot(dir);
            Reject<IOException>(() => stale.UpdateBlueprint(two, original, "0.8.9", "0.14.2"));
            Require(Snapshot(dir) == renamed, "An update overwrote a change made during capture.");
        });
    }

    private static void Management()
    {
        InSandbox(dir =>
        {
            var book = TerrainLibrary.Open(dir);
            var west = book.AddFolder(Guid.Empty, "West");
            var east = book.AddFolder(Guid.Empty, "East");
            var nested = book.AddFolder(west, "Ramp");
            var one = book.AddBlueprint(nested, "Pit", "North", Pattern(), "0.8.9", "0.14.2");
            var two = book.AddBlueprint(nested, "Pit", "South", Pattern(), "0.8.9", "0.14.2");
            var three = book.AddFolder(nested, "Empty");
            Require(book.Search(west, "PIT").Select(i => i.Id).SequenceEqual(new[] { one, two })
                && book.Search(nested, "north").Single().Id == one && !book.Search(east, "Pit").Any(),
                "Search escaped its folder or lost duplicate matches.");
            var saved = Snapshot(dir);
            Require(!book.MoveBeside(one, two, false) && !book.MoveBeside(two, one, true)
                && !book.MoveBeside(three, three, true), "A no-op drop changed the order.");
            Reject<InvalidOperationException>(() => book.MoveBeside(one, east, false));
            Reject<InvalidOperationException>(() => book.Move(west, nested, 0));
            Reject<InvalidOperationException>(() => book.Move(nested, nested, 0));
            Reject<InvalidOperationException>(() => book.Move(two, one, 0));
            Reject<InvalidOperationException>(() => book.Delete(Guid.Empty));
            Reject<ArgumentException>(() => book.Edit(one, " ", "No name"));
            Require(Snapshot(dir) == saved, "A rejected operation changed the library.");
            Require(book.MoveBeside(one, three, true)
                && TerrainLibrary.Open(dir).Find(nested).Children.Select(i => i.Id).SequenceEqual(new[] { two, three, one })
                && book.MoveBeside(one, two, false)
                && book.Find(nested).Children.Select(i => i.Id).SequenceEqual(new[] { one, two, three }),
                "Dropping around folders or duplicate names used the wrong insertion index.");
            var before = book.Find(one);
            book.Edit(one, "Shaft", "Updated");
            book.Move(one, nested, 2);
            Require(book.Find(nested).Children.Select(i => i.Id).SequenceEqual(new[] { two, three, one }),
                "Item did not move to its final index.");
            book.Move(nested, east, 0);
            book.Move(one, east, 0);
            book.Delete(nested);
            var reloaded = TerrainLibrary.Open(dir);
            Require(reloaded.Find(east).Children.Single().Id == one && reloaded.ParentOf(one).Id == east
                && reloaded.Find(one).Name == "Shaft" && reloaded.Find(one).Description == "Updated"
                && before.Name == "Pit" && reloaded.Find(one).Pattern!.Equals(before.Pattern)
                && reloaded.Find(west).Children.Count == 0 && !reloaded.Search(Guid.Empty, "Pit").Any(),
                "Move, rename or subtree deletion changed the wrong item.");
        });
    }

    private static void Sharing()
    {
        InSandbox(dir =>
        {
            var book = TerrainLibrary.Open(dir);
            var west = book.AddFolder(Guid.Empty, "Räņps", "山");
            var nested = book.AddFolder(west, "Inner");
            var one = book.AddBlueprint(nested, "Pit", "North", Pattern(), "0.8.9", "0.14.2");
            book.AddFolder(west, "Empty");
            var link = book.Export(west);
            var single = book.Export(one);
            Require(link.StartsWith("ATD1:", StringComparison.Ordinal) && !link.Contains("\n")
                && TerrainLibrary.IsTerrainString("  " + link) && !TerrainLibrary.IsTerrainString("Not ATD1:"),
                "Expected a single-line versioned terrain string.");
            using (var stream = new MemoryStream(Convert.FromBase64String(link.Substring(5))))
            using (var gzip = new System.IO.Compression.GZipStream(stream, System.IO.Compression.CompressionMode.Decompress))
            using (var reader = new StreamReader(gzip, TerrainLibraryJson.Utf8))
            {
                var json = reader.ReadToEnd();
                Require(json.Contains("\"kind\":\"folder\"") && json.Contains("山") && json.Contains("\"Farmland\""),
                    "Folder export omitted metadata or the original pattern.");
            }
            var destination = book.AddFolder(Guid.Empty, "Imported");
            var a = book.Import(destination, link);
            var b = book.Import(destination, link);
            var c = book.Import(destination, single);
            var d = book.Import(destination, single);
            var reloaded = TerrainLibrary.Open(dir);
            Require(reloaded.Find(destination).Children.Select(i => i.Name).SequenceEqual(new[] { "Räņps", "Räņps", "Pit", "Pit" })
                && reloaded.Find(a).Children[1].Name == "Empty" && reloaded.Find(b).Description == "山"
                && reloaded.Find(a).Children[0].Id != reloaded.Find(b).Children[0].Id
                && reloaded.Find(b).Children[0].Children[0].Pattern!.Equals(Pattern()) && reloaded.Find(d).Pattern!.Equals(Pattern()),
                "Duplicate import changed a name, order, identity or pattern.");
            reloaded.Delete(reloaded.Find(a).Children[0].Id);
            reloaded.Edit(c, "Pit C", "");
            Require(reloaded.Find(b).Children[0].Children[0].Name == "Pit" && reloaded.Find(d).Description == "North"
                && reloaded.Find(one).Name == "Pit", "Imported subtrees are linked.");
        });
    }

    private static void RejectBrokenShares()
    {
        InSandbox(dir =>
        {
            var book = TerrainLibrary.Open(dir);
            var parent = book.AddFolder(Guid.Empty, "Destination");
            var branch = book.AddFolder(Guid.Empty, "Ramps");
            var nested = book.AddFolder(branch, "Inner");
            book.AddBlueprint(nested, "Switchback", "", Pattern(), "0.8.9", "0.14.2");
            book.AddBlueprint(nested, "Switchback", "", Pattern(), "0.8.9", "0.14.2");
            var snapshot = Snapshot(dir);
            var json = Newtonsoft.Json.Linq.JObject.Parse(TerrainLibraryJson.Utf8.GetString(
                TerrainLibraryJson.Write(book.Find(branch), share: true)));
            var cells = json["children"]![0]!["children"]![1]!["cells"]!;
            cells[1] = cells[0]!.DeepClone();
            var invalid = PackJson(json.ToString());
            var ex = Reject<InvalidDataException>(() => book.Import(parent, invalid));
            Require(ex.Message.Contains("Ramps") && ex.Message.Contains("Inner")
                && ex.Message.Contains("Switchback [2]") && ex.Message.Contains("Duplicate designation"),
                "Item failure needs the sibling position and reason. " + ex.Message);
            var valid = book.Export(branch);
            var compressed = Convert.FromBase64String(valid.Substring(5));
            var checksum = (byte[])compressed.Clone();
            checksum[checksum.Length - 8] ^= 1;
            var badChecksum = "ATD1:" + Convert.ToBase64String(checksum);
            foreach (var bad in new[]
            {
                "ATD999:abc", "ATD1:invalid", "ATD1:", PackJson("{"), PackJson("{}"),
                "ATD1:" + Convert.ToBase64String(compressed, 0, compressed.Length - 1),
                "ATD1:" + Convert.ToBase64String(compressed.Concat(new byte[] { 1 }).ToArray())
            })
                Reject<InvalidDataException>(() => book.Import(parent, bad));
            // Mono's GZipStream reports a failed CRC as IOException. The import dialog handles both.
            try { Reject<InvalidDataException>(() => book.Import(parent, badChecksum)); }
            catch (IOException) when (Type.GetType("Mono.Runtime") != null) { }
            Require(Snapshot(dir) == snapshot && book.Find(parent).Children.Count == 0,
                "Failed import modified the destination, library or backups.");
        });
    }

    private static string PackJson(string json)
    {
        var data = TerrainLibraryJson.Utf8.GetBytes(json);
        using var buffer = new MemoryStream();
        using (var stream = new System.IO.Compression.GZipStream(buffer, System.IO.Compression.CompressionMode.Compress, true))
            stream.Write(data, 0, data.Length);
        return "ATD1:" + Convert.ToBase64String(buffer.ToArray());
    }

    // Both the offline and live preview checks use disposable storage. The
    // captured pattern alone crosses this boundary, just as it will in the book.
    internal static TerrainDesignationPattern RoundTripForPreview(TerrainDesignationPattern pattern)
    {
        TerrainDesignationPattern? restored = null;
        InSandbox(dir =>
        {
            var book = TerrainLibrary.Open(dir);
            var source = book.AddBlueprint(Guid.Empty, "Preview", "", pattern, "0.8.9", "0.14.2");
            var imported = book.Import(Guid.Empty, book.Export(source));
            restored = TerrainLibrary.Open(dir).Find(imported).Pattern;
            Require(pattern.Equals(restored), "Preview changed after saving, exporting and importing.");
        });
        return restored!;
    }

    private static void LargeCapture()
    {
        var cells = Enumerable.Range(0, 129 * 128).Select(n =>
            new TerrainDesignationSample(n / 128 * 4, n % 128 * 4, Kind.Leveling, (-2, -2, -2, -2)));
        var full = TerrainDesignationPattern.Capture(cells, out _)!;
        var before = GC.GetAllocatedBytesForCurrentThread();
        var timer = System.Diagnostics.Stopwatch.StartNew();
        var result = RoundTripForPreview(full);
        timer.Stop();
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Require(result.Equals(full) && result.Width == 516 && result.Height == 512 && result.Cells.Count == 16512,
            "The drag budget truncated a complete terrain blueprint.");
        Console.WriteLine($"Terrain library round trip cells=16512 elapsedMs={timer.ElapsedMilliseconds} allocatedBytes={allocated}");
        Require(allocated < 96L * 1024 * 1024, "Large round trip allocated more than 96 MiB.");
    }

    private static void FailedWrites()
    {
        InSandbox(dir =>
        {
            var book = TerrainLibrary.Open(dir);
            var first = book.AddFolder(Guid.Empty, "A");
            book.AddFolder(Guid.Empty, "B");
            book.AddFolder(Guid.Empty, "C");
            var file = Path.Combine(dir, "TerrainDesignationBlueprints.data");
            var before = Snapshot(dir);
            using (File.Open(file, FileMode.Open, FileAccess.Read, FileShare.Read))
                Reject<IOException>(() => book.Edit(first, "Can't replace", ""));
            Require(book.Find(first).Name == "A" && Snapshot(dir) == before,
                "Failed write published an edit, consumed a backup or leaked a staging file.");
            File.WriteAllText(file, "damaged");
            var damaged = TerrainLibrary.Open(dir);
            var damagedSnapshot = Snapshot(dir);
            using (File.Open(file, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                Require(TerrainLibrary.Open(dir).State == TerrainLibraryState.Unavailable, "A busy file looked empty.");
                Reject<IOException>(damaged.Restore);
            }
            Require(damaged.State == TerrainLibraryState.Damaged && Snapshot(dir) == damagedSnapshot,
                "Failed restore modified the library or backups.");
            damaged.Restore();
            Require(damaged.State == TerrainLibraryState.Ready && damaged.Root.Children.Count == 2,
                "Retry failed after releasing the lock.");
        });
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
#endif
