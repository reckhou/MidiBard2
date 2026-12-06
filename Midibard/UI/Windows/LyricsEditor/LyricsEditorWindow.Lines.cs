using System;
using System.Linq;
using System.Numerics;
using System.Text;

using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

using Melanchall.DryWetMidi.Interaction;

using MidiBard.Managers;
using MidiBard.Util.Lyrics;

using MidiBard.Resources;

namespace MidiBard;

internal partial class LyricsEditorWindow
{
    private const int ChatMaxBytes = 500;
    private const string PastePopupId = "###lyricsPaste";
    private const string ShiftPopupId = "###lyricsShift";

    /// <summary>The selected line: target of tap mode, Shift from here, Paste and the arrow keys.</summary>
    private LyricEntry? _selected;
    private bool _tapMode;
    private bool _follow = true;
    private int _lastHighlight = -1;
    private bool _scrollToHighlight;
    private bool _scrollToSelected;

    private string _pasteText = "";
    private string _performerSearch = "";
    private int _shiftMs = 100;
    private bool _shiftFromSelected;

    #region Tools

    private void DrawLineTools()
    {
        using var spacing = ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, ImGuiHelpers.ScaledVector2(4, 4));
        var loaded = EditingLoadedSong;

        if (ImUi.IconButton(FontAwesomeIcon.Plus, "##lrcAddLine", loaded ? Language.lyrics_editor_add_line_at_time : Language.lyrics_editor_add_line_after))
            AddLine();

        ImGui.SameLine();
        if (ImUi.IconButton(FontAwesomeIcon.Paste, "##lrcPaste", Language.lyrics_editor_paste_tooltip))
        {
            _pasteText = ImGui.GetClipboardText() ?? "";
            ImGui.OpenPopup(PastePopupId);
        }

        ImGui.SameLine();
        using (ImRaii.Disabled(Lines.Count == 0))
        {
            if (ImUi.IconButton(FontAwesomeIcon.ArrowsAltH, "##lrcShift", Language.lyrics_editor_shift_tooltip))
            {
                _shiftFromSelected = _selected != null;
                ImGui.OpenPopup(ShiftPopupId);
            }
        }

        ImGui.SameLine();
        using (ImRaii.Disabled(!loaded))
        {
            Vector4? tapColor = _tapMode ? _config.themeColor : null;
            if (ImUi.IconButton(FontAwesomeIcon.HandPointer, "##lrcTap",
                    loaded ? Language.lyrics_editor_tap_tooltip : Language.lyrics_editor_tap_needs_loaded,
                    tapColor))
            {
                _tapMode = !_tapMode;
                if (_tapMode && _selected is null && Lines.Count > 0) _selected = Lines[0];
                _scrollToSelected = true;
            }
        }

        ImGui.SameLine();
        using (ImRaii.Disabled(!loaded))
            ImGui.Checkbox($"{Language.lyrics_editor_follow}##lrcFollow", ref _follow);
        ImUi.ToolTip(Language.lyrics_editor_follow_tooltip);

        ImGui.SameLine();
        ImUi.HelpMarker(Language.lyrics_editor_help);

        DrawPastePopup();
        DrawShiftPopup();

