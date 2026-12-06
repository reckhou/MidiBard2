using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

using Dalamud.Interface.ImGuiNotification;

using Melanchall.DryWetMidi.Core;

using MidiBard.Extensions.DryWetMidi;

namespace MidiBard.Playlist.Helpers;

/// <summary>
/// Manages file I/O operations: song import, file validation, metadata syncing, and duration calculation.
/// Encapsulates all MIDI file handling and file system interactions.
/// </summary>
internal class SongFileOperationHelper
{
    private readonly CurrentSongController _songController;

    // Callback for removing song if file no longer exists
    private readonly Func<int, Task> _onRemoveSongCallback;

    private readonly DatabaseAccessor _database;

    public SongFileOperationHelper(
        CurrentSongController songController,
        DatabaseAccessor database,
        Func<int, Task> onRemoveSongCallback)
    {
        _songController = songController;
        _database = database;
        _onRemoveSongCallback = onRemoveSongCallback;
    }

    /// <summary>
    /// Import songs from file paths into current playlist.
    /// When UseSyncByFileId is enabled, files with an embedded [SyncId] are matched
    /// to existing DB records by SyncId rather than creating duplicate entries.
    /// </summary>
    public async Task AddSongsAsync(Playlist? currentPlaylist, IEnumerable<string> filePaths, bool useSyncByFileId = false)
    {
        if (currentPlaylist == null || !currentPlaylist.IsValid)
        {
            DalamudApi.PluginLog.Warning("[SongFileOperationHelper] Cannot add songs - current playlist is invalid");
            return;
        }

        var successfulSongs = new List<Song>();
        var sw = Stopwatch.StartNew();

        await Task.Run(async () =>
        {
            foreach (var (file, path) in CheckValidFiles(filePaths))
            {
                try
                {
                    var songLength = file.GetDurationTimeSpan() ?? TimeSpan.Zero;
                    // Always strip trailing [ID] before using as display name or feeding into
                    // extraction rules - CleanNameFromSyncId is a no-op when no [ID] is present.
                    var rawFileName = Path.GetFileNameWithoutExtension(path);
                    var cleanFileName = CleanNameFromSyncId(rawFileName);
                    Song? song = null;

                    if (useSyncByFileId)
                    {
                        var embeddedSyncId = ExtractSyncId(rawFileName);

                        if (embeddedSyncId.HasValue)
                        {
                            // File already has [N] in name - try to match by SyncId
                            var existingBySyncId = await _database.SongRepository.GetBySyncIdAsync(embeddedSyncId.Value);

                            if (existingBySyncId != null)
                            {
                                // SyncId already claimed by a different file path?
                                bool isSameFile = existingBySyncId.FilePath.Equals(path, StringComparison.OrdinalIgnoreCase);
                                if (!isSameFile)
                                {
                                    // Update the file path (the file was renamed/moved)
                                    existingBySyncId.FilePath = path;
                                    existingBySyncId.Name = cleanFileName;
                                    existingBySyncId.IsValid = true;
                                    existingBySyncId.FileLastModifiedAt = File.GetLastWriteTime(path);
                                    existingBySyncId.Duration = songLength;
                                    existingBySyncId.UpdatedAt = DateTime.UtcNow;
                                    await _database.SongRepository.UpdateAsync(existingBySyncId);
                                    DalamudApi.PluginLog.Information($"[SongFileOperationHelper] SyncId [{embeddedSyncId}] updated FilePath to: {path}");
                                }
                                song = existingBySyncId;
                            }
                            else
                            {
                                // Check if another song in current import batch already claims this SyncId
                                bool duplicateInBatch = successfulSongs.Any(s => s.SyncId == embeddedSyncId.Value);
                                if (duplicateInBatch)
                                {
                                    DalamudApi.PluginLog.Warning($"[SongFileOperationHelper] Duplicate SyncId [{embeddedSyncId}] in import batch for file: {path}. Marking invalid.");
                                    song = await _database.SongService.GetOrCreateFromFileAsync(path, cleanFileName, "", 0, songLength);
                                    if (song != null)
                                    {
                                        song.IsValid = false;
                                        song.SyncId = null;
                                        await _database.SongRepository.UpdateAsync(song);
                                    }
                                }
                                else
                                {
                                    // Free SyncId - create/get the song and claim it
                                    song = await _database.SongService.GetOrCreateFromFileAsync(path, cleanFileName, "", 0, songLength);
                                    if (song != null && song.SyncId != embeddedSyncId.Value)
                                    {
                                        song.SyncId = embeddedSyncId.Value;
                                        song.Name = cleanFileName;
                                        await _database.SongRepository.UpdateAsync(song);
                                    }
                                }
                            }
                        }
                        else
                        {
                            // No [N] in name - create normally, assign next SyncId, rename file
                            song = await _database.SongService.GetOrCreateFromFileAsync(path, cleanFileName, "", 0, songLength);
                            if (song != null && song.SyncId == null)
                            {
                                song.SyncId = await GetNextSyncIdAsync(_database.SongRepository, fillGaps: false);

                                // Rename file to include [SyncId]
                                var dir = Path.GetDirectoryName(path)!;
                                var ext = Path.GetExtension(path);
                                var newFileName = BuildStampedFileName(cleanFileName, song.SyncId.Value, ext);
                                var newFilePath = Path.Combine(dir, newFileName);

                                try
                                {
                                    if (!path.Equals(newFilePath, StringComparison.OrdinalIgnoreCase))
                                    {
                                        File.Move(path, newFilePath);
                                        RenameAssociatedFiles(path, newFilePath);
                                    }
                                    song.FilePath = newFilePath;
                                    song.Name = cleanFileName;
                                }
                                catch (Exception renameEx)
                                {
                                    DalamudApi.PluginLog.Warning(renameEx, $"[SongFileOperationHelper] Failed to rename file for SyncId [{song.SyncId}]: {path}");
                                    // Keep original path if rename fails
                                }

                                await _database.SongRepository.UpdateAsync(song);
                                DalamudApi.PluginLog.Debug($"[SongFileOperationHelper] Assigned SyncId [{song.SyncId}] to: {song.FilePath}");
                            }
                        }
                    }
                    else
                    {
                        // Standard import (SyncId feature disabled) - use clean name too so
                        // files that already have a [ID] stamp display correctly.
                        song = await _database.SongService.GetOrCreateFromFileAsync(path, cleanFileName, "", 0, songLength);
                    }

                    if (song == null)
                    {
                        DalamudApi.PluginLog.Warning($"[SongFileOperationHelper] Failed to create/get song from file {path}");
                        continue;
                    }

                    successfulSongs.Add(song);
                }
                catch (Exception ex)
                {
                    DalamudApi.PluginLog.Warning(ex, "[SongFileOperationHelper] Error when adding song");
                }
            }

            // 2. Bulk add all songs to playlist in one DB operation
            if (successfulSongs.Count > 0)
            {
                var addSuccess = await _database.PlaylistSongService.BulkAddSongsAsync(currentPlaylist.Id, successfulSongs.Select(s => s.Id));
                if (addSuccess)
                {
                    foreach (var song in successfulSongs)
                    {
                        currentPlaylist.AddSong(new PlaylistSong
                        {
                            Song = song,
                            IsPlayed = false,
                            AddedAt = DateTime.UtcNow
                        });
                    }
                }
                else
                {
                    DalamudApi.PluginLog.Warning("[SongFileOperationHelper] Bulk add to playlist failed");
                    successfulSongs.Clear();
                }
            }

            // 3. Calculate durations in parallel for songs that don't have them, then persist
            var songsToCalc = currentPlaylist.Songs
                .Where(ps => ps.Song != null && ps.Song.Duration == default)
                .Select(ps => ps.Song!)
                .ToList();

            if (songsToCalc.Count > 0)
            {
                await _database.MidiFileService.CalculateAllDurationsAsync(songsToCalc);
                foreach (var s in songsToCalc)
                {
                    await _database.SongService.UpdateAsync(s);
                }
            }
        });

        DalamudApi.PluginLog.Information($"[SongFileOperationHelper] File import complete in {sw.Elapsed.TotalMilliseconds} ms! success: {successfulSongs.Count}");
    }

