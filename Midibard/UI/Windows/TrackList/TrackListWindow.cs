using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;

using MidiBard.Resources;

namespace MidiBard;

/// <summary>
/// The party leader's ensemble track list (toolbar and assignment) in its own window.
/// While it is open, the main window's Tracks and Ensemble tabs point to it.
/// </summary>
internal sealed class TrackListWindow : ThemedWindow
{
    private readonly TrackListPanel _trackList;

    // "###EnsembleWindow" keeps the position and size saved when this was the Ensemble window
    public TrackListWindow(TrackListPanel trackList) : base($"{Language.tracklist_window_title}###EnsembleWindow")
    {
        _trackList = trackList;

        Size = ImGuiHelpers.ScaledVector2(400, 300);
        SizeCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = ImGuiHelpers.ScaledVector2(300, 200),
        };
    }

    public override void Draw()
    {
        if (TrackListPanel.Mode != TrackListMode.Ensemble)
        {
            ImUi.TextMuted(TrackListPanel.SoloInParty && TrackListPanel.CanAssignEnsemble
                ? Language.tracklist_solo_in_main_window
                : Language.tracklist_leader_only);
            return;
        }

        using (ImRaii.Group())
            _trackList.DrawToolbar();
        ImGui.Separator();
        _trackList.DrawRows(inline: false);
    }
}
