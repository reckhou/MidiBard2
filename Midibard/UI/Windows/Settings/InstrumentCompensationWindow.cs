using System.Collections.Generic;

using Dalamud.Bindings.ImGui;
using Dalamud.Interface.ImGuiNotification;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

using MidiBard.Control.MidiControl;
using MidiBard.Ipc;
using MidiBard.Managers;
using MidiBard.Util;

namespace MidiBard;

internal class InstrumentCompensationWindow : ThemedWindow
{
    private Configuration Config { get; }
    private IpcProvider IpcProvider { get; }
    private MidiFileConfigManager MidiFileConfigManager { get; }

    private readonly PlaybackSession _session;
    private readonly EnsembleTiming _timing;

    public InstrumentCompensationWindow(Configuration config, IpcProvider ipcProvider, MidiFileConfigManager midiFileConfigManager, PlaybackSession session, EnsembleTiming timing) : base($"{Plugin.Name} Instrument Delay Compensation###InstrumentCompensationWindow")
    {
        Config = config;
        IpcProvider = ipcProvider;
        MidiFileConfigManager = midiFileConfigManager;
        _session = session;
        _timing = timing;
        Size = ImGuiHelpers.ScaledVector2(400, 500);
        SizeCondition = ImGuiCond.FirstUseEver;
    }

    public override void Draw()
    {
        var filePath = _session.Current?.FilePath;
        var hasCurrentSong = !string.IsNullOrEmpty(filePath);
        var isPerSongActive = _timing.PerSongCompensation != null;
        var defaults = EnsembleTiming.GetCompensationAver();
        var source = isPerSongActive
            ? _timing.PerSongCompensation
            : Config.InstrumentCompensationOverrides;

        // toolbar
        using (ImRaii.Disabled(!hasCurrentSong))
        {
            if (ImGui.Button("Save to song file"))
                SaveToSongFile(filePath!, source, defaults);
        }

        if (!hasCurrentSong)
            ImUi.ToolTip("No song loaded");
        else
            ImUi.ToolTip($"Save to:\n{MidiFileConfigManager.GetMidiConfigFileInfo(filePath).FullName}");

        ImGui.SameLine();

        if (ImGui.Button("Reset to defaults"))
        {
            if (isPerSongActive)
                _timing.ClearPerSongCompensation();
            else
            {
                Config.InstrumentCompensationOverrides.Clear();
                _timing.InvalidateCompensationCache();
                IpcProvider.SyncAllSettings();
            }
        }

        ImUi.ToolTip(isPerSongActive
            ? "Clear per-song override and revert to global values"
            : "Reset global values to defaults");

        if (isPerSongActive)
        {
            ImGui.SameLine();
            using (ImRaii.PushColor(ImGuiCol.Text, Style.Components.ButtonBlueNormal))
                ImGui.Text("[Per-song override active]");
            ImUi.ToolTip("Values loaded from this song's JSON file.\nEdits apply to the per-song override.\nUse 'Save to song file' to persist changes.");
        }

        ImGui.Separator();

        if (ImGui.BeginTable("InstrumentCompensation", 3, ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY))
        {
            ImGui.TableSetupColumn("##InstrumentImage", ImGuiTableColumnFlags.WidthFixed);
            ImGui.TableSetupColumn("Instrument", ImGuiTableColumnFlags.WidthFixed);
            ImGui.TableSetupColumn("Compensation(ms)", ImGuiTableColumnFlags.WidthStretch);
            ImGui.TableHeadersRow();

            foreach (var instrument in InstrumentHelper.Instruments)
            {
                if (instrument.Row.RowId == 0) continue;
                var rowId = (int)instrument.Row.RowId;
                var defaultMs = defaults[rowId];

                ImGui.TableNextColumn();
                DalamudApi.TextureProvider.DrawIcon(instrument.IconId, ImGuiHelpers.ScaledVector2(ImGui.GetFrameHeight()));
                ImGui.TableNextColumn();
                ImGui.AlignTextToFramePadding();
                ImGui.Text(instrument.FFXIVDisplayName);
                ImGui.TableNextColumn();
                ImGui.SetNextItemWidth(-1);

                var rowKey = rowId.ToString();
                var compensationMs = source.TryGetValue(rowKey, out var ms) ? ms : defaultMs;

                if (ImGui.InputInt($"##instrument_{rowId}", ref compensationMs, 1, 1))
                {
                    compensationMs = compensationMs.Clamp(0, 500);
                    if (compensationMs == defaultMs)
                        source.Remove(rowKey); // back to default - remove the override
                    else
                        source[rowKey] = compensationMs;

                    _timing.InvalidateCompensationCache();
                    if (!isPerSongActive)
                        IpcProvider.SyncAllSettings();
                }
            }

            ImGui.EndTable();
        }
    }

    private void SaveToSongFile(string filePath, Dictionary<string, int> source, int[] defaults)
    {
        var config = MidiFileConfigManager.GetMidiConfigFromFile(filePath) ?? new MidiFileConfig();
        var dict = new Dictionary<string, int>();

        foreach (var instrument in InstrumentHelper.Instruments)
        {
            if (instrument.Row.RowId == 0) continue;
            var rowId = (int)instrument.Row.RowId;
            var rowKey = rowId.ToString();
            var effectiveMs = source.TryGetValue(rowKey, out var ms) ? ms : defaults[rowId];
            if (effectiveMs != defaults[rowId])
                dict[rowKey] = effectiveMs; // only persist non-default values
        }

        config.InstrumentCompensation = dict.Count > 0 ? dict : null;
        MidiFileConfigManager.Save(config, filePath);
        DalamudApi.ShowNotification(dict.Count > 0 ? $"Compensation saved ({dict.Count} override(s))." : "Compensation cleared from song file.", NotificationType.Success, 5000);
    }
}
