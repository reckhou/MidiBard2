using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

using MidiBard.Playlist;
using MidiBard.Playlist.Helpers;
using MidiBard.Resources;

namespace MidiBard;

/// <summary>
/// Window for editing a PlaylistSong and its related Song within a specific playlist context.
/// Edits composite: Song metadata (global) + PlaylistSong state (playlist-scoped).
/// </summary>
internal class PlaylistSongEditWindow : ThemedWindow
{
    private Configuration Config { get; }
    private WindowManager Windows { get; }
    private PlaylistManager PlaylistManager { get; }
    private readonly SongImportHelper _importHelper;

    // IDs for the entities being edited
    private int _playlistId = -1;
    private int _songId = -1;
    private bool _isLoading = true;

    // Edit state - nested class for organization
    private class EditState
    {
        // Song fields (global)
        public string EditName = string.Empty;
        public string EditArtist = string.Empty;
        public int EditReleaseYear = 0;
        public int EditRating = 0;
        public int EditPlayCount = 0;
        public string EditFilePath = string.Empty;
        public string EditDuration = string.Empty;
        public string EditComments = string.Empty;

        // File path change
        public bool UpdateSongName = false;
        public string FilePathError = string.Empty;

        // PlaylistSong fields (playlist-scoped)
        public bool EditIsPlayed = false;
        public string EditAddedAt = string.Empty;

        // Tag management
        public List<Tag> AvailableTags = new();
        public List<Tag> SongTags = new();
        public int SelectedTagIndex = 0;
    }

    private EditState _editState = new();

    private readonly DatabaseAccessor _database;

    public PlaylistSongEditWindow(Configuration config, WindowManager windows, PlaylistManager playlistManager, DatabaseAccessor database, SongImportHelper importHelper)
        : base($"{Plugin.Name} Edit Playlist Song###PlaylistSonEditgWindow")
    {
        _database = database;
        Config = config;
        Windows = windows;
        PlaylistManager = playlistManager;
        _importHelper = importHelper;

        Size = ImGuiHelpers.ScaledVector2(600, 700);
        SizeCondition = ImGuiCond.FirstUseEver;
    }

    /// <summary>
    /// Initialize editing for a specific PlaylistSong within a playlist.
    /// Call this to open the window with data loaded.
    /// </summary>
    public void EditPlaylistSong(int playlistId, int songId)
    {
        ResetState();

        _playlistId = playlistId;
        _songId = songId;
        _isLoading = true;

        // Load data asynchronously
        _ = LoadDataAsync();

        this.Toggle();
    }

    private async Task LoadDataAsync()
    {
        try
        {
            var songService = _database.SongService;
            var playlistService = _database.PlaylistService;

            var song = await songService.GetByIdAsync(_songId);
            var playlist = await playlistService.GetByIdAsync(_playlistId);

            if (song == null || playlist == null)
            {
                DalamudApi.PluginLog.Warning("[PlaylistSonEditgWindow] Failed to load song or playlist");
                return;
            }

            // Find the PlaylistSong within the playlist
            var playlistSong = playlist.Songs.FirstOrDefault(ps => ps.Song?.Id == _songId);
            if (playlistSong == null)
            {
                DalamudApi.PluginLog.Warning("[PlaylistSonEditgWindow] Song not found in playlist");
                return;
            }

            // Populate edit state - Song fields
            _editState.EditName = song.Name ?? "";
            _editState.EditArtist = song.Artist ?? "";
            _editState.EditReleaseYear = song.ReleaseYear;
            _editState.EditRating = song.Rating;
            _editState.EditPlayCount = song.PlayCount;
            _editState.EditFilePath = song.FilePath ?? "";
            _editState.EditDuration = song.Duration.ToString(@"mm\:ss");
            _editState.EditComments = song.Comments ?? "";

            // Populate edit state - PlaylistSong fields
            _editState.EditIsPlayed = playlistSong.IsPlayed;
            _editState.EditAddedAt = playlistSong.AddedAt.ToString("g");

            // Split tags into assigned and available
            var allTags = await _database.TagService.GetAllAsync();
            var assignedTagIds = song.Tags.Select(t => t.Id).ToHashSet();
            _editState.SongTags = song.Tags.ToList();
            _editState.AvailableTags = allTags.Where(t => !assignedTagIds.Contains(t.Id)).ToList();

            _isLoading = false;
        }
        catch (Exception ex)
        {
            DalamudApi.PluginLog.Error(ex, "[PlaylistSonEditgWindow] Error loading data");
            _isLoading = false;
        }
    }

    public override void OnClose()
    {
        ResetState();
        base.OnClose();
    }

