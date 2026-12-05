using System;
using System.Globalization;
using System.Numerics;

using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

using MidiBard.Control.MidiControl;
using MidiBard.Ipc;
using MidiBard.Resources;
using MidiBard.Util;

using Dalamud.Interface.ImGuiNotification;
using System.Linq;

namespace MidiBard;

internal sealed class PerformanceSettingsWidget : Widget
{
    private static CultureInfo? _labelsCulture;
    private static string[]? _toneModeLabels;
    private static string[]? _toneModeToolTips;
    private static string[]? _antiStackNoteLabels;

    private bool _showInstrumentNameReferenceWindow;

    private static void EnsureLabelsValid()
    {
        if (_labelsCulture == Language.Culture) return;
        _labelsCulture = Language.Culture;
        _toneModeToolTips =
        [
            Language.perf_tone_mode_off_tooltip,
            Language.perf_tone_mode_standard_tooltip,
            Language.perf_tone_mode_simple_tooltip,
            Language.perf_tone_mode_override_by_track_tooltip,
            Language.perf_tone_mode_program_electric_guitar_tooltip,
        ];
        _toneModeLabels =
        [
            Language.perf_tone_mode_off,
            Language.perf_tone_mode_standard,
            Language.perf_tone_mode_simple,
            Language.perf_tone_mode_override_by_track,
            Language.perf_tone_mode_program_electric_guitar,
        ];
        _antiStackNoteLabels =
        [
            Language.perf_anti_stack_off,
            Language.perf_anti_stack_keep_first,
            Language.perf_anti_stack_keep_shortest,
            Language.perf_anti_stack_keep_longest,
        ];
    }

    private Configuration Config { get; }
    private IpcProvider IpcProvider { get; }
    private PlaybackSession PlaybackSession { get; }

    public PerformanceSettingsWidget(Configuration config, IpcProvider ipcProvider, PlaybackSession playbackSession)
    {
        Config = config;
        IpcProvider = ipcProvider;
        PlaybackSession = playbackSession;
    }

