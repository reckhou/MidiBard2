using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;

using LiteDB;

using MidiBard.Playlist;

namespace MidiBard;

public static class BackupService
{
    private const string DbFileName = "midibard.db";
    private static readonly TimeSpan FileAccessTimeout = TimeSpan.FromSeconds(15);
    private static readonly string[] RequiredCollections = ["playlists", "songs"];

    /// <summary>Test seam: Dalamud's IsWine() cannot run outside the game.</summary>
    internal static bool? UseWineLockOverride { get; set; }

    public static string GetDatabasePath(string? folder) =>
        Path.Combine(
            folder ?? DalamudApi.PluginInterface.ConfigDirectory.FullName,
            DbFileName);

    /// <summary>LiteDB 5 write-ahead log that sits next to the database: midibard.db → midibard-log.db.</summary>
    public static string GetLogPath(string dbPath) =>
        Path.Combine(
            Path.GetDirectoryName(dbPath) ?? string.Empty,
            Path.GetFileNameWithoutExtension(dbPath) + "-log" + Path.GetExtension(dbPath));

    //  create

    /// <summary>
    /// Creates a backup. Pending changes in the LiteDB log are checkpointed into the data file
    /// first, so the copy is complete. The caller should close open connections beforehand
    /// (manual backups broadcast DisconnectDatabase); the copy holds the file against writers.
    /// </summary>
    public static BackupCreateResult CreateBackup(
        string dbPath,
        string backupFolder,
        int maxBackupCount,
        int dailyRetentionDays,
        BackupKind kind,
        bool skipIfUnchanged = false)
    {
        return ExecuteWithDatabaseLock(dbPath, () =>
            CreateBackupUnlocked(dbPath, backupFolder, maxBackupCount, dailyRetentionDays, kind, skipIfUnchanged));
    }

    internal static BackupCreateResult CreateBackupUnlocked(
        string dbPath,
        string backupFolder,
        int maxBackupCount,
        int dailyRetentionDays,
        BackupKind kind,
        bool skipIfUnchanged)
    {
        if (!File.Exists(dbPath))
            return BackupCreateResult.Skipped("Database file not found.");

        Directory.CreateDirectory(backupFolder);
        Checkpoint(dbPath);

        if (skipIfUnchanged)
        {
            var latest = GetBackups(backupFolder).FirstOrDefault(b => b.Kind != BackupKind.PreRestore);
            if (latest != null && FilesHaveSameContent(dbPath, latest.FullName))
            {
                DalamudApi.PluginLog.Information($"[Backup] Skipping {kind} backup; database unchanged since {latest.Name}");
                return BackupCreateResult.Skipped($"Database unchanged since {latest.Name}.");
            }
        }

        var backupPath = GetUniquePath(backupFolder, BackupFileNames.Build(DateTime.Now, kind));
        CopyFromDatabase(dbPath, backupPath);
        DalamudApi.PluginLog.Information($"[Backup] Created: {backupPath}");

        ApplyRetention(backupFolder, maxBackupCount, dailyRetentionDays);
        return new BackupCreateResult(backupPath, null);
    }

    /// <summary>
    /// Creates a startup backup synchronously on the calling thread. Skipped when the database
    /// did not change since the latest backup, so restarts don't fill the slots with copies.
    /// The named mutex only serializes instances on the same Windows session / Wine prefix;
    /// across Wine prefixes the database lock plus the unchanged check prevent duplicates.
    /// Errors are caught and logged as warnings.
    /// </summary>
    public static void TryCreateStartupBackup(Configuration config)
    {
        var mutex = new Mutex(false, "MidiBard2_StartupBackup");
        var lockTaken = false;

        try
        {
            try
            {
                lockTaken = mutex.WaitOne(0);
            }
            catch (AbandonedMutexException ex)
            {
                lockTaken = true;
                DalamudApi.PluginLog.Warning(ex, "[Backup] Startup mutex was abandoned; proceeding with backup");
            }

            if (!lockTaken)
                return;

            var dbPath = GetDatabasePath(config.defaultPlaylistFolder);
            CreateBackup(
                dbPath,
                config.DefaultBackupFolder,
                config.MaxBackupCount,
                config.BackupDailyRetentionDays,
                BackupKind.Startup,
                skipIfUnchanged: true);
        }
        catch (Exception ex)
        {
            DalamudApi.PluginLog.Warning(ex, "[Backup] Failed to create startup backup");
        }
        finally
        {
            try
            {
                if (lockTaken)
                    mutex.ReleaseMutex();
            }
            catch (ApplicationException ex)
            {
                DalamudApi.PluginLog.Warning(ex, "[Backup] Failed to release startup mutex");
            }
            finally
            {
                mutex.Dispose();
            }
        }
    }

