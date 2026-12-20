// Auto Terrain Designations
// Copyright (c) 2026 Kayser
// Licensed under the MIT License.
using System;
using System.IO;
using System.Linq;
using Mafi.Core;

namespace AutoTerrainDesignations.Blueprints;

internal enum TerrainLibraryState { Ready, UpdateRequired, Damaged, Unavailable }

internal sealed partial class TerrainLibrary
{
    private const int BackupCount = 5;
    private readonly string m_directory;
    private readonly string m_file;
    private byte[]? m_original;
    private string? m_backup;
    private byte[]? m_offered;

    public TerrainLibraryState State { get; private set; }
    public string? Problem { get; private set; }
    public DateTime? BackupDateUtc { get; private set; }
    internal string PathToFile => m_file;
    internal int BackupsAvailable => Enumerable.Range(0, BackupCount).Count(i => File.Exists(Backup(i)));
    internal event Action<bool>? SaveCompleted;

    internal static string DirectoryFor(IFileSystemHelper files) =>
        files.GetDirPath(FileType.Blueprints, ensureExists: false);

    public static TerrainLibrary Open(IFileSystemHelper files) => Open(DirectoryFor(files));

    internal static TerrainLibrary Open(string directory) => new(directory);

    private TerrainLibrary(string directory)
    {
        m_directory = directory;
        m_file = Path.Combine(directory, "TerrainDesignationBlueprints.data");
        try
        {
            m_original = ReadIfPresent(m_file);
            if (m_original != null) Root = TerrainLibraryJson.Read(m_original);
            State = TerrainLibraryState.Ready;
        }
        catch (NewerTerrainLibraryException ex)
        {
            State = TerrainLibraryState.UpdateRequired;
            Problem = ex.Message;
        }
        catch (InvalidDataException ex)
        {
            State = TerrainLibraryState.Damaged;
            Problem = ex.Message;
            FindBackup();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            State = TerrainLibraryState.Unavailable;
            Problem = ex.Message;
        }
    }

    private string Backup(int index) => m_file + ".bak" + index;

    private void FindBackup()
    {
        for (int i = 0; i < BackupCount; i++)
        {
            var path = Backup(i);
            try
            {
                var bytes = ReadIfPresent(path);
                if (bytes == null) continue;
                TerrainLibraryJson.Read(bytes);
                BackupDateUtc = File.GetLastWriteTimeUtc(path);
                m_backup = path;
                m_offered = bytes;
                return;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                // Unreadable, damaged and newer backups are ineligible. Try the next oldest.
            }
        }
    }

    /// <summary>Call only after the player accepts the dated recovery offer.</summary>
    public void Restore()
    {
        if (State != TerrainLibraryState.Damaged || m_backup == null || m_offered == null)
            throw new InvalidOperationException("No valid backup is available.");
        var data = ReadIfPresent(m_backup);
        if (data == null || !data.SequenceEqual(m_offered))
            throw new IOException("Backup changed on disk. Reopen the library before restoring.");
        var restored = TerrainLibraryJson.Read(data);
        Publish(data, rotate: false);
        Root = restored;
        State = TerrainLibraryState.Ready;
        BackupDateUtc = null;
        Problem = m_backup = null;
        m_offered = null;
    }

    private static byte[]? ReadIfPresent(string path, bool forReplacement = false)
    {
        try
        {
            // Detect a reader that allows reads but denies replacement before
            // rotating any backups. Never open a missing file for creation.
            using var stream = forReplacement
                ? File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)
                : File.OpenRead(path);
            if (stream.Length > TerrainLibraryJson.MaxBytes) throw new IOException("Terrain library exceeds 32 MiB.");
            using var reader = new BinaryReader(stream);
            return reader.ReadBytes((int)stream.Length);
        }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
    }

    private void Commit(TerrainLibraryItem root)
    {
        if (State != TerrainLibraryState.Ready) throw new InvalidOperationException("The terrain library is read-only.");
        var data = TerrainLibraryJson.Write(root);
        TerrainLibraryJson.Read(data);
        try { Publish(data, rotate: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            SaveCompleted?.Invoke(false);
            throw;
        }
        Root = root;
        SaveCompleted?.Invoke(true);
    }

    private void Publish(byte[] data, bool rotate)
    {
        Directory.CreateDirectory(m_directory);
        string temp = m_file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try
        {
            using (stream)
            {
                stream.Write(data, 0, data.Length);
                stream.Flush(true);
            }
            if (m_original == null)
                File.Move(temp, m_file);
            else
            {
                var current = ReadIfPresent(m_file, forReplacement: true);
                if (current == null || !current.SequenceEqual(m_original))
                    throw new IOException("Terrain library changed on disk. Reopen it before editing.");
                if (rotate)
                {
                    for (int i = BackupCount - 1; i > 0; i--)
                        if (File.Exists(Backup(i - 1))) File.Copy(Backup(i - 1), Backup(i), overwrite: true);
                }
                File.Replace(temp, m_file, rotate ? Backup(0) : null);
            }
            m_original = data;
        }
        finally { File.Delete(temp); }
    }
}