    public override void Draw()
    {
        EnsureLabelsValid();
        DrawInstrumentNameReferenceWindow();

        var cfg = Config;

        using (ImUi.Card("Instruments", FontAwesomeIcon.Music))
        {
            if (ImGui.Checkbox(Language.setting_perf_auto_switch_instrument_trackname, ref cfg.bmpTrackNames))
                IpcProvider.SyncAllSettings();
            ImUi.ToolTip(Language.setting_perf_auto_switch_instrument_trackname_tooltip);

            ImGui.SameLine();
            if (ImUi.IconButtonStyled(FontAwesomeIcon.InfoCircle, ImUiTone.Info, "BtnInstrumentsNameReference", "Click to show instruments name reference"))
                _showInstrumentNameReferenceWindow ^= true;

            ImGui.Checkbox(Language.setting_perf_auto_switch_instrument_filename, ref cfg.autoSwitchInstrumentBySongName);
            ImUi.ToolTip(Language.setting_perf_auto_switch_instrument_filename_tooltip);

            ImGui.Checkbox(Language.setting_perf_auto_transpose_filename, ref cfg.autoTransposeBySongName);
            ImUi.ToolTip(Language.setting_perf_auto_transpose_filename_tooltip);
        }

        ImGui.Spacing();

        using (ImUi.Card("MIDI Processing", FontAwesomeIcon.FileAudio))
        {
            if (ImGui.Checkbox(Language.setting_perf_auto_align_midi, ref cfg.AlignMidi))
                IpcProvider.SyncAllSettings();
            ImUi.ToolTip(Language.setting_perf_auto_align_midi_tooltip);

            if (cfg.AlignMidi)
            {
                ImGui.Spacing();
                ImGui.Indent(ImGui.GetStyle().IndentSpacing * 2);
                ImGui.SetNextItemWidth(150 * ImGuiHelpers.GlobalScale);
                if (ImGui.InputDouble("Align start offset", ref cfg.AlignMidiStartOffset, 0.1f, 0.1f,
                        $" {cfg.AlignMidiStartOffset:f2} s", ImGuiInputTextFlags.AutoSelectAll))
                {
                    cfg.AlignMidiStartOffset = Math.Clamp(cfg.AlignMidiStartOffset, 0f, 10f);
                    IpcProvider.SyncAllSettings();
                }
                if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
                {
                    cfg.AlignMidiStartOffset = 0;
                    IpcProvider.SyncAllSettings();
                }
                ImUi.ToolTip("New song start offset, right click to reset");
                ImGui.Unindent(ImGui.GetStyle().IndentSpacing * 2);
            }

            if (ImGui.Checkbox(Language.setting_perf_auto_adapt_notes, ref cfg.AdaptNotesOOR))
                IpcProvider.SyncAllSettings();
            ImUi.ToolTip(Language.setting_perf_auto_adapt_notes_tooltip);

            ImGui.Text(Language.setting_perf_anti_note_stack);
            if (ImUi.EnumCombo("##AntiStackNote", ref cfg.AntiStackType, labelsOverride: _antiStackNoteLabels))
                IpcProvider.SyncAllSettings();
        }

        ImGui.Spacing();

        using (ImUi.Card("Playback", FontAwesomeIcon.Play))
        {
            ImGui.Text(Language.setting_perf_tone_mode);
            if (ImUi.EnumCombo("##GuitarToneMode", ref cfg.GuitarToneMode, labelsOverride: _toneModeLabels, toolTips: _toneModeToolTips))
                IpcProvider.SyncAllSettings();
            ImUi.ToolTip(Language.setting_perf_tone_mode_tooltip);

            ImGui.Text(Language.setting_perf_play_speed);
            if (ImGui.InputFloat("##PlaySpeed", ref cfg.PlaySpeed, 0.1f, 0.5f,
                    PlaybackSession.Current?.GetBpmLabel(), ImGuiInputTextFlags.AutoSelectAll))
            {
                cfg.PlaySpeed = cfg.PlaySpeed.Clamp(0.1f, 10f);
                PlaybackSession.Current.SetSpeed(cfg.PlaySpeed);
            }
            if (ImGui.IsItemHovered() && ImGui.IsItemClicked(ImGuiMouseButton.Right))
            {
                cfg.PlaySpeed = 1;
                PlaybackSession.Current.SetSpeed(cfg.PlaySpeed);
            }
            ImUi.ToolTip(Language.setting_perf_play_speed_tooltip);

            ImGui.Text(Language.setting_perf_global_transpose);
            if (ImGui.InputInt("##GlobalTranspose", ref cfg.TransposeGlobal, 12))
            {
                PlaybackSession.SetTransposeGlobal(cfg.TransposeGlobal);
                IpcProvider.GlobalTranspose(cfg.TransposeGlobal);
            }
            if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
            {
                PlaybackSession.SetTransposeGlobal(0);
                IpcProvider.GlobalTranspose(cfg.TransposeGlobal);
            }
            ImUi.ToolTip(Language.setting_perf_transpose_tooltip);

            ImGui.Text(Language.setting_perf_delay_between_songs);
            if (ImGui.InputFloat("##SecondsBetweenTracks", ref cfg.SecondsBetweenTracks, 0.5f, 0.5f,
                    $" {cfg.SecondsBetweenTracks:f2} s", ImGuiInputTextFlags.AutoSelectAll))
            {
                cfg.SecondsBetweenTracks = Math.Max(0, cfg.SecondsBetweenTracks);
                IpcProvider.SyncAllSettings();
            }
            if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
            {
                cfg.SecondsBetweenTracks = 3;
                IpcProvider.SyncAllSettings();
            }
            ImUi.ToolTip(Language.setting_perf_song_delay_tooltip);

            ImGui.Text(Language.setting_perf_default_instrument);
            DrawDefaultInstrumentComboBox();
            ImUi.HelpMarker(Language.setting_perf_default_instrument_tooltip);

            using (ImRaii.Disabled(Config.DefaultInstrumentId == 0))
            {
                if (ImGui.Checkbox(Language.setting_perf_force_default_instrument, ref Config.ForceDefaultInstrument))
                {
                    IpcProvider.SyncAllSettings();
                }
                ImUi.ToolTip(Language.setting_perf_force_default_instrument_tooltip);
            }
        }

        ImGui.Spacing();

        using (ImUi.Card(Language.setting_perf_keyboard_scale, FontAwesomeIcon.Keyboard))
        {
            DrawKeyboardScale();
        }
    }

