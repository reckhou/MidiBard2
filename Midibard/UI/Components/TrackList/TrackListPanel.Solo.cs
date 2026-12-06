using System;
using System.Linq;
using System.Numerics;

using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

using MidiBard.Control.CharacterControl;
using MidiBard.Resources;

namespace MidiBard;

internal sealed partial class TrackListPanel
{
    private static readonly uint[] ToneColors =
    [
        0xee_6666bb,
        0xee_bbbb66,
        0xee_66bb66,
        0xee_66bbbb,
        0xee_bb6666,
    ];

    private static readonly string[] ToneNames = ["I", "II", "III", "IV", "V"];

    private readonly InstrumentSwitcher _instrumentSwitcher;

    /// <summary>
    /// The tracks this client plays (<see cref="Configuration.TrackStatus"/>): checkbox and name, guitar tone, transpose.
    /// </summary>
    private void DrawSoloTracks(bool inline)
    {
        var trackInfos = _session.Current.TrackInfos;
        using var rows = ImRaii.Child("##SoloTracks", new Vector2(-1, 0), false, inline ? ImGuiWindowFlags.None : ImGuiWindowFlags.HorizontalScrollbar);
        if (!rows) return;

        using var table = ImRaii.Table("##soloTracksTable", 3, ImGuiTableFlags.SizingFixedFit);
        if (!table) return;

        ImGui.TableSetupColumn("track", ImGuiTableColumnFlags.WidthStretch, 1);
        ImGui.TableSetupColumn("tone", ImGuiTableColumnFlags.WidthFixed);
        ImGui.TableSetupColumn("transpose", ImGuiTableColumnFlags.WidthFixed);

        var allEnabled = true;
        for (var i = 0; i < trackInfos.Length; i++)
            allEnabled &= _config.TrackStatus[i].Enabled;

        ImGui.TableNextRow();
        ImGui.TableNextColumn();
        if (DrawAllTracksCheckbox(allEnabled))
        {
            for (var i = 0; i < trackInfos.Length; i++)
                _config.TrackStatus[i].Enabled = !allEnabled;
            SwitchToFirstEnabledTrackInstrument();
        }

        for (var i = 0; i < trackInfos.Length; i++)
            DrawSoloTrack(i);
    }

    private void DrawSoloTrack(int i)
    {
        using var id = ImRaii.PushId(i);
        try
        {
            var status = _config.TrackStatus[i];
            var colors = ImGui.GetStyle().Colors;
            using var color = ImRaii.PushColor(ImGuiCol.Text, colors[(int)(status.Enabled ? ImGuiCol.Text : ImGuiCol.TextDisabled)]);

            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            ImGui.AlignTextToFramePadding();
            var trackName = _session.Current.TrackInfos[i].TrackName;
            if (ImGui.Checkbox($"{i + 1:00} {trackName}", ref _config.TrackStatus[i].Enabled))
                SwitchToFirstEnabledTrackInstrument();
            ImUi.ToolTip(GetTrackDetails(i));

            ImGui.TableNextColumn();
            DrawTonePicker(ref _config.TrackStatus[i].Tone);

            ImGui.TableNextColumn();
            ImGui.SetNextItemWidth(ImGui.GetFrameHeight() * 3.4f);
            ImUi.InputIntWithReset("##TransposeByTrack", ref _config.TrackStatus[i].Transpose, 12, () => 0);
        }
        catch (Exception e)
        {
            DalamudApi.PluginLog.Error(e.ToString());
        }
    }

    /// <summary>
    /// The first row of both lists: checks every track, or unchecks them all when they are all checked.
    /// </summary>
    private static bool DrawAllTracksCheckbox(bool allEnabled)
    {
        var value = allEnabled;
        var clicked = ImGui.Checkbox("##allTracks", ref value);
        ImGui.SameLine();
        ImUi.TextMuted(allEnabled ? Language.tracklist_uncheck_all : Language.tracklist_check_all);
        if (ImGui.IsItemClicked())
            clicked = true;
        return clicked;
    }

    /// <summary>
    /// The guitar tone of a track: the five tones side by side, the selected one filled with its color.
    /// Always shown, whatever the equipped instrument or the track name, so it can be set before switching to a
    /// guitar. Applied with Tone mode = Override by track.
    /// </summary>
    private static void DrawTonePicker(ref int selected)
    {
        using var spacing = ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, new Vector2(2 * ImGuiHelpers.GlobalScale, ImGui.GetStyle().ItemSpacing.Y));
        for (var tone = 0; tone < ToneNames.Length; tone++)
        {
            if (tone != 0) ImGui.SameLine();
            if (DrawToneButton(tone, selected == tone))
                selected = tone;
            ImUi.ToolTip(string.Format(Language.tracklist_guitar_tone_tooltip, ToneNames[tone], Language.perf_tone_mode_override_by_track));
        }
    }

    private static bool DrawToneButton(int tone, bool filled)
    {
        var size = new Vector2(ImGui.GetFrameHeight() * 0.8f, ImGui.GetFrameHeight());
        var toneColor = ToneColors[tone];
        using var color = ImRaii.PushColor(ImGuiCol.Button, toneColor, filled)
            .Push(ImGuiCol.ButtonActive, toneColor)
            .Push(ImGuiCol.ButtonHovered, toneColor);
        using var align = ImRaii.PushStyle(ImGuiStyleVar.ButtonTextAlign, new Vector2(0.6f, 0));
        return ImGui.Button($"{ToneNames[tone]}##toneButton{tone}", size);
    }

    /// <summary>With track names as instruments (bmpTrackNames), equips the instrument of the first enabled track.</summary>
    private void SwitchToFirstEnabledTrackInstrument()
    {
        if (!_config.bmpTrackNames || _session.IsRunning) return;

        var firstEnabledTrack = _session.Current.TrackInfos.FirstOrDefault(trackInfo => trackInfo.IsEnabled(_config.TrackStatus));
        var instrumentId = firstEnabledTrack?.InstrumentIdFromTrackName((ushort)_config.DefaultInstrumentId, _config.ForceDefaultInstrument);
        _instrumentSwitcher.SwitchToAsync(instrumentId ?? 0);
    }
}