    /// <summary>
    /// Sync song file metadata: validate file existence, update modification date, recalculate duration.
    /// </summary>
    public async Task SyncSongFileDataAsync(Song song)
    {
        if (song == null) return;

        if (await ComputeSyncFileDataAsync(song))
            await _database.SongService.UpdateAsync(song);
    }

    /// <summary>
    /// Computes updated file data (IsValid, FileLastModifiedAt, Duration) for a song in-memory.
    /// Does NOT persist to DB. Returns true if any field changed.
    /// When useSyncByFileId is true and the file is missing, attempts to find the file
    /// by scanning the original scan root for a file with the matching [SyncId] in its name.
    /// </summary>
    public async Task<bool> ComputeSyncFileDataAsync(Song song, bool useSyncByFileId = false)
    {
        return await ComputeSyncFileDataAsync(song, useSyncByFileId, null, null);
    }

    /// <summary>
    /// Computes updated file data for a song in-memory with selectable metadata fields.
    /// Always updates: FilePath, Duration, FileLastModifiedAt, IsValid.
    /// Optionally re-extracts metadata fields (SongName, Artist, etc.) from the filename
    /// using the provided extraction rules, for the fields specified in syncFields.
    /// Does NOT persist to DB. Returns true if any field changed.
    /// </summary>
    public async Task<bool> ComputeSyncFileDataAsync(
        Song song,
        bool useSyncByFileId,
        HashSet<ExtractionField>? syncFields,
        List<ExtractionRule>? extractionRules)
    {
        if (song == null) return false;

        bool updated = false;

        // Validate file path
        var hasValidFilePath = !string.IsNullOrWhiteSpace(song.FilePath) && File.Exists(song.FilePath);

        // If file missing and SyncId mode enabled, try to recover the path
        if (!hasValidFilePath && useSyncByFileId && song.SyncId.HasValue)
        {
            var recoveredPath = await TryLocateFileBySyncIdAsync(song.FilePath, song.SyncId.Value);
            if (recoveredPath != null)
            {
                DalamudApi.PluginLog.Information($"[SongFileOperationHelper] SyncId [{song.SyncId}] recovered path: {recoveredPath}");
                song.FilePath = recoveredPath;
                hasValidFilePath = true;
                updated = true;
            }
        }

        // When useSyncByFileId is active and a file exists, update path if it changed via SyncId lookup
        if (hasValidFilePath && useSyncByFileId && song.SyncId.HasValue)
        {
            // Check if the file at current path still has the correct SyncId
            var currentBaseName = Path.GetFileNameWithoutExtension(song.FilePath);
            var currentFileId = ExtractSyncId(currentBaseName);
            if (currentFileId.HasValue && currentFileId.Value == song.SyncId.Value)
            {
                // File name (without SyncId) may have changed - update song.Name
                var cleanName = CleanNameFromSyncId(currentBaseName);
                if (!string.Equals(song.Name, cleanName, StringComparison.Ordinal))
                {
                    song.Name = cleanName;
                    updated = true;
                }
            }
        }

        if (song.IsValid != hasValidFilePath)
        {
            song.IsValid = hasValidFilePath;
            updated = true;
        }

        // Update file last modified date if file exists
        if (hasValidFilePath)
        {
            try
            {
                var fileLastModified = File.GetLastWriteTime(song.FilePath);
                if (song.FileLastModifiedAt != fileLastModified)
                {
                    song.FileLastModifiedAt = fileLastModified;
                    updated = true;
                }
            }
            catch
            {
                // Ignore errors getting file date
            }
        }

        // Recalculate duration if file exists
        if (hasValidFilePath)
        {
            try
            {
                var midiFile = _database.MidiFileService.LoadMidiFile(song.FilePath);
                if (midiFile != null)
                {
                    var newDuration = midiFile.GetDurationTimeSpan() ?? TimeSpan.Zero;
                    if (song.Duration != newDuration)
                    {
                        song.Duration = newDuration;
                        updated = true;
                    }
                }
            }
            catch
            {
                // If we can't read the file, mark as invalid
                if (song.IsValid)
                {
                    song.IsValid = false;
                    updated = true;
                }
            }
        }

        // Re-extract optional metadata fields from filename if requested
        if (hasValidFilePath && syncFields != null && syncFields.Count > 0 && extractionRules != null)
        {
            var baseName = Path.GetFileNameWithoutExtension(song.FilePath);
            var cleanName = useSyncByFileId ? CleanNameFromSyncId(baseName) : baseName;
            var metadata = SongMetadataExtractor.Extract(cleanName, extractionRules, filePath: song.FilePath);

            if (syncFields.Contains(ExtractionField.SongName) && metadata.SongName != null
                && !string.Equals(song.Name, metadata.SongName, StringComparison.Ordinal))
            {
                song.Name = metadata.SongName;
                updated = true;
            }

            if (syncFields.Contains(ExtractionField.Artist) && metadata.Artist != null
                && !string.Equals(song.Artist, metadata.Artist, StringComparison.Ordinal))
            {
                song.Artist = metadata.Artist;
                updated = true;
            }

            if (syncFields.Contains(ExtractionField.ReleaseYear) && metadata.ReleaseYear.HasValue
                && song.ReleaseYear != metadata.ReleaseYear.Value)
            {
                song.ReleaseYear = metadata.ReleaseYear.Value;
                updated = true;
            }

            if (syncFields.Contains(ExtractionField.Rating) && metadata.Rating.HasValue
                && song.Rating != metadata.Rating.Value)
            {
                song.Rating = metadata.Rating.Value;
                updated = true;
            }

            if (syncFields.Contains(ExtractionField.Comments) && metadata.Comments != null
                && !string.Equals(song.Comments, metadata.Comments, StringComparison.Ordinal))
            {
                song.Comments = metadata.Comments;
                updated = true;
            }

            // Tags: handled separately since it requires service calls
            // Tag sync is deferred to the caller (DataOps) which has access to SongService
        }

        return updated;
    }