    // Scale of the in-game performance keyboard addon. Read live from the game, which persists the value itself.
    private static void DrawKeyboardScale()
    {
        ImGui.Text(Language.setting_perf_keyboard_scale);

        var available = Playlib.TryGetKeyboardScale(out var scale);
        using (ImRaii.Disabled(!available))
        {
            ImGui.SetNextItemWidth(150 * ImGuiHelpers.GlobalScale);
            if (ImGui.SliderFloat("##KeyboardScale", ref scale, Playlib.MinKeyboardScale, Playlib.MaxKeyboardScale, "%.2f"))
                Playlib.SetKeyboardScale(scale);
            if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
                Playlib.SetKeyboardScale(Playlib.DefaultKeyboardScale);
            ImUi.ToolTip(available ? Language.setting_perf_keyboard_scale_tooltip : Language.setting_perf_keyboard_scale_unavailable);

            ImGui.SameLine();
            if (ImUi.IconButton(FontAwesomeIcon.Undo, "##ResetKeyboardScale", Language.setting_perf_keyboard_scale_reset))
                Playlib.SetKeyboardScale(Playlib.DefaultKeyboardScale);
        }

        if (!available)
        {
            ImGui.SameLine();
            ImUi.HelpMarker(Language.setting_perf_keyboard_scale_unavailable);
        }
    }

    private void DrawInstrumentNameReferenceWindow()
    {
        if (!_showInstrumentNameReferenceWindow) return;

        ImGui.SetNextWindowSizeConstraints(
            new Vector2(250, 100) * ImGuiHelpers.GlobalScale,
            ImGuiHelpers.MainViewport.Size);

        if (ImGui.Begin("Track Name References For Auto-Switch Instruments", ref _showInstrumentNameReferenceWindow))
        {
            if (ImGui.Button("Copy All##CopyAllReferenceNamesBtn"))
            {
                var result = string.Join(Environment.NewLine,
                    InstrumentHelper.Instruments
                    .Where(instrument => instrument.Row.RowId > 0)
                    .Select(instrument =>
                        $"{instrument.Row.RowId} - {instrument.FFXIVDisplayName}"
                    )
                );
                ImGui.SetClipboardText(result);
                DalamudApi.ShowNotification("Copied to clipboard", NotificationType.Info, 5000);
            }

            ImGui.Spacing();

            if (ImGui.BeginTable("###InstrumentReferenceTable", 3,
                    ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.RowBg))
            {
                ImGui.TableSetupColumn("ID", ImGuiTableColumnFlags.WidthFixed);
                ImGui.TableSetupColumn("##InstrumentImage", ImGuiTableColumnFlags.WidthFixed);
                ImGui.TableSetupColumn("Track Name", ImGuiTableColumnFlags.WidthStretch);
                ImGui.TableHeadersRow();

                foreach (var instrument in InstrumentHelper.Instruments)
                {
                    if (instrument.Row.RowId == 0) continue;
                    ImGui.TableNextColumn();
                    ImGui.Text($"{instrument.Row.RowId}");

                    ImGui.TableNextColumn();
                    DalamudApi.TextureProvider.DrawIcon(instrument.IconId, ImGuiHelpers.ScaledVector2(40, 40));

                    ImGui.TableNextColumn();
                    ImGui.AlignTextToFramePadding();
                    ImUi.TextCopyable(instrument.FFXIVDisplayName);
                    ImUi.ToolTip("Click to copy");
                }
                ImGui.EndTable();
            }
        }
        ImGui.End();
    }

    private void DrawDefaultInstrumentComboBox()
    {
        if (!ImGui.BeginCombo("##DefaultInstrumentCombo",
                InstrumentHelper.InstrumentStrings[Config.DefaultInstrumentId],
                ImGuiComboFlags.HeightLarge))
        {
            return;
        }

        ImGui.GetWindowDrawList().ChannelsSplit(2);
        for (uint i = 0; i < InstrumentHelper.Instruments.Length; i++)
        {
            var instrument = InstrumentHelper.Instruments[i];
            ImGui.GetWindowDrawList().ChannelsSetCurrent(1);
            DalamudApi.TextureProvider.DrawIcon(instrument.IconId, ImGuiHelpers.ScaledVector2(ImGui.GetTextLineHeightWithSpacing()));

            ImGui.SameLine();
            ImGui.GetWindowDrawList().ChannelsSetCurrent(0);
            ImGui.AlignTextToFramePadding();
            if (ImGui.Selectable($"{instrument.InstrumentString}####DefaultInstrument_{i}",
                    Config.DefaultInstrumentId == i, ImGuiSelectableFlags.SpanAllColumns))
            {
                Config.DefaultInstrumentId = i;
                IpcProvider.SyncAllSettings();
            }
        }
        ImGui.GetWindowDrawList().ChannelsMerge();
        ImGui.EndCombo();
    }
}