    //  restore

    /// <summary>
    /// Restores <paramref name="backupPath"/> over the database:
    /// 1. validates the backup (throws <see cref="InvalidDataException"/> if it is not a MidiBard database);
    /// 2. takes a pre-restore snapshot of the current database so the restore can be undone;
    /// 3. removes the LiteDB log, which would otherwise be replayed on top of the restored file;
    /// 4. overwrites the database while holding it exclusively.
    /// Returns the pre-restore snapshot path, or null when there was no database to snapshot.
    /// </summary>
    public static string? RestoreBackup(
        string backupPath,
        string dbPath,
        string backupFolder,
        int maxBackupCount,
        int dailyRetentionDays)
    {
        ReadSummary(backupPath); // validation; throws InvalidDataException

        return ExecuteWithDatabaseLock(dbPath, () =>
        {
            string? preRestorePath = null;
            if (File.Exists(dbPath))
            {
                // Checkpoints too, so the log is empty and safe to delete afterwards.
                preRestorePath = CreateBackupUnlocked(
                    dbPath, backupFolder, maxBackupCount, dailyRetentionDays,
                    BackupKind.PreRestore, skipIfUnchanged: false).Path;
            }

            DeleteLogFile(dbPath);
            CopyIntoDatabase(backupPath, dbPath);

            DalamudApi.PluginLog.Information(
                $"[Backup] Restored: {backupPath} (pre-restore snapshot: {preRestorePath ?? "none"})");
            return preRestorePath;
        });
    }

    //  inspect

    /// <summary>
    /// Opens a temporary copy of the file read-only and counts its content.
    /// Throws <see cref="InvalidDataException"/> if the file is not a readable MidiBard database.
    /// </summary>
    public static BackupSummary ReadSummary(string databaseFilePath)
    {
        if (!File.Exists(databaseFilePath))
            throw new InvalidDataException($"File not found: {Path.GetFileName(databaseFilePath)}");

        var tempDir = Path.Combine(Path.GetTempPath(), "midibard-backup-inspect", Guid.NewGuid().ToString("N"));
        var tempPath = Path.Combine(tempDir, DbFileName);
        try
        {
            Directory.CreateDirectory(tempDir);
            using (var source = new FileStream(databaseFilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var target = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                source.CopyTo(target);

            try
            {
                using var db = new LiteDatabase(new ConnectionString
                {
                    Filename = tempPath,
                    Connection = ConnectionType.Direct,
                    ReadOnly = true,
                });
                return CountContent(db);
            }
            catch (InvalidDataException) { throw; }
            catch (Exception ex)
            {
                throw new InvalidDataException(
                    $"{Path.GetFileName(databaseFilePath)} is not a readable MidiBard database: {ex.Message}", ex);
            }
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); }
            catch { /* best effort */ }
        }
    }

    internal static BackupSummary CountContent(LiteDatabase db)
    {
        var names = db.GetCollectionNames().ToHashSet(StringComparer.OrdinalIgnoreCase);
        var missing = RequiredCollections.Where(c => !names.Contains(c)).ToList();
        if (missing.Count > 0)
            throw new InvalidDataException($"Not a MidiBard database (missing: {string.Join(", ", missing)}).");

        int Count(string name) => names.Contains(name) ? db.GetCollection(name).Count() : 0;
        return new BackupSummary(Count("playlists"), Count("songs"), Count("tags"));
    }

    //  manage

    public static List<BackupInfo> GetBackups(string backupFolder)
    {
        if (!Directory.Exists(backupFolder)) return new();

        return new DirectoryInfo(backupFolder)
            .GetFiles(BackupFileNames.SearchPattern)
            .Select(f => BackupFileNames.TryParse(f.Name, out var created, out var kind, out var pinned)
                ? new BackupInfo(f.FullName, created, kind, pinned, f.Length)
                : new BackupInfo(f.FullName, f.LastWriteTime, BackupKind.Legacy, false, f.Length))
            .OrderByDescending(b => b.CreatedAt)
            .ToList();
    }

    public static void ApplyRetention(string backupFolder, int maxBackupCount, int dailyRetentionDays)
    {
        var toDelete = BackupRetentionPolicy.SelectForDeletion(
            GetBackups(backupFolder), maxBackupCount, dailyRetentionDays, DateTime.Now);

        foreach (var backup in toDelete)
        {
            try
            {
                File.Delete(backup.FullName);
                DalamudApi.PluginLog.Information($"[Backup] Deleted old backup: {backup.Name}");
            }
            catch (Exception ex)
            {
                DalamudApi.PluginLog.Warning(ex, $"[Backup] Failed to delete old backup {backup.Name}");
            }
        }
    }

