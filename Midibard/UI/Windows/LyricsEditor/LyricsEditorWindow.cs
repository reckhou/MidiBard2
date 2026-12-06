using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;

using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.ImGuiNotification;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;

using Melanchall.DryWetMidi.Interaction;

using MidiBard.Control.MidiControl;
using MidiBard.Control.MidiControl.PlaybackInstance;
using MidiBard.Extensions.DryWetMidi;
using MidiBard.Ipc;
using MidiBard.Playlist;
using MidiBard.Util.Lyrics;

using MidiBard.Resources;

namespace MidiBard;

/// <summary>
/// The .lrc editor. It edits a copy of the lyrics; Save writes the file and makes the clients playing that song
/// reload it (without posting anything twice). Line editing, tap mode, paste and shift are in the Lines part.
/// </summary>
internal partial class LyricsEditorWindow : ThemedWindow, IDisposable
{
    private const string LrcFileFilter = "Lyric file (*.lrc)|*.lrc";
    private const string UnsavedPopupId = "###lyricsUnsaved";
    private const int MaxUndo = 200;

    /// <summary>The tags shown as fields; the others go under "More tags".</summary>
    private static (string Tag, string Label, string Hint)[] KnownTags =>
    [
        ("ti", Language.lyrics_editor_tag_title, Language.lyrics_editor_tag_title_hint),
        ("ar", Language.common_label_artist, ""),
        ("al", Language.lyrics_editor_tag_album, ""),
        ("by", Language.lyrics_editor_tag_by, Language.lyrics_editor_tag_by_hint),
    ];

    private static readonly HashSet<string> HiddenTags = ["ti", "ar", "al", "by", "offset"];

    private readonly Configuration _config;
    private readonly IpcProvider _ipcProvider;
    private readonly FileDialogService _fileDialogService;
    private readonly LyricsPlayer _lyricsPlayer;
    private readonly DatabaseAccessor _database;
    private readonly PlaybackSession _session;

    private Lyrics _lyrics;
    private bool _unsaved;
    private readonly List<Snapshot> _undo = new();
    private readonly List<Snapshot> _redo = new();

    /// <summary>Runs once the user saved or discarded the unsaved changes.</summary>
    private Action? _pendingAction;
    private bool _openUnsavedPopup;

    private string _newTagName = "";
    private string _newTagValue = "";

    private List<LyricEntry> Lines => _lyrics.LrcLines;

    private sealed record Snapshot(Dictionary<string, string> Metadata, List<LyricEntry> Lines, int SelectedIndex);

    public LyricsEditorWindow(Configuration config, IpcProvider ipcProvider, FileDialogService fileDialogService, LyricsPlayer lyricsPlayer, DatabaseAccessor database, PlaybackSession session)
        : base($"{Plugin.Name} {Language.lyrics_editor_title}###LyricsEditorWindow")
    {
        _config = config;
        _ipcProvider = ipcProvider;
        _fileDialogService = fileDialogService;
        _lyricsPlayer = lyricsPlayer;
        _database = database;
        _session = session;

        // lyrics loaded before the window existed (it is created on first use)
        _lyrics = lyricsPlayer.LyricsLoaded() ? lyricsPlayer.CurrentLyrics.Clone() : new Lyrics();
        lyricsPlayer.LyricsLoadedFromFile += OnSongLyricsLoaded;

        Size = ImGuiHelpers.ScaledVector2(640, 480);
        SizeCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = new WindowSizeConstraints { MinimumSize = ImGuiHelpers.ScaledVector2(420, 260) };
    }

    public void Dispose() => _lyricsPlayer.LyricsLoadedFromFile -= OnSongLyricsLoaded;

    /// <summary>True when the editor shows the .lrc of the loaded song: playback tools (jump, stamp, follow) work.</summary>
    private bool EditingLoadedSong => _session.IsLoaded && _lyricsPlayer.IsLyricsOfLoadedSong(_lyrics.FilePath);

