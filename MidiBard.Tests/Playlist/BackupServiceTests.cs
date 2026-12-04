using LiteDB;

using MidiBard.Tests.Infrastructure;

namespace MidiBard.Tests.Playlist;

public sealed class BackupServiceTests : IDisposable
{
    private readonly string _root;
    private readonly string _dbPath;
    private readonly string _backupFolder;

    public BackupServiceTests()
    {
        DalamudTestSetup.Initialize();
        BackupService.UseWineLockOverride = false;
        _root = Path.Combine(Path.GetTempPath(), "midibard-backup-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
        _dbPath = Path.Combine(_root, "midibard.db");
        _backupFolder = Path.Combine(_root, "backups");
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { /* best effort */ }
    }

    // file names

    [Fact]
    public void FileNameRoundTripsKindAndPinned()
    {
        var time = new DateTime(2026, 3, 19, 14, 5, 6, 789);
        var name = BackupFileNames.Build(time, BackupKind.PreRestore);

        BackupFileNames.TryParse(name, out var created, out var kind, out var pinned).ShouldBeTrue();
        created.ShouldBe(time);
        kind.ShouldBe(BackupKind.PreRestore);
        pinned.ShouldBeFalse();

        var pinnedName = BackupFileNames.WithPinned(name, true);
        BackupFileNames.TryParse(pinnedName, out _, out kind, out pinned).ShouldBeTrue();
        kind.ShouldBe(BackupKind.PreRestore);
        pinned.ShouldBeTrue();
        BackupFileNames.WithPinned(pinnedName, false).ShouldBe(name);
    }

    [Fact]
    public void LegacyFileNameIsParsed()
    {
        BackupFileNames.TryParse("midibard-backup-20250101_120000.db", out var created, out var kind, out var pinned)
            .ShouldBeTrue();
        created.ShouldBe(new DateTime(2025, 1, 1, 12, 0, 0));
        kind.ShouldBe(BackupKind.Legacy);
        pinned.ShouldBeFalse();
    }

    [Fact]
    public void CollisionSuffixIsParsed()
    {
        BackupFileNames.TryParse("midibard-backup-20250101_120000_000-manual-2.db", out _, out var kind, out _)
            .ShouldBeTrue();
        kind.ShouldBe(BackupKind.Manual);
    }

    // retention

    private static BackupInfo Info(DateTime created, BackupKind kind = BackupKind.Startup, bool pinned = false) =>
        new($"{created:yyyyMMddHHmmss}-{kind}-{pinned}", created, kind, pinned, 1);

    [Fact]
    public void RetentionKeepsNewestCountPinnedAndOnePerDay()
    {
        var now = new DateTime(2026, 3, 19, 12, 0, 0);
        var backups = new List<BackupInfo>();
        // 3 backups per day for the last 5 days
        for (var day = 0; day < 5; day++)
            for (var h = 0; h < 3; h++)
                backups.Add(Info(now.Date.AddDays(-day).AddHours(8 + h)));
        var pinnedOld = Info(now.AddDays(-60), pinned: true);
        backups.Add(pinnedOld);

        var toDelete = BackupRetentionPolicy.SelectForDeletion(backups, maxCount: 2, dailyDays: 3, now);
        var kept = backups.Except(toDelete).ToList();

        kept.ShouldContain(pinnedOld);
        // newest 2 (today 10h, 9h) + newest of yesterday and the day before
        kept.Count.ShouldBe(5);
        kept.ShouldContain(b => b.CreatedAt == now.Date.AddDays(-1).AddHours(10));
        kept.ShouldContain(b => b.CreatedAt == now.Date.AddDays(-2).AddHours(10));
        kept.ShouldNotContain(b => b.CreatedAt.Date == now.Date.AddDays(-3));
    }

    [Fact]
    public void RetentionKeepsOnlyLastPreRestoreSnapshots()
    {
        var now = DateTime.Now;
        var snapshots = Enumerable.Range(0, 5).Select(i => Info(now.AddMinutes(-i), BackupKind.PreRestore)).ToList();

        var toDelete = BackupRetentionPolicy.SelectForDeletion(snapshots, maxCount: 10, dailyDays: 0, now);

        toDelete.Count.ShouldBe(5 - BackupRetentionPolicy.PreRestoreKeepCount);
        toDelete.ShouldAllBe(b => b.CreatedAt < now.AddMinutes(-2));
    }

    [Fact]
    public void RetentionWithZeroMaxCountDeletesNothingRegular()
    {
        var now = DateTime.Now;
        var backups = Enumerable.Range(0, 20).Select(i => Info(now.AddDays(-i))).ToList();
        BackupRetentionPolicy.SelectForDeletion(backups, 0, 0, now).ShouldBeEmpty();
    }

    // create / restore

    private void CreateDatabase(int songCount)
    {
        using var db = new LiteDatabase(new ConnectionString { Filename = _dbPath, Connection = ConnectionType.Direct });
        db.GetCollection("playlists").Insert(new BsonDocument { ["Name"] = "Default" });
        var songs = db.GetCollection("songs");
        for (var i = 0; i < songCount; i++)
            songs.Insert(new BsonDocument { ["Name"] = $"song {i}" });
        db.GetCollection("tags").Insert(new BsonDocument { ["Name"] = "Pop" });
    }

    private void AddSongs(int count)
    {
        using var db = new LiteDatabase(new ConnectionString { Filename = _dbPath, Connection = ConnectionType.Direct });
        var songs = db.GetCollection("songs");
        for (var i = 0; i < count; i++)
            songs.Insert(new BsonDocument { ["Name"] = $"extra {i}" });
    }

    /// <summary>
    /// Leaves the database as a crashed client would: inserts committed to the -log file
    /// but never checkpointed into the data file. Copies both files while the writer is open
    /// (LiteDB checkpoints on dispose), then puts the copies back in place.
    /// </summary>
    private void CaptureStateWithPendingLog(int extraSongs)
    {
        var logPath = BackupService.GetLogPath(_dbPath);
        var dbCopy = _dbPath + ".snap";
        var logCopy = logPath + ".snap";

        using (var writer = new LiteDatabase(new ConnectionString { Filename = _dbPath, Connection = ConnectionType.Direct }))
        {
            writer.CheckpointSize = 0; // disable auto-checkpoint
            var songs = writer.GetCollection("songs");
            for (var i = 0; i < extraSongs; i++)
                songs.Insert(new BsonDocument { ["Name"] = $"pending {i}" });

            CopyShared(_dbPath, dbCopy);
            CopyShared(logPath, logCopy);
        }

        File.Copy(dbCopy, _dbPath, overwrite: true);
        File.Copy(logCopy, logPath, overwrite: true);
    }

    private static void CopyShared(string from, string to)
    {
        using var source = new FileStream(from, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var target = File.Create(to);
        source.CopyTo(target);
    }

    [Fact]
    public void BackupContainsDataThatWasOnlyInTheLog()
    {
        CreateDatabase(songCount: 3);
        CaptureStateWithPendingLog(extraSongs: 5);

        var result = BackupService.CreateBackupUnlocked(_dbPath, _backupFolder, 10, 0, BackupKind.Manual, false);

        result.Path.ShouldNotBeNull();
        BackupService.ReadSummary(result.Path!).Songs.ShouldBe(8);
    }

    [Fact]
    public void UnchangedDatabaseIsSkippedWhenRequested()
    {
        CreateDatabase(songCount: 2);

        BackupService.CreateBackupUnlocked(_dbPath, _backupFolder, 10, 0, BackupKind.Startup, true).Path.ShouldNotBeNull();
        var second = BackupService.CreateBackupUnlocked(_dbPath, _backupFolder, 10, 0, BackupKind.Startup, true);
        second.Path.ShouldBeNull();
        second.SkipReason.ShouldNotBeNull();

        AddSongs(1);
        BackupService.CreateBackupUnlocked(_dbPath, _backupFolder, 10, 0, BackupKind.Startup, true).Path.ShouldNotBeNull();
        BackupService.GetBackups(_backupFolder).Count.ShouldBe(2);
    }

    [Fact]
    public void RestoreTakesPreRestoreSnapshotAndDropsStaleLog()
    {
        CreateDatabase(songCount: 2);
        var backup = BackupService.CreateBackupUnlocked(_dbPath, _backupFolder, 10, 0, BackupKind.Manual, false).Path!;

        // Simulate a crash state: 4 new songs that only exist in the -log file.
        var logPath = BackupService.GetLogPath(_dbPath);
        CaptureStateWithPendingLog(extraSongs: 4);
        File.Exists(logPath).ShouldBeTrue();

        var preRestore = BackupService.RestoreBackup(backup, _dbPath, _backupFolder, 10, 0);

        File.Exists(logPath).ShouldBeFalse();
        BackupService.ReadSummary(_dbPath).Songs.ShouldBe(2);
        preRestore.ShouldNotBeNull();
        BackupService.ReadSummary(preRestore!).Songs.ShouldBe(6);
        BackupService.GetBackups(_backupFolder).ShouldContain(b => b.Kind == BackupKind.PreRestore);
    }

    [Fact]
    public void RestoreRejectsInvalidFileAndLeavesDatabaseUntouched()
    {
        CreateDatabase(songCount: 2);
        var bogus = Path.Combine(_root, "not-a-db.db");
        File.WriteAllText(bogus, "definitely not a LiteDB file");

        Should.Throw<InvalidDataException>(() => BackupService.RestoreBackup(bogus, _dbPath, _backupFolder, 10, 0));

        BackupService.ReadSummary(_dbPath).Songs.ShouldBe(2);
        BackupService.GetBackups(_backupFolder).ShouldBeEmpty();
    }

    [Fact]
    public void ReadSummaryRejectsDatabaseWithoutMidiBardCollections()
    {
        var other = Path.Combine(_root, "other.db");
        using (var db = new LiteDatabase(new ConnectionString { Filename = other, Connection = ConnectionType.Direct }))
            db.GetCollection("unrelated").Insert(new BsonDocument { ["x"] = 1 });

        Should.Throw<InvalidDataException>(() => BackupService.ReadSummary(other));
    }

    [Fact]
    public void PinRenamesAndMoveBackupsMovesOnlyBackups()
    {
        CreateDatabase(songCount: 1);
        var backup = BackupService.CreateBackupUnlocked(_dbPath, _backupFolder, 10, 0, BackupKind.Manual, false).Path!;

        var pinned = BackupService.SetPinned(backup, true);
        BackupService.GetBackups(_backupFolder).Single().Pinned.ShouldBeTrue();

        File.WriteAllText(Path.Combine(_backupFolder, "unrelated.txt"), "keep me");
        var target = Path.Combine(_root, "moved");
        BackupService.MoveBackups(_backupFolder, target).ShouldBe(1);

        File.Exists(Path.Combine(target, Path.GetFileName(pinned))).ShouldBeTrue();
        File.Exists(Path.Combine(_backupFolder, "unrelated.txt")).ShouldBeTrue();
    }
}