    public async Task RefreshTagsAsync()
    {
        if (_songId < 0) return;
        var allTags = await _database.TagService.GetAllAsync();
        var allTagIds = allTags.Select(t => t.Id).ToHashSet();
        var tagById = allTags.ToDictionary(t => t.Id);

        _editState.SongTags = _editState.SongTags.Where(t => allTagIds.Contains(t.Id)).ToList();
        foreach (var st in _editState.SongTags)
            if (tagById.TryGetValue(st.Id, out var updated)) st.Name = updated.Name;

        var assignedIds = _editState.SongTags.Select(t => t.Id).ToHashSet();
        _editState.AvailableTags = allTags.Where(t => !assignedIds.Contains(t.Id)).ToList();
    }

    private void ResetState()
    {
        _playlistId = -1;
        _songId = -1;
        _editState = new EditState();
        _isLoading = true;
    }

    public override void Draw()
    {
        if (_isLoading)
        {
            ImUi.DrawColoredBanner("Loading...", Style.Colors.Violet);
            return;
        }

        DrawEditForm();
    }

    private void DrawEditForm()
    {
        ImGui.Text(Language.playlist_song_edit_name);
        ImGui.SetNextItemWidth(-1);
        ImGui.InputText("##EditPlaylistSongName", ref _editState.EditName, 256);

        ImGui.Text(Language.common_label_artist);
        ImGui.SetNextItemWidth(-1);
        ImGui.InputText("##EditPlaylistSongArtist", ref _editState.EditArtist, 256);

        ImGui.Text(Language.playlist_song_edit_year);
        ImGui.SetNextItemWidth(200 * ImGuiHelpers.GlobalScale);
        if (ImGui.InputInt("##EditPlaylistSongYear", ref _editState.EditReleaseYear, 1, 1, flags: ImGuiInputTextFlags.AutoSelectAll))
        {
            if (_editState.EditReleaseYear < 0)
                _editState.EditReleaseYear = 0;
        }

        ImGui.Text(Language.common_label_play_count);
        ImGui.SetNextItemWidth(200 * ImGuiHelpers.GlobalScale);
        if (ImGui.InputInt("##EditPlaylistSongPlayCount", ref _editState.EditPlayCount, 1, 1, flags: ImGuiInputTextFlags.AutoSelectAll))
        {
            if (_editState.EditPlayCount < 0)
                _editState.EditPlayCount = 0;
        }

        ImGui.Text(Language.common_label_rating);
        ImGui.SliderInt("##EditPlaylistSongRating", ref _editState.EditRating, 0, 5);

        ImUi.TextIcon(FontAwesomeIcon.Clock);
        ImGui.SameLine();
        ImGui.Text($"{Language.common_label_duration}: {_editState.EditDuration}");

        ImGui.Text(Language.common_label_file_path);
        ImGui.SameLine();
        ImUi.HelpMarker("Selecting a new file recalculates the duration and updates the path.\nIf 'Update Song Name' is checked, the song name will be overwritten from the new file.");

        if (ImUi.IconButtonStyled(FontAwesomeIcon.FolderOpen, ImUiTone.Primary, "##ChangePlaylistSongFilePath", Language.playlist_song_edit_change_path))
            _ = ChangeFilePathAsync();
        ImGui.SameLine();
        ImGui.Checkbox($"{Language.playlist_song_edit_update_name}##PLUpdateSongName", ref _editState.UpdateSongName);

        ImGui.Spacing();
        ImGui.TextWrapped(_editState.EditFilePath);
        ImGui.Spacing();

        if (!string.IsNullOrEmpty(_editState.FilePathError))
            ImGui.TextColored(Style.Colors.Red, _editState.FilePathError);

        ImGui.Spacing();

        ImGui.Text(Language.common_label_comments);
        ImGui.InputTextMultiline("##EditPlaylistSongComments", ref _editState.EditComments, 1024, ImGuiHelpers.ScaledVector2(-1, 80));

        ImGui.Separator();

        ImGui.Text(Language.playlist_song_edit_playlist_scoped);

        ImGui.Checkbox("##EditPlaylistSongIsPlayed", ref _editState.EditIsPlayed);
        ImGui.SameLine();
        ImGui.Text(Language.common_label_played);

        ImGui.Text(Language.playlist_song_edit_added_at);
        ImGui.TextWrapped(_editState.EditAddedAt);

        ImGui.Separator();

        ImGui.Text(Language.common_label_tags);

        if (_editState.AvailableTags.Count > 0)
        {
            var tagNames = _editState.AvailableTags.Select(t => t.Name).ToList();
            string selectedTag = tagNames.Count > 0 && _editState.SelectedTagIndex >= 0 && _editState.SelectedTagIndex < tagNames.Count ? tagNames[_editState.SelectedTagIndex] : "";
            if (ImUi.SearchCombo("##EditPlaylistSongAddTagCombo", tagNames, ref selectedTag, maxVisible: 10))
            {
                var idx = tagNames.IndexOf(selectedTag);
                if (idx >= 0 && idx < _editState.AvailableTags.Count)
                {
                    var tag = _editState.AvailableTags[idx];
                    _editState.AvailableTags.RemoveAt(idx);
                    _editState.SongTags.Add(tag);
                    _editState.SelectedTagIndex = 0;
                }
            }
        }
        else if (_editState.SongTags.Count > 0)
        {
            ImGui.TextDisabled(Language.playlist_song_edit_tags_all_added);
        }

        ImGui.Separator();

        using (ImRaii.Child("##PLTagsScrollableContent", ImGuiHelpers.ScaledVector2(-1, 150), false))
        {
            if (_editState.SongTags.Count > 0)
            {
                foreach (var tag in _editState.SongTags.ToList())
                {
                    if (ImUi.IconButtonStyled(FontAwesomeIcon.Times, ImUiTone.Danger, $"##RemoverSongTag_{tag.Id}", Language.common_action_remove))
                    {
                        _editState.SongTags.Remove(tag);
                        _editState.AvailableTags.Add(tag);
                        _editState.AvailableTags.Sort((a, b) =>
                            string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
                        _editState.SelectedTagIndex = 0;
                    }
                    ImGui.SameLine();
                    ImGui.Text(tag.Name);
                }
            }
            else
            {
                ImGui.Text(Language.playlist_song_edit_tags_none);
            }
        }

        ImGui.Separator();

        if (ImUi.ButtonStyled($"{Language.common_action_save}##EditPlaylistSongSave", ImUiTone.Success, ImGuiHelpers.ScaledVector2(100, 0)))
            _ = SaveAsync();

        ImGui.SameLine();

        if (ImUi.ButtonStyled($"{Language.common_action_cancel}##EditPlaylistSongCancel", ImUiTone.Danger, ImGuiHelpers.ScaledVector2(100, 0)))
            this.IsOpen = false;
    }

    private async Task ChangeFilePathAsync()
    {
        var newFilePath = await _importHelper.GetMidiFilePathAsync(Path.GetDirectoryName(_editState.EditFilePath));

        if (string.IsNullOrWhiteSpace(newFilePath) || newFilePath == _editState.EditFilePath)
            return;

        var existing = await _database.SongRepository.GetByFilePathAsync(newFilePath);
        if (existing != null && existing.Id != _songId)
        {
            _editState.FilePathError = $"File already registered as \"{existing.Name}\".";
            return;
        }

        _editState.FilePathError = string.Empty;
        _editState.EditFilePath = newFilePath;

        if (_editState.UpdateSongName)
        {
            var midiName = _database.MidiFileService.ExtractSongNameFromMidi(newFilePath);
            var metadata = SongMetadataExtractor.Extract(midiName, Config.ExtractionRules, filePath: newFilePath);
            _editState.EditName = metadata.SongName ?? midiName ?? Path.GetFileNameWithoutExtension(newFilePath);
        }

        var duration = await _database.MidiFileService.CalculateDurationFromFileAsync(newFilePath);
        _editState.EditDuration = duration.ToString(@"mm\:ss");
    }

    private async Task SaveAsync()
    {
        try
        {
            var songService = _database.SongService;
            var playlistService = _database.PlaylistService;

            // Update Song metadata via service
            var song = await songService.GetByIdAsync(_songId);
            if (song != null)
            {
                song.Name = _editState.EditName;
                song.Artist = _editState.EditArtist;
                song.ReleaseYear = _editState.EditReleaseYear;
                song.Rating = _editState.EditRating;
                song.PlayCount = _editState.EditPlayCount;
                song.FilePath = _editState.EditFilePath;
                song.Comments = _editState.EditComments;
                song.Tags = _editState.SongTags;

                await songService.UpdateAsync(song);

                // Sync file metadata (FilePath, FileLastModifiedAt, Duration) from disk
                await PlaylistManager.SyncSongFileDataAsync(song);
            }

            // Update PlaylistSong state via playlist service
            var playlist = await playlistService.GetByIdAsync(_playlistId);
            if (playlist != null)
            {
                var playlistSong = playlist.Songs.FirstOrDefault(ps => ps.Song?.Id == _songId);
                if (playlistSong != null)
                {
                    playlistSong.IsPlayed = _editState.EditIsPlayed;
                }

                playlist.UpdatedAt = DateTime.UtcNow;
                await playlistService.UpdateAsync(playlist);
            }

            DalamudApi.PluginLog.Information($"[PlaylistSonEditgWindow] Saved changes for song {_songId}");

            Windows.RefreshSongWindows();

            this.IsOpen = false;
        }
        catch (Exception ex)
        {
            DalamudApi.PluginLog.Error(ex, "[PlaylistSonEditgWindow] Error saving changes");
        }
    }
}