    public override void PreDraw()
    {
        WindowName = $"{Plugin.Name} {Language.lyrics_editor_title}{(_lyrics.FilePath is { } p ? " - " + Path.GetFileName(p) : "")}###LyricsEditorWindow";
        if (_unsaved) Flags |= ImGuiWindowFlags.UnsavedDocument;
        else Flags &= ~ImGuiWindowFlags.UnsavedDocument;
        base.PreDraw();
    }

    public override void OnClose()
    {
        if (!_unsaved) return;
        // keep the window open until the changes are saved or discarded
        IsOpen = true;
        RunAfterConfirm(() => IsOpen = false);
    }

    public override void Draw()
    {
        HandleShortcuts();
        DrawToolbar();
        DrawSongStatus();
        DrawSongInfo();
        ImGui.Separator();
        DrawLineTools();
        DrawLines();
        DrawUnsavedPopup();
    }

    #region Toolbar

    private void DrawToolbar()
    {
        using var spacing = ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, ImGuiHelpers.ScaledVector2(4, 4));

        if (ImUi.IconButton(FontAwesomeIcon.File, "##lrcNew", Language.lyrics_editor_new_tooltip))
            RunAfterConfirm(() => SetLyrics(GetLrcFromPlayback(_session.Current)));

        ImGui.SameLine();
        if (ImUi.IconButton(FontAwesomeIcon.FolderOpen, "##lrcOpen", Language.lyrics_editor_open_tooltip))
            RunAfterConfirm(OpenFileDialog);

        ImGui.SameLine();
        Vector4? saveColor = _unsaved ? _config.themeColor : null;
        if (ImUi.IconButton(FontAwesomeIcon.Save, "##lrcSave", _lyrics.FilePath is null ? Language.lyrics_editor_save_as_tooltip : string.Format(Language.lyrics_editor_save_to_tooltip, _lyrics.FilePath), saveColor))
            Save();

        ImGui.SameLine();
        using (ImRaii.Disabled(!_unsaved || _lyrics.FilePath is null || !File.Exists(_lyrics.FilePath)))
        {
            if (ImUi.IconButton(FontAwesomeIcon.History, "##lrcRevert", Language.lyrics_editor_revert_tooltip))
                RunAfterConfirm(() => SetLyrics(new Lyrics(_lyrics.FilePath)));
        }

        ImGui.SameLine();
        ImGui.TextDisabled("|");
        ImGui.SameLine();
        using (ImRaii.Disabled(_undo.Count == 0))
        {
            if (ImUi.IconButton(FontAwesomeIcon.Undo, "##lrcUndo", Language.lyrics_editor_undo_tooltip))
                Undo();
        }

        ImGui.SameLine();
        using (ImRaii.Disabled(_redo.Count == 0))
        {
            if (ImUi.IconButton(FontAwesomeIcon.Redo, "##lrcRedo", Language.lyrics_editor_redo_tooltip))
                Redo();
        }