        if (_tapMode)
            DrawTapBanner();
    }

    private void DrawTapBanner()
    {
        var index = _selected is null ? -1 : Lines.IndexOf(_selected);
        var text = index < 0
            ? Language.lyrics_editor_tap_select_start
            : string.Format(Language.lyrics_editor_tap_next, index + 1, LyricLine.Split(_selected!.Text).Lyric);

        using (ImRaii.PushColor(ImGuiCol.ChildBg, _config.themeColor with { W = 0.25f }))
        using (var child = ImRaii.Child("##tapBanner", new Vector2(-1, ImGui.GetFrameHeightWithSpacing() + ImGui.GetStyle().WindowPadding.Y), false, ImGuiWindowFlags.NoScrollbar))
        {
            if (child)
            {
                ImGui.AlignTextToFramePadding();
                ImGui.TextUnformatted(text);
                ImGui.SameLine(Math.Max(ImGui.GetCursorPosX(), ImGui.GetWindowContentRegionMax().X - ImGui.GetFrameHeight() * 4));
                using (ImRaii.Disabled(index < 0 || !_session.IsRunning))
                {
                    if (ImGui.Button($"{Language.lyrics_editor_stamp}##tapStamp", new Vector2(-1, 0)))
                        StampSelectedAndAdvance();
                }
            }
        }
    }

    private void DrawPastePopup()
    {
        ImGui.SetNextWindowSize(ImGuiHelpers.ScaledVector2(460, 0), ImGuiCond.Appearing);
        using var popup = ImRaii.Popup(PastePopupId);
        if (!popup) return;

        ImGui.TextUnformatted(Language.lyrics_editor_paste_help);
        ImGui.InputTextMultiline("##pasteText", ref _pasteText, 20000, new Vector2(-1, ImGui.GetTextLineHeight() * 12));

        var newLines = _pasteText.Replace("\r", "").Split('\n')
            .Select(l => l.Trim())
            .Where(l => l.Length > 0)
            .ToList();

        using (ImRaii.Disabled(newLines.Count == 0))
        {
            var label = _selected != null ? Language.lyrics_editor_paste_add_after : Language.lyrics_editor_paste_add_end;
            if (ImGui.Button($"{string.Format(label, newLines.Count)}##pasteAdd"))
            {
                Mutate(() =>
                {
                    var at = _selected != null ? Lines.IndexOf(_selected) + 1 : Lines.Count;
                    var time = at > 0 ? Lines[at - 1].TimeStamp : TimeSpan.Zero;
                    var entries = newLines.Select(text => new LyricEntry { TimeStamp = time, Text = text }).ToList();
                    Lines.InsertRange(at, entries);
                    _selected = entries[0];
                });
                // the lines have no time yet: tap them in while the song plays
                _tapMode = EditingLoadedSong;
                _scrollToSelected = true;
                ImGui.CloseCurrentPopup();
            }
        }

        ImGui.SameLine();
        if (ImGui.Button($"{Language.common_action_cancel}##pasteCancel"))
            ImGui.CloseCurrentPopup();
    }

    private void DrawShiftPopup()
    {
        using var popup = ImRaii.Popup(ShiftPopupId);
        if (!popup) return;

        ImGui.SetNextItemWidth(ImGui.GetFrameHeight() * 6);
        ImGui.InputInt("ms", ref _shiftMs, 10, 100);
        ImUi.ToolTip(Language.lyrics_editor_shift_ms_tooltip);

        if (ImGui.RadioButton($"{Language.lyrics_editor_shift_all}##shiftAll", !_shiftFromSelected)) _shiftFromSelected = false;
        using (ImRaii.Disabled(_selected is null))
        {
            if (ImGui.RadioButton($"{Language.lyrics_editor_shift_from_selected}##shiftFrom", _shiftFromSelected)) _shiftFromSelected = true;
        }

        if (ImGui.Button($"{Language.lyrics_editor_shift}##shiftApply") && _shiftMs != 0)
        {
            var from = _shiftFromSelected && _selected != null ? Lines.IndexOf(_selected) : 0;
            var delta = TimeSpan.FromMilliseconds(_shiftMs);
            Mutate(() =>
            {
                for (var i = Math.Max(0, from); i < Lines.Count; i++)
                    Lines[i].TimeStamp = Max(TimeSpan.Zero, Lines[i].TimeStamp + delta);
            }, sort: true);
            ImGui.CloseCurrentPopup();
        }

        ImGui.SameLine();
        if (ImGui.Button($"{Language.common_action_cancel}##shiftCancel"))
            ImGui.CloseCurrentPopup();
    }

    #endregion

    #region Lines

    private void DrawLines()
    {
        if (Lines.Count == 0)
        {
            ImGuiHelpers.ScaledDummy(8);
            ImUi.TextMuted(Language.lyrics_editor_no_lines);
            return;
        }

        var loaded = EditingLoadedSong;
        var highlight = loaded ? _lyricsPlayer.FindLrcIdx(_lyrics) : -1;
        if (highlight != _lastHighlight)
        {
            _lastHighlight = highlight;
            _scrollToHighlight = _follow && highlight >= 0 && !ImGui.IsAnyItemActive();
        }

        Action? deferred = null;
        var chatCommand = _config.LyricsChatTarget.ToChatCommand();
        var mono = UiBuilder.MonoFont;

        const ImGuiTableFlags flags = ImGuiTableFlags.ScrollY | ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerV
                                      | ImGuiTableFlags.Resizable | ImGuiTableFlags.SizingFixedFit;
        using var cellPadding = ImRaii.PushStyle(ImGuiStyleVar.CellPadding, ImGuiHelpers.ScaledVector2(4, 2));
        using var table = ImRaii.Table("##lrcLines", 5, flags, new Vector2(-1, -1));
        if (!table) return;

        var iconWidth = ImGui.GetFrameHeight();
        var spacingX = ImGui.GetStyle().ItemSpacing.X;
        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableSetupColumn("#", ImGuiTableColumnFlags.WidthFixed | ImGuiTableColumnFlags.NoResize);
        ImGui.TableSetupColumn(Language.lyrics_editor_col_time, ImGuiTableColumnFlags.WidthFixed | ImGuiTableColumnFlags.NoResize);
        ImGui.TableSetupColumn(Language.lyrics_editor_col_performer, ImGuiTableColumnFlags.WidthFixed, ImGuiHelpers.GlobalScale * 120);
        ImGui.TableSetupColumn(Language.lyrics_editor_col_lyric, ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableSetupColumn("##actions", ImGuiTableColumnFlags.WidthFixed | ImGuiTableColumnFlags.NoResize, iconWidth * 4 + spacingX * 3);
        ImGui.TableHeadersRow();

        for (var i = 0; i < Lines.Count; i++)
        {
            var entry = Lines[i];
            using var id = ImRaii.PushId(i);
            ImGui.TableNextRow();

            var isSelected = ReferenceEquals(entry, _selected);
            if (i == highlight)
                ImGui.TableSetBgColor(ImGuiTableBgTarget.RowBg1, ImGui.GetColorU32(_config.themeColor with { W = 0.35f }));

            if ((_scrollToHighlight && i == highlight) || (_scrollToSelected && isSelected))
            {
                ImGui.SetScrollHereY(0.35f);
                _scrollToHighlight = false;
                _scrollToSelected = false;
            }

            // # : select
            ImGui.TableNextColumn();
            using (ImRaii.PushFont(mono))
            {
                if (ImGui.Selectable($"{i + 1:000}", isSelected, ImGuiSelectableFlags.None, new Vector2(0, ImGui.GetFrameHeight())))
                    _selected = isSelected ? null : entry;
            }
            ImUi.ToolTip(_tapMode ? Language.lyrics_editor_select_tap : Language.lyrics_editor_select_tooltip);

            // time
            ImGui.TableNextColumn();
            DrawTimeCell(entry, ref deferred);

            // performer and lyric
            var (performers, lyric) = LyricLine.Split(entry.Text);
            var performerText = string.Join(", ", performers);

            ImGui.TableNextColumn();
            ImGui.SetNextItemWidth(-iconWidth - spacingX);
            TrackTextEdit(ImGui.InputTextWithHint("##performer", Language.lyrics_editor_performer_hint, ref performerText, 200),
                () => entry.Text = LyricLine.Join(performerText, lyric));
            // built only when hovered: the argument would be evaluated every frame for every row
            if (ImGui.IsItemHovered())
            {
                ImUi.ToolTip(performers.Length == 0
                    ? Language.lyrics_editor_performer_empty
                    : string.Format(Language.lyrics_editor_performer_posted_by, string.Join(", ", performers)) + LinkedMembersNote(performers));
            }
            ImGui.SameLine();
            DrawPerformerPicker(entry, performers, lyric);

            ImGui.TableNextColumn();
            var message = $"{chatCommand}{LyricsPlayer.FormatLyric(lyric)}";
            var bytes = Encoding.UTF8.GetByteCount(message);
            var tooLong = bytes > ChatMaxBytes;
            ImGui.SetNextItemWidth(-1);
            using (ImRaii.PushColor(ImGuiCol.Text, Style.Colors.Red, tooLong))
            {
                TrackTextEdit(ImGui.InputText("##lyric", ref lyric, 1000),
                    () => entry.Text = LyricLine.Join(performerText, lyric));
            }
            if (ImGui.IsItemHovered() && !ImGui.IsItemActive())
                ImUi.ToolTip((tooLong ? Language.lyrics_editor_too_long + "\n" : "")
                             + string.Format(Language.lyrics_editor_posted_as, message, bytes, ChatMaxBytes));

            // actions
            ImGui.TableNextColumn();
            DrawLineActions(i, entry, loaded, ref deferred);
        }

        deferred?.Invoke();
    }

    private void DrawTimeCell(LyricEntry entry, ref Action? deferred)
    {
        var step = TimeSpan.FromMilliseconds(ImGui.GetIO().KeyShift ? 500 : 50);
        using var spacing = ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, ImGuiHelpers.ScaledVector2(2, 2));

        if (ImUi.IconButton(FontAwesomeIcon.CaretLeft, "##earlier", Language.lyrics_editor_earlier))
            deferred = () => Mutate(() => entry.TimeStamp = Max(TimeSpan.Zero, entry.TimeStamp - step), sort: true);

        ImGui.SameLine();
        using (ImRaii.PushFont(UiBuilder.MonoFont))
        {
            var timeText = Lyrics.ToLrcTime(entry.TimeStamp);
            ImGui.SetNextItemWidth(ImGui.CalcTextSize("000:00.00").X + ImGui.GetStyle().FramePadding.X * 2);
            var edited = ImGui.InputText("##time", ref timeText, 12, ImGuiInputTextFlags.AutoSelectAll | ImGuiInputTextFlags.CharsNoBlank);
            TrackTextEdit(edited && Lyrics.TryParseLrcTime(timeText, out _), () =>
            {
                if (Lyrics.TryParseLrcTime(timeText, out var parsed))
                    entry.TimeStamp = parsed;
            }, sort: true);
        }
        ImUi.ToolTip("mm:ss.ff");

        ImGui.SameLine();
        if (ImUi.IconButton(FontAwesomeIcon.CaretRight, "##later", Language.lyrics_editor_later))
            deferred = () => Mutate(() => entry.TimeStamp += step, sort: true);
    }

    private void DrawLineActions(int index, LyricEntry entry, bool loaded, ref Action? deferred)
    {
        using var spacing = ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, ImGuiHelpers.ScaledVector2(4, 2));

        using (ImRaii.Disabled(!loaded))
        {
            if (ImUi.IconButton(FontAwesomeIcon.Play, "##jump", loaded ? Language.lyrics_editor_jump : Language.lyrics_editor_only_loaded))
                JumpTo(entry);

            ImGui.SameLine();
            if (ImUi.IconButton(FontAwesomeIcon.Stopwatch, "##stamp", loaded ? Language.lyrics_editor_stamp_tooltip : Language.lyrics_editor_only_loaded))
                deferred = () => Stamp(entry);
        }

        ImGui.SameLine();
        if (ImUi.IconButton(FontAwesomeIcon.Plus, "##insert", Language.lyrics_editor_insert))
        {
            deferred = () => Mutate(() =>
            {
                var line = new LyricEntry { TimeStamp = entry.TimeStamp };
                Lines.Insert(index + 1, line);
                _selected = line;
            });
        }

        ImGui.SameLine();
        if (ImUi.IconButton(FontAwesomeIcon.TrashAlt, "##delete", Language.lyrics_editor_delete))
        {
            deferred = () => Mutate(() =>
            {
                if (ReferenceEquals(_selected, entry))
                    _selected = index + 1 < Lines.Count ? Lines[index + 1] : null;
                Lines.Remove(entry);
            });
        }
    }

    /// <summary>A picker with the party members, next to the performer field.</summary>
    private void DrawPerformerPicker(LyricEntry entry, string[] performers, string lyric)
    {
        if (ImUi.IconButton(FontAwesomeIcon.Users, "##pickPerformer", Language.lyrics_editor_pick_performers))
            ImGui.OpenPopup("##performerPicker");

        using var popup = ImRaii.Popup("##performerPicker");
        if (!popup) return;

        if (ImGui.IsWindowAppearing())
        {
            _performerSearch = "";
            ImGui.SetKeyboardFocusHere();
        }
        ImGui.SetNextItemWidth(ImGuiHelpers.GlobalScale * 200);
        var enter = ImGui.InputTextWithHint("##performerSearch", Language.lyrics_editor_performer_search, ref _performerSearch, 64, ImGuiInputTextFlags.EnterReturnsTrue);
        if (enter) ImGui.SetKeyboardFocusHere(-1); // keep typing after Enter

        if (ImGui.Selectable($"{Language.lyrics_editor_performer_leader}##performerLeader", performers.Length == 0))
            Mutate(() => entry.Text = LyricLine.Join("", lyric));

        // the same characters as the ensemble track assignment: the party, then the configured characters
        var candidates = PerformerCandidates.Get(_config, includeConfigured: true);
        var self = DalamudApi.PlayerState.CharacterName;
        if (!string.IsNullOrEmpty(self) && !candidates.Any(c => c.Name == self))
            candidates.Insert(0, new PerformerCandidate(0, self, "", true));

        var search = _performerSearch.Trim();
        var shown = candidates
            .Where(c => search.Length == 0 || c.DisplayName.Contains(search, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(c => c.InParty)
            .ToList();

        var inParty = true;
        ImGui.Separator();
        using var list = ImRaii.Child("##performerList", new Vector2(ImGuiHelpers.GlobalScale * 200,
            Math.Min(shown.Count + 1, 10) * ImGui.GetTextLineHeightWithSpacing()), false);
        for (var n = 0; n < shown.Count; n++)
        {
            var candidate = shown[n];
            if (inParty && !candidate.InParty)
            {
                inParty = false;
                ImGui.Separator();
                ImUi.TextMuted(Language.lyrics_editor_other_characters);
            }

            var named = LyricLine.NamesCharacter(performers, candidate.Name);
            using var color = ImRaii.PushColor(ImGuiCol.Text, ImGui.GetStyle().Colors[(int)ImGuiCol.TextDisabled], !candidate.InParty && !named);
            var clicked = ImGui.Selectable($"{candidate.DisplayName}##{candidate.Cid}_{candidate.Name}", named, ImGuiSelectableFlags.DontClosePopups);
            if (!clicked && !(enter && n == 0))
                continue;

            var updated = named
                ? performers.Where(p => !LyricLine.NamesCharacter(p, candidate.Name))
                : performers.Append(candidate.Name);
            var text = LyricLine.Join(string.Join(",", updated), lyric);
            Mutate(() => entry.Text = text);
            performers = LyricLine.Split(text).Performers;
        }

        if (shown.Count == 0)
            ImUi.TextMuted(candidates.Count == 0 ? Language.lyrics_editor_no_characters : Language.lyrics_editor_no_match);
    }

    #endregion

    /// <summary>For the performers that are configured ensemble members with linked members: who posts when they are absent.</summary>
    private string LinkedMembersNote(string[] performers)
    {
        var sb = new StringBuilder();
        foreach (var performer in performers)
        {
            var member = LyricLine.FindMember(performer, _config.EnsembleMemberConfigs);
            var linked = member?.LinkedEnsembleMembers?.Where(l => !string.IsNullOrWhiteSpace(l.Name)).Select(l => l.Name).ToList();
            if (member is null || linked is null || linked.Count == 0) continue;
            sb.Append('\n').Append(string.Format(Language.lyrics_editor_performer_linked, member.Name, string.Join(", ", linked)));
        }

        return sb.ToString();
    }

    #region Playback

    private TimeSpan? LyricsTimeNow() => _lyricsPlayer.GetLyricsTime(_lyrics.GetOffset());

    private void JumpTo(LyricEntry entry)
    {
        try
        {
            var time = _lyricsPlayer.ToPlaybackTime(entry.TimeStamp, _lyrics.GetOffset());
            _session.Current.MoveToTime(new MetricTimeSpan(time));
            _selected = entry;
        }
        catch (Exception e)
        {
            DalamudApi.PluginLog.Error(e, "error moving playback time");
        }
    }

    /// <summary>
    /// Sets the line's time to the playback time. The lines after it that are earlier move to the same time, so the
    /// order stays as written (pasted lines all start at the same time).
    /// </summary>
    private void Stamp(LyricEntry entry)
    {
        if (LyricsTimeNow() is not { } now) return;
        now = Max(TimeSpan.Zero, now);
        Mutate(() =>
        {
            var index = Lines.IndexOf(entry);
            entry.TimeStamp = now;
            for (var i = index + 1; i < Lines.Count; i++)
                if (Lines[i].TimeStamp < now) Lines[i].TimeStamp = now;
        }, sort: true);
    }

    private void StampSelectedAndAdvance()
    {
        if (_selected is null || !EditingLoadedSong || !_session.IsRunning) return;
        var entry = _selected;
        Stamp(entry);
        var index = Lines.IndexOf(entry);
        _selected = index + 1 < Lines.Count ? Lines[index + 1] : null;
        if (_selected is null) _tapMode = false;
        _scrollToSelected = true;
    }

    private void AddLine()
    {
        Mutate(() =>
        {
            LyricEntry line;
            if (EditingLoadedSong && LyricsTimeNow() is { } now)
            {
                line = new LyricEntry { TimeStamp = Max(TimeSpan.Zero, now) };
                Lines.Insert(_lyrics.CountLinesAt(line.TimeStamp), line);
            }
            else
            {
                var at = _selected != null ? Lines.IndexOf(_selected) + 1 : Lines.Count;
                line = new LyricEntry { TimeStamp = at > 0 ? Lines[at - 1].TimeStamp : TimeSpan.Zero };
                Lines.Insert(at, line);
            }

            _selected = line;
        });
        _scrollToSelected = true;
    }

    private void MoveSelection(int delta)
    {
        if (Lines.Count == 0) return;
        var index = _selected is null ? (delta > 0 ? -1 : Lines.Count) : Lines.IndexOf(_selected);
        _selected = Lines[Math.Clamp(index + delta, 0, Lines.Count - 1)];
        _scrollToSelected = true;
    }

    private static TimeSpan Max(TimeSpan a, TimeSpan b) => a > b ? a : b;

    #endregion
}
