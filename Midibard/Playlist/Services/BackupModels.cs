using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace MidiBard;

public enum BackupKind
{
    /// <summary>Created from the backup window.</summary>
    Manual,

    /// <summary>Created automatically when the plugin starts.</summary>
    Startup,

    /// <summary>Snapshot of the database taken right before a restore, so the restore can be undone.</summary>
    PreRestore,

    /// <summary>Old file name format without a kind (midibard-backup-yyyyMMdd_HHmmss.db).</summary>
    Legacy,
}

public sealed record BackupInfo(string FullName, DateTime CreatedAt, BackupKind Kind, bool Pinned, long Length)
{
    public string Name => Path.GetFileName(FullName);
}

public sealed record BackupSummary(int Playlists, int Songs, int Tags);

public sealed record BackupCreateResult(string? Path, string? SkipReason)
{
    public static BackupCreateResult Skipped(string reason) => new(null, reason);
}

/// <summary>
/// Backup file naming: midibard-backup-{yyyyMMdd_HHmmss_fff}-{kind}[.pinned].db.
/// Every name still matches the legacy pattern midibard-backup-*.db.
/// </summary>
public static class BackupFileNames
{
    public const string Prefix = "midibard-backup-";
    public const string SearchPattern = Prefix + "*.db";
    private const string PinnedSuffix = ".pinned";
    private const string TimestampFormat = "yyyyMMdd_HHmmss_fff";
    private const string LegacyTimestampFormat = "yyyyMMdd_HHmmss";

    private static readonly Regex NameRegex = new(
        @"^midibard-backup-(?<ts>\d{8}_\d{6}(?:_\d{3})?)(?:-(?<kind>[a-z]+))?(?:-\d+)?(?<pinned>\.pinned)?\.db$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public static string Build(DateTime localTime, BackupKind kind, bool pinned = false) =>
        $"{Prefix}{localTime.ToString(TimestampFormat, CultureInfo.InvariantCulture)}-{KindTag(kind)}{(pinned ? PinnedSuffix : string.Empty)}.db";

    public static string WithPinned(string fileName, bool pinned)
    {
        var withoutExt = fileName[..^3]; // strip ".db"
        var isPinned = withoutExt.EndsWith(PinnedSuffix, StringComparison.OrdinalIgnoreCase);
        if (isPinned == pinned) return fileName;
        return pinned
            ? withoutExt + PinnedSuffix + ".db"
            : withoutExt[..^PinnedSuffix.Length] + ".db";
    }

    public static bool TryParse(string fileName, out DateTime createdAt, out BackupKind kind, out bool pinned)
    {
        createdAt = default;
        kind = BackupKind.Legacy;
        pinned = false;

        var match = NameRegex.Match(fileName);
        if (!match.Success) return false;

        var ts = match.Groups["ts"].Value;
        var format = ts.Length == TimestampFormat.Length ? TimestampFormat : LegacyTimestampFormat;
        if (!DateTime.TryParseExact(ts, format, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out createdAt))
            return false;

        kind = match.Groups["kind"].Success ? ParseKind(match.Groups["kind"].Value) : BackupKind.Legacy;
        pinned = match.Groups["pinned"].Success;
        return true;
    }

    private static string KindTag(BackupKind kind) => kind switch
    {
        BackupKind.Startup => "startup",
        BackupKind.PreRestore => "prerestore",
        _ => "manual",
    };

    private static BackupKind ParseKind(string tag) => tag.ToLowerInvariant() switch
    {
        "startup" => BackupKind.Startup,
        "prerestore" => BackupKind.PreRestore,
        "manual" => BackupKind.Manual,
        _ => BackupKind.Legacy,
    };
}

/// <summary>
/// Decides which backups the automatic cleanup removes.
/// Pinned backups are never removed. Pre-restore snapshots have their own small quota.
/// Regular backups keep the newest <c>maxCount</c>, plus the newest backup of each of the
/// last <c>dailyDays</c> calendar days, so one bad day can't push every good backup out.
/// </summary>
public static class BackupRetentionPolicy
{
    public const int PreRestoreKeepCount = 3;

    public static IReadOnlyList<BackupInfo> SelectForDeletion(
        IEnumerable<BackupInfo> backups,
        int maxCount,
        int dailyDays,
        DateTime now)
    {
        var unpinned = backups.Where(b => !b.Pinned).OrderByDescending(b => b.CreatedAt).ToList();
        var toDelete = new List<BackupInfo>();

        toDelete.AddRange(unpinned.Where(b => b.Kind == BackupKind.PreRestore).Skip(PreRestoreKeepCount));

        if (maxCount <= 0)
            return toDelete;

        var regular = unpinned.Where(b => b.Kind != BackupKind.PreRestore).ToList();
        var keep = new HashSet<BackupInfo>(regular.Take(maxCount));

        if (dailyDays > 0)
        {
            var oldestDay = now.Date.AddDays(-(dailyDays - 1));
            foreach (var dayGroup in regular.Where(b => b.CreatedAt.Date >= oldestDay).GroupBy(b => b.CreatedAt.Date))
                keep.Add(dayGroup.First()); // newest of that day (list is ordered newest first)
        }

        toDelete.AddRange(regular.Where(b => !keep.Contains(b)));
        return toDelete;
    }
}