        // lyrics sync on the right
        var syncText = string.Format(Language.lyrics_editor_sync, _lyricsPlayer.SyncMs.ToString("+0;-0;0"));
        var width = ImGui.CalcTextSize(syncText).X + ImGui.GetFrameHeight() * 2 + ImGui.GetStyle().ItemSpacing.X * 2;
        ImGui.SameLine(Math.Max(ImGui.GetCursorPosX(), ImGui.GetWindowContentRegionMax().X - width));
        if (ImUi.IconButton(FontAwesomeIcon.Minus, "##lrcSyncMinus", Language.lyrics_editor_sync_later))
            _lyricsPlayer.SyncMs -= 50;
        ImGui.SameLine();
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted(syncText);
        ImUi.ToolTip(Language.lyrics_editor_sync_tooltip);
        ImGui.SameLine();
        if (ImUi.IconButton(FontAwesomeIcon.Plus, "##lrcSyncPlus", Language.lyrics_editor_sync_earlier))
            _lyricsPlayer.SyncMs += 50;
    }

    /// <summary>Which file is edited and whether it is the loaded song's.</summary>
    private void DrawSongStatus()
    {
        if (EditingLoadedSong)
        {
            ImUi.TextIcon(FontAwesomeIcon.Music, _config.themeColor);
            ImGui.SameLine();
            ImGui.TextUnformatted(_lyricsPlayer.CurrentLyrics.HasLyric() || _lyrics.HasLyric() ? Language.lyrics_editor_status_loaded : Language.lyrics_editor_status_new);
            if (!_config.playLyrics)
            {
                ImGui.SameLine();
                ImGui.TextColored(Style.Colors.Red, Language.lyrics_editor_status_lyrics_off);
            }
            return;
        }

        ImUi.TextMuted(_lyrics.FilePath is null
            ? Language.lyrics_editor_status_not_saved
            : string.Format(Language.lyrics_editor_status_other_song, Path.GetFileName(_lyrics.FilePath)));
        if (_session.IsLoaded)
        {
            ImGui.SameLine();
            if (ImGui.SmallButton($"{Language.lyrics_editor_edit_loaded}##editLoadedSong"))
                RunAfterConfirm(EditLoadedSong);
        }
    }

    private void EditLoadedSong()
    {
        SetLyrics(_lyricsPlayer.HasLyric() && _lyricsPlayer.IsLyricsOfLoadedSong(_lyricsPlayer.CurrentLyrics.FilePath)
            ? _lyricsPlayer.CurrentLyrics.Clone()
            : GetLrcFromPlayback(_session.Current));
    }

    private void DrawSongInfo()
    {
        if (!ImGui.CollapsingHeader($"{Language.lyrics_editor_song_info}###lrcSongInfo"))
            return;

        // one field per line: label above, input full width
        foreach (var (tag, label, hint) in KnownTags)
        {
            ImGui.TextUnformatted(label);
            var value = _lyrics.LrcMetadata.GetValueOrDefault(tag) ?? "";
            ImGui.SetNextItemWidth(-1);
            TrackTextEdit(ImGui.InputTextWithHint($"##tag_{tag}", hint, ref value, 256), () =>
            {
                if (string.IsNullOrEmpty(value)) _lyrics.LrcMetadata.Remove(tag);
                else _lyrics.LrcMetadata[tag] = value;
            });
        }

        ImGui.TextUnformatted(Language.lyrics_editor_offset);
        ImUi.ToolTip(Language.lyrics_editor_offset_tooltip);
        var offset = (int)_lyrics.GetOffset();
        ImGui.SetNextItemWidth(-1);
        TrackTextEdit(ImGui.InputInt("##tag_offset", ref offset, 10, 100), () =>
        {
            if (offset == 0) _lyrics.LrcMetadata.Remove("offset");
            else _lyrics.LrcMetadata["offset"] = offset.ToString();
        });

        DrawMoreTags();
    }

    private void DrawMoreTags()
    {
        using var node = ImRaii.TreeNode($"{Language.lyrics_editor_more_tags}###lrcMoreTags");
        if (!node) return;

        using var table = ImRaii.Table("##lrcMoreTags", 3, ImGuiTableFlags.SizingStretchProp);
        if (!table) return;

        ImGui.TableSetupColumn("tag", ImGuiTableColumnFlags.WidthStretch, 1);
        ImGui.TableSetupColumn("value", ImGuiTableColumnFlags.WidthStretch, 3);
        ImGui.TableSetupColumn("##btn", ImGuiTableColumnFlags.WidthFixed);

        string? remove = null;
        foreach (var (tag, value) in _lyrics.LrcMetadata.Where(kv => !HiddenTags.Contains(kv.Key)).ToList())
        {
            using var id = ImRaii.PushId(tag);
            ImGui.TableNextColumn();
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted(tag);
            ImGui.TableNextColumn();
            var editValue = value;
            ImGui.SetNextItemWidth(-1);
            TrackTextEdit(ImGui.InputText("##v", ref editValue, 256), () => _lyrics.LrcMetadata[tag] = editValue);
            ImGui.TableNextColumn();
            if (ImUi.IconButton(FontAwesomeIcon.TrashAlt, "##del", Language.lyrics_editor_remove_tag))
                remove = tag;
        }

        if (remove != null)
            Mutate(() => _lyrics.LrcMetadata.Remove(remove));

        ImGui.TableNextColumn();
        ImGui.SetNextItemWidth(-1);
        var add = ImGui.InputTextWithHint("##newtag", Language.lyrics_editor_new_tag, ref _newTagName, 64, ImGuiInputTextFlags.EnterReturnsTrue);
        ImGui.TableNextColumn();
        ImGui.SetNextItemWidth(-1);
        add |= ImGui.InputTextWithHint("##newtagvalue", Language.lyrics_editor_tag_value, ref _newTagValue, 256, ImGuiInputTextFlags.EnterReturnsTrue);
        ImGui.TableNextColumn();
        add |= ImUi.IconButton(FontAwesomeIcon.Plus, "##addtag", Language.lyrics_editor_add_tag);

        var newTag = _newTagName.Trim();
        if (add && newTag.Length > 0 && !_lyrics.LrcMetadata.ContainsKey(newTag))
        {
            var newValue = _newTagValue;
            Mutate(() => _lyrics.LrcMetadata[newTag] = newValue);
            _newTagName = "";
            _newTagValue = "";
        }
    }

    #endregion

    #region Undo

    private Snapshot TakeSnapshot() => new(
        new Dictionary<string, string>(_lyrics.LrcMetadata),
        Lines.Select(l => l.Clone()).ToList(),
        _selected is null ? -1 : Lines.IndexOf(_selected));

    private void PushUndo(Snapshot snapshot)
    {
        _undo.Add(snapshot);
        if (_undo.Count > MaxUndo) _undo.RemoveAt(0);
        _redo.Clear();
    }

    /// <summary>Applies a change as one undo step; <paramref name="sort"/> when it moved a line in time.</summary>
    private void Mutate(Action change, bool sort = false)
    {
        PushUndo(TakeSnapshot());
        change();
        if (sort) _lyrics.Sort();
        _unsaved = true;
    }

    private Snapshot? _textEditSnapshot;

    /// <summary>
    /// For a text field: the state before typing is one undo step, pushed once the field is left.
    /// Call right after the widget, with its return value and the action that applies its value.
    /// </summary>
    private void TrackTextEdit(bool changed, Action apply, bool sort = false)
    {
        if (ImGui.IsItemActivated())
            _textEditSnapshot = TakeSnapshot();

        if (changed)
        {
            apply();
            _unsaved = true;
        }

        if (ImGui.IsItemDeactivatedAfterEdit() && _textEditSnapshot != null)
        {
            PushUndo(_textEditSnapshot);
            _textEditSnapshot = null;
            if (sort) _lyrics.Sort();
        }
    }

    private void Undo() => Restore(_undo, _redo);
    private void Redo() => Restore(_redo, _undo);

    private void Restore(List<Snapshot> from, List<Snapshot> to)
    {
        if (from.Count == 0) return;
        to.Add(TakeSnapshot());
        var snapshot = from[^1];
        from.RemoveAt(from.Count - 1);

        _lyrics.LrcMetadata = new Dictionary<string, string>(snapshot.Metadata);
        _lyrics.LrcLines = snapshot.Lines.Select(l => l.Clone()).ToList();
        _selected = snapshot.SelectedIndex >= 0 && snapshot.SelectedIndex < Lines.Count ? Lines[snapshot.SelectedIndex] : null;
        _unsaved = true;
    }

    #endregion

    #region Shortcuts

    private void HandleShortcuts()
    {
        if (!ImGui.IsWindowFocused(ImGuiFocusedFlags.RootAndChildWindows) || ImGui.IsPopupOpen("", ImGuiPopupFlags.AnyPopupId))
            return;

        var io = ImGui.GetIO();
        if (io.KeyCtrl && ImGui.IsKeyPressed(ImGuiKey.S, false))
        {
            Save();
            return;
        }

        if (io.WantTextInput) return;

        if (io.KeyCtrl && ImGui.IsKeyPressed(ImGuiKey.Z, false))
        {
            if (io.KeyShift) Redo();
            else Undo();
        }
        else if (io.KeyCtrl && ImGui.IsKeyPressed(ImGuiKey.Y, false))
        {
            Redo();
        }
        else if (_tapMode && ImGui.IsKeyPressed(ImGuiKey.Space, false))
        {
            StampSelectedAndAdvance();
        }
        else if (ImGui.IsKeyPressed(ImGuiKey.UpArrow))
        {
            MoveSelection(-1);
        }
        else if (ImGui.IsKeyPressed(ImGuiKey.DownArrow))
        {
            MoveSelection(1);
        }
    }

    #endregion

    #region Load and save

    /// <summary>Shows <paramref name="lrc"/> (a song list's "edit lyrics"), asking first when there are unsaved changes.</summary>
    public void LoadLrcToEditor(Lyrics lrc)
    {
        if (lrc is null) return;
        RunAfterConfirm(() => SetLyrics(lrc));
    }

    /// <summary>
    /// Shows the .lrc of the song at <paramref name="midiFilePath"/> (a song list's "edit lyrics"); new lyrics
    /// titled after the song and saved next to it when it has none.
    /// </summary>
    public void OpenForSong(string midiFilePath)
    {
        if (string.IsNullOrEmpty(midiFilePath)) return;
        var lrcPath = Path.ChangeExtension(midiFilePath, "lrc");
        RunAfterConfirm(() =>
        {
            var lrc = new Lyrics(midiFilePath);
            if (lrc.FilePath is null)
            {
                lrc.FilePath = lrcPath;
                lrc.LrcMetadata["ti"] = Path.GetFileNameWithoutExtension(midiFilePath);
            }

            SetLyrics(lrc);
        });
    }

    /// <summary>A new song loaded its .lrc: follow it, unless the editor has unsaved changes.</summary>
    private void OnSongLyricsLoaded(Lyrics lrc)
    {
        if (_unsaved || lrc is null) return;
        SetLyrics(lrc.Clone());
    }

    private void SetLyrics(Lyrics lrc)
    {
        _lyrics = lrc;
        _lyrics.Sort();
        _unsaved = false;
        _undo.Clear();
        _redo.Clear();
        _selected = null;
        _tapMode = false;
        _lastHighlight = -1;
    }

    /// <summary>Runs <paramref name="action"/> now, or after the user saved or discarded the unsaved changes.</summary>
    private void RunAfterConfirm(Action action)
    {
        if (!_unsaved)
        {
            action();
            return;
        }

        _pendingAction = action;
        _openUnsavedPopup = true;
    }

    private void DrawUnsavedPopup()
    {
        if (_openUnsavedPopup)
        {
            ImGui.OpenPopup(UnsavedPopupId);
            _openUnsavedPopup = false;
        }

        var center = ImGui.GetWindowPos() + ImGui.GetWindowSize() / 2;
        ImGui.SetNextWindowPos(center, ImGuiCond.Appearing, new Vector2(0.5f));
        using var popup = ImRaii.PopupModal(UnsavedPopupId, ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoSavedSettings);
        if (!popup) return;

        ImGui.TextUnformatted(_lyrics.FilePath is { } p
            ? string.Format(Language.lyrics_editor_unsaved_file, Path.GetFileName(p))
            : Language.lyrics_editor_unsaved);
        ImGuiHelpers.ScaledDummy(4);

        var buttonSize = new Vector2(ImGui.GetFrameHeight() * 4, 0);
        if (ImGui.Button($"{Language.common_action_save}##unsavedSave", buttonSize))
        {
            var action = _pendingAction;
            _pendingAction = null;
            ImGui.CloseCurrentPopup();
            Save(action);
        }

        ImGui.SameLine();
        if (ImGui.Button($"{Language.lyrics_editor_discard}##unsavedDiscard", buttonSize))
        {
            var action = _pendingAction;
            _pendingAction = null;
            _unsaved = false;
            ImGui.CloseCurrentPopup();
            action?.Invoke();
        }

        ImGui.SameLine();
        if (ImGui.Button($"{Language.common_action_cancel}##unsavedCancel", buttonSize) || ImGui.IsKeyPressed(ImGuiKey.Escape))
        {
            _pendingAction = null;
            ImGui.CloseCurrentPopup();
        }
    }

    private void OpenFileDialog()
    {
        _fileDialogService.FileDialogManager.OpenFileDialog(
            title: Language.lyrics_editor_open_dialog,
            filters: LrcFileFilter,
            selectionCountMax: 1,
            callback: (result, selectedPaths) =>
            {
                if (!result || selectedPaths.Count == 0 || !File.Exists(selectedPaths[0])) return;
                try
                {
                    SetLyrics(new Lyrics(selectedPaths[0]));
                }
                catch (Exception e)
                {
                    DalamudApi.PluginLog.Error(e, "error when opening lrc file");
                }
            });
    }

    /// <summary>Saves (asking where when the lyrics have no file yet), then runs <paramref name="after"/>.</summary>
    private void Save(Action? after = null)
    {
        if (_lyrics.FilePath is { } path)
        {
            if (SaveLrc(path)) after?.Invoke();
            return;
        }

        _fileDialogService.FileDialogManager.SaveFileDialog(
            Language.lyrics_editor_save_dialog, LrcFileFilter,
            _session.IsLoaded ? _session.Current.DisplayName : "lyrics",
            ".lrc",
            (result, selectedPath) =>
            {
                if (!result) return;
                if (SaveLrc(selectedPath)) after?.Invoke();
            });
    }

    private bool SaveLrc(string filePathToSave)
    {
        try
        {
            File.WriteAllText(filePathToSave, _lyrics.GetLrcExportString(), Encoding.UTF8);
        }
        catch (Exception e)
        {
            DalamudApi.PluginLog.Error(e, $"Could not save {filePathToSave}");
            DalamudApi.ShowNotification(string.Format(Language.lyrics_editor_save_failed, filePathToSave), NotificationType.Error, 5000);
            return false;
        }

        _lyrics.FilePath = filePathToSave;
        _unsaved = false;
        DalamudApi.ShowNotification(string.Format(Language.lyrics_editor_saved, filePathToSave), NotificationType.Success, 5000);
        // every client playing this song reads it again
        _ipcProvider.ReloadLyrics(filePathToSave);
        return true;
    }

    internal Lyrics GetLrcFromPlayback(BardPlayback currentPlayback)
    {
        var newLrc = new Lyrics();
        if (currentPlayback is { IsLoaded: true })
        {
            newLrc.LrcMetadata["ti"] = currentPlayback.DisplayName;
            newLrc.LrcMetadata["length"] = Lyrics.ToLrcTime(currentPlayback.GetDuration<MetricTimeSpan>());
            newLrc.FilePath = Path.ChangeExtension(currentPlayback.FilePath, "lrc");
        }

        return newLrc;
    }

    internal Lyrics GetLrcFromPlaylistSong(PlaylistSong playlistSong)
    {
        var newLrc = new Lyrics();
        if (playlistSong?.Song is null) return newLrc;

        var lrcPath = playlistSong.GetLrcPath();
        if (File.Exists(lrcPath))
            return new Lyrics(lrcPath);

        DalamudApi.PluginLog.Information("file not exist, create new lrc");
        var midiFileService = _database.MidiFileService;
        newLrc.LrcMetadata["ti"] = playlistSong.GetFileName();
        newLrc.LrcMetadata["length"] = Lyrics.ToLrcTime(midiFileService?.LoadMidiFile(playlistSong.GetFilePath())?.GetDurationTimeSpan() ?? TimeSpan.Zero);
        newLrc.FilePath = Path.ChangeExtension(playlistSong.GetFilePath(), "lrc");
        return newLrc;
    }

    #endregion
}