    /// <summary>
    /// Calculate duration for a song at given index in current playlist.
    /// Removes song if file no longer exists.
    /// </summary>
    public async Task CalculateSongDurationAsync(Playlist? currentPlaylist, int songIndex)
    {
        if (currentPlaylist == null || !currentPlaylist.IsValidSongIndex(songIndex))
            return;

        try
        {
            var ps = currentPlaylist.Songs[songIndex];
            var song = ps.Song;
            if (song == null) return;

            if (!File.Exists(song.FilePath))
            {
                await _onRemoveSongCallback(songIndex);
                DalamudApi.ShowNotification($"The song file no longer exists and has been removed from the playlist", NotificationType.Warning, 5000);
                return;
            }

            var midiFile = _database.MidiFileService.LoadMidiFile(song.FilePath);
            if (midiFile != null)
            {
                song.Duration = midiFile.GetDurationTimeSpan() ?? TimeSpan.Zero;
                _ = _database.SongService.UpdateAsync(song);
            }
        }
        catch (Exception e)
        {
            DalamudApi.PluginLog.Warning(e, "[SongFileOperationHelper] Error when getting song duration");
        }
    }

    // ==================== Helper Methods ====================

    // Regex: matches the last [N] bracket before the file extension.
    // Examples: "my song [42].mid" → 42 | "live [show] [7].mid" → 7
    private static readonly Regex SyncIdRegex = new(@"\[(\d+)\]\s*$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>Associated file extensions that should be renamed alongside a MIDI file.</summary>
    private static readonly string[] AssociatedExtensions = { ".json", ".lrc" };

    /// <summary>
    /// Extract the embedded SyncId from a file name (without extension).
    /// Returns null if no [N] pattern is found.
    /// </summary>
    public static int? ExtractSyncId(string fileNameWithoutExtension)
    {
        if (string.IsNullOrWhiteSpace(fileNameWithoutExtension)) return null;
        var match = SyncIdRegex.Match(fileNameWithoutExtension);
        return match.Success ? int.Parse(match.Groups[1].Value) : null;
    }

    /// <summary>
    /// Returns true if the file name (without extension) already contains a trailing [N] pattern.
    /// </summary>
    public static bool HasSyncIdInFileName(string fileNameWithoutExtension)
    {
        return ExtractSyncId(fileNameWithoutExtension).HasValue;
    }

    /// <summary>
    /// Remove the trailing [N] stamp from a display name, e.g. "my song [42]" → "my song".
    /// </summary>
    public static string CleanNameFromSyncId(string fileNameWithoutExtension)
    {
        if (string.IsNullOrWhiteSpace(fileNameWithoutExtension)) return fileNameWithoutExtension;
        return SyncIdRegex.Replace(fileNameWithoutExtension, "").TrimEnd();
    }

    /// <summary>
    /// Build a stamped file name: "cleanBaseName [syncId].ext"
    /// </summary>
    public static string BuildStampedFileName(string cleanBaseName, int syncId, string ext)
    {
        return $"{cleanBaseName} [{syncId}]{ext}";
    }

    /// <summary>
    /// Rename associated files (.json, .lrc) that share the same base name as the MIDI file.
    /// Both old and new paths should be the full MIDI file path.
    /// </summary>
    public static void RenameAssociatedFiles(string oldMidiPath, string newMidiPath)
    {
        if (string.IsNullOrWhiteSpace(oldMidiPath) || string.IsNullOrWhiteSpace(newMidiPath))
            return;

        var dir = Path.GetDirectoryName(oldMidiPath);
        if (string.IsNullOrEmpty(dir)) return;

        var oldBaseName = Path.GetFileNameWithoutExtension(oldMidiPath);
        var newBaseName = Path.GetFileNameWithoutExtension(newMidiPath);

        if (string.Equals(oldBaseName, newBaseName, StringComparison.OrdinalIgnoreCase))
            return; // Nothing to rename

        foreach (var ext in AssociatedExtensions)
        {
            var oldAssocPath = Path.Combine(dir, oldBaseName + ext);
            if (!File.Exists(oldAssocPath)) continue;

            var newAssocPath = Path.Combine(dir, newBaseName + ext);
            try
            {
                File.Move(oldAssocPath, newAssocPath);
                DalamudApi.PluginLog.Debug($"[SongFileOperationHelper] Renamed associated file: {oldAssocPath} → {newAssocPath}");
            }
            catch (Exception ex)
            {
                DalamudApi.PluginLog.Warning(ex, $"[SongFileOperationHelper] Failed to rename associated file: {oldAssocPath}");
            }
        }
    }

    /// <summary>
    /// Derive the scan root from an existing file path by walking up until the parent
    /// is the drive root (e.g. "C:\"). This yields the top-level folder under the drive
    /// without any config.
    /// Example: "C:\music\folder\sub\file.mid" → "C:\music"
    /// </summary>
    public static string DeriveScanRoot(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath)) return string.Empty;