    /// <summary>Pins or unpins a backup by renaming it. Returns the new path.</summary>
    public static string SetPinned(string backupPath, bool pinned)
    {
        var newName = BackupFileNames.WithPinned(Path.GetFileName(backupPath), pinned);
        var newPath = Path.Combine(Path.GetDirectoryName(backupPath) ?? string.Empty, newName);
        if (!string.Equals(newPath, backupPath, StringComparison.OrdinalIgnoreCase))
            File.Move(backupPath, newPath);
        return newPath;
    }

    /// <summary>Moves backup files (only) from one folder to another. Returns how many were moved.</summary>
    public static int MoveBackups(string fromFolder, string toFolder)
    {
        if (!Directory.Exists(fromFolder)) return 0;
        if (string.Equals(Path.GetFullPath(fromFolder).TrimEnd('\\', '/'),
                Path.GetFullPath(toFolder).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase))
            return 0;

        Directory.CreateDirectory(toFolder);
        var moved = 0;
        foreach (var backup in GetBackups(fromFolder))
        {
            var target = Path.Combine(toFolder, backup.Name);
            if (File.Exists(target)) continue;
            try
            {
                File.Move(backup.FullName, target);
                moved++;
            }
            catch (Exception ex)
            {
                DalamudApi.PluginLog.Warning(ex, $"[Backup] Failed to move {backup.Name} to {toFolder}");
            }
        }

        return moved;
    }

    public static void MoveDatabaseFiles(string currentDbPath, string newDbPath, string currentLogPath, string newLogPath)
    {
        ExecuteWithDatabaseLock(currentDbPath, () =>
        {
            if (File.Exists(currentDbPath))
                File.Move(currentDbPath, newDbPath);
            if (File.Exists(currentLogPath))
                File.Move(currentLogPath, newLogPath);
            return true;
        });
    }

    //  helpers

    /// <summary>Applies pending log pages to the data file so a plain file copy is complete.</summary>
    private static void Checkpoint(string dbPath)
    {
        using var db = new LiteDatabase(new ConnectionString
        {
            Filename = dbPath,
            Connection = ConnectionType.Shared,
        });
        db.Checkpoint();
    }

    private static void DeleteLogFile(string dbPath)
    {
        var logPath = GetLogPath(dbPath);
        if (!File.Exists(logPath)) return;

        // Must succeed: a stale log would be replayed onto the restored database.
        RetryFileAccess(() => File.Delete(logPath));
    }

    /// <summary>Copies the database while denying writers, so no client can change it mid-copy.</summary>
    private static void CopyFromDatabase(string dbPath, string backupPath)
    {
        using var source = RetryFileAccess(() =>
            new FileStream(dbPath, FileMode.Open, FileAccess.Read, FileShare.Read));
        using var target = new FileStream(backupPath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        source.CopyTo(target);
        target.Flush(flushToDisk: true);
    }

    /// <summary>Overwrites the database in place while holding it exclusively.</summary>
    private static void CopyIntoDatabase(string sourcePath, string dbPath)
    {
        using var source = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var target = RetryFileAccess(() =>
            new FileStream(dbPath, FileMode.OpenOrCreate, FileAccess.Write, FileShare.None));
        target.SetLength(0);
        source.CopyTo(target);
        target.Flush(flushToDisk: true);
    }

    private static T RetryFileAccess<T>(Func<T> action)
    {
        var deadline = DateTime.UtcNow + FileAccessTimeout;
        while (true)
        {
            try
            {
                return action();
            }
            catch (IOException) when (DateTime.UtcNow < deadline)
            {
                Thread.Sleep(250);
            }
        }
    }

    private static void RetryFileAccess(Action action) => RetryFileAccess(() =>
    {
        action();
        return true;
    });

    private static bool FilesHaveSameContent(string a, string b)
    {
        var infoA = new FileInfo(a);
        var infoB = new FileInfo(b);
        if (!infoA.Exists || !infoB.Exists || infoA.Length != infoB.Length)
            return false;

        return HashFile(a).AsSpan().SequenceEqual(HashFile(b));
    }

    private static byte[] HashFile(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        return SHA256.HashData(stream);
    }

    private static string GetUniquePath(string folder, string fileName)
    {
        var path = Path.Combine(folder, fileName);
        var stem = Path.GetFileNameWithoutExtension(fileName);
        for (var i = 2; File.Exists(path); i++)
            path = Path.Combine(folder, $"{stem}-{i}.db");
        return path;
    }

    private static T ExecuteWithDatabaseLock<T>(string dbPath, Func<T> action)
    {
        var useWineLock = UseWineLockOverride ?? Dalamud.Utility.Util.IsWine();
        using var lease = DatabaseLockFactory.Create(dbPath, useWineLock).AcquireWrite();
        return action();
    }
}
