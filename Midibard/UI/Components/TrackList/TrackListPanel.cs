using System.Numerics;

using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

using MidiBard.Control.CharacterControl;
using MidiBard.Control.MidiControl;
using MidiBard.Extensions.Dalamud.Party;
using MidiBard.Ipc;
using MidiBard.Managers;
using MidiBard.Resources;

namespace MidiBard;

/// <summary>What the track list edits.</summary>
internal enum TrackListMode
{
    /// <summary>The tracks this client plays: <see cref="Configuration.TrackStatus"/>.</summary>
    Solo,

    /// <summary>The party leader's assignment of tracks to performers: the song's <see cref="MidiFileConfig"/>.</summary>
    Ensemble,
}

/// <summary>
/// The track selector: the tracks of the loaded song, in one list (it replaces the main window's Track Selection
/// and the Ensemble panel). Solo players check the tracks they play; the party leader assigns the tracks to the
/// performers, under the ensemble toolbar. Drawn in the main window, or for the ensemble in
/// <see cref="TrackListWindow"/>. Track details are in the tooltip of each track name.
/// </summary>
internal sealed partial class TrackListPanel
{
    private readonly Configuration _config;
    private readonly PlaybackSession _session;
    private readonly WindowManager _windows;

    public TrackListPanel(
        Configuration config,
        PlaybackSession session,
        WindowManager windows,
        InstrumentSwitcher instrumentSwitcher,
        IpcProvider ipcProvider,
        MidiFileConfigManager midiFileConfigManager,
        EnsembleManager ensembleManager,
        EnsembleController ensemble,
        Control.SongFlow.SongFlowCoordinator songFlow)
    {
        _config = config;
        _session = session;
        _windows = windows;
        _instrumentSwitcher = instrumentSwitcher;
        _ipcProvider = ipcProvider;
        _midiFileConfigManager = midiFileConfigManager;
        _ensembleManager = ensembleManager;
        _ensemble = ensemble;
        _songFlow = songFlow;
    }

    /// <summary>Ensemble assignment is the party leader's job; everyone else picks the tracks they play.</summary>
    public static bool CanAssignEnsemble => DalamudApi.PartyList.IsPartyLeader();

    /// <summary>
    /// The party leader picked the solo list: they play alone while in a party. Session only, so the
    /// ensemble list is back the next time the plugin loads.
    /// </summary>
    public static bool SoloInParty { get; set; }

    /// <summary>Ensemble for the party leader (unless they picked <see cref="SoloInParty"/>), Solo for everyone else.</summary>
    public static TrackListMode Mode => CanAssignEnsemble && !SoloInParty ? TrackListMode.Ensemble : TrackListMode.Solo;

    /// <summary>True when there is something to list (a song is loaded).</summary>
    public bool HasContent => _session.IsLoaded && (_session.Current?.TrackInfos?.Length ?? 0) > 0;

    /// <summary>
    /// The buttons that go on the list's header line: the ensemble toolbar for the party leader, nothing in solo.
    /// Drawn on the current line.
    /// </summary>
    public void DrawToolbar()
    {
        if (Mode != TrackListMode.Ensemble) return;

        using var spacing = ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, ImGuiHelpers.ScaledVector2(4, 4));
        DrawEnsembleToolbar();
    }

    /// <summary>
    /// The rows: the song's ensemble assignment (party leader) or the tracks this client plays. They fill the rest
    /// of the current window or child.
    /// </summary>
    /// <param name="inline">Smaller controls, for the main window.</param>
    public void DrawRows(bool inline)
    {
        using var id = ImRaii.PushId(inline ? "TrackListInline" : "TrackListWindow");

        if (Mode == TrackListMode.Ensemble)
        {
            DrawEnsembleTracks(inline);
            return;
        }

        if (!HasContent)
        {
            // same placeholder as the ensemble rows
            ImGui.Button(Language.ensemble_label_select_song, new Vector2(-1, ImGui.GetFrameHeight()));
            return;
        }

        DrawSoloTracks(inline);
    }

    /// <summary>The details of a track, for the tooltip of its name.</summary>
    private string GetTrackDetails(int trackIndex)
    {
        var infos = _session.Current?.TrackInfos;
        return infos != null && trackIndex >= 0 && trackIndex < infos.Length ? infos[trackIndex].ToLongString() : string.Empty;
    }
}