        var driveRoot = Path.GetPathRoot(filePath);
        if (string.IsNullOrEmpty(driveRoot)) return string.Empty;

        var dir = Path.GetDirectoryName(filePath);
        if (string.IsNullOrEmpty(dir)) return driveRoot;

        while (true)
        {
            var parent = Path.GetDirectoryName(dir);
            // If parent is null or equals the drive root, 'dir' is the first-level folder
            if (parent == null || string.Equals(parent, driveRoot, StringComparison.OrdinalIgnoreCase))
                return dir;
            dir = parent;
        }
    }

    /// <summary>
    /// Get the next SyncId to assign:
    /// - fillGaps=false: MAX(existing SyncIds) + 1
    /// - fillGaps=true: find the smallest gap first, then continue after max
    /// </summary>
    public static async Task<int> GetNextSyncIdAsync(ISongRepository songRepository, bool fillGaps, HashSet<int>? pendingIds = null)
    {
        if (!fillGaps)
        {
            var max = await songRepository.GetMaxSyncIdAsync();
            if (pendingIds != null && pendingIds.Count > 0)
                max = Math.Max(max, pendingIds.Max());
            return max + 1;
        }

        var all = await songRepository.GetAllSyncIdsAsync();
        if (pendingIds != null)
            all.AddRange(pendingIds);

        var sortedIds = all.Distinct().OrderBy(id => id).ToList();
        if (sortedIds.Count == 0) return 1;

        int expected = 1;
        foreach (var id in sortedIds)
        {
            if (id > expected) break; // found a gap
            expected = id + 1;
        }
        return expected;
    }

    /// <summary>
    /// Scan the derived root folder of the original file path recursively,
    /// looking for a .mid/.midi file with [syncId] embedded in the name.
    /// Returns the found path, or null if 0 or multiple matches.
    /// </summary>
    private static Task<string?> TryLocateFileBySyncIdAsync(string originalFilePath, int syncId)
    {
        return Task.Run<string?>(() =>
        {
            try
            {
                var scanRoot = DeriveScanRoot(originalFilePath);
                if (string.IsNullOrEmpty(scanRoot) || !Directory.Exists(scanRoot))
                    return null;

                var stamp = $"[{syncId}]";
                var matches = Directory
                    .EnumerateFiles(scanRoot, "*.*", SearchOption.AllDirectories)
                    .Where(f =>
                    {
                        var ext = Path.GetExtension(f);
                        if (!ext.Equals(".mid", StringComparison.OrdinalIgnoreCase) &&
                            !ext.Equals(".midi", StringComparison.OrdinalIgnoreCase))
                            return false;

                        var nameNoExt = Path.GetFileNameWithoutExtension(f);
                        var extracted = ExtractSyncId(nameNoExt);
                        return extracted.HasValue && extracted.Value == syncId;
                    })
                    .Take(2) // short-circuit after finding 2 (duplicate detection)
                    .ToList();

                if (matches.Count == 1)
                    return matches[0];

                if (matches.Count > 1)
                    DalamudApi.PluginLog.Warning($"[SongFileOperationHelper] Duplicate SyncId [{syncId}] found in scan root '{scanRoot}': {string.Join(", ", matches)}");

                return null;
            }
            catch (Exception ex)
            {
                DalamudApi.PluginLog.Error(ex, $"[SongFileOperationHelper] Error scanning for SyncId [{syncId}]");
                return null;
            }
        });
    }

    /// <summary>
    /// Validate file paths and yield only valid MIDI files.
    /// </summary>
    private IEnumerable<(MidiFile, string)> CheckValidFiles(IEnumerable<string> filePaths)
    {
        foreach (var path in filePaths)
        {
            if (!Path.GetExtension(path).Equals(".mid", StringComparison.OrdinalIgnoreCase) &&
                !Path.GetExtension(path).Equals(".midi", StringComparison.OrdinalIgnoreCase))
                continue;

            var file = _database.MidiFileService.LoadMidiFile(path);
            if (file is not null)
                yield return (file, path);
        }
    }
}
