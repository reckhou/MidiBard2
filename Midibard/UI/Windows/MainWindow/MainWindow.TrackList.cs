using System;
using System.Numerics;

using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

using MidiBard.Resources;

namespace MidiBard;

internal partial class MainWindow
{
    private enum PanelView
    {
        Tracks,
        Settings,
    }

    private PanelView _panelView = PanelView.Tracks;

    /// <summary>
    /// The area under the player: the track selector or the music controls (picked with the Tracks / Settings
    /// buttons of the play row), filling the rest of the window. For the party leader the track
    /// selector has a header line: the ensemble toolbar and the pop-out of the ensemble list.
    /// </summary>
    private void DrawPanel()
    {
        var ensembleInWindow = TrackListPanel.Mode == TrackListMode.Ensemble && Windows.IsOpen<TrackListWindow>();

        ImGui.Separator();
        if (_panelView == PanelView.Tracks && TrackListPanel.Mode == TrackListMode.Ensemble)
        {
            DrawEnsembleHeader(ensembleInWindow);
            ImGui.Separator();
        }

        using var child = ImRaii.Child("##mainPanelContent", new Vector2(-1, 0));
        if (!child) return;

        if (_panelView == PanelView.Settings)
        {
            DrawMusicControlPanel();
        }
        else if (ensembleInWindow)
        {
            ImUi.TextMuted(Language.tracklist_open_in_window);
            if (ImGui.Button($"{Language.tracklist_show_here}##trackListShowHere"))
                Windows.Get<TrackListWindow>().IsOpen = false;
        }
        else
        {
            _trackList.DrawRows(inline: true);
        }
    }

    /// <summary>The Tracks / Settings buttons, at the end of the play row (spacing pushed by the caller).</summary>
    private void DrawPanelViewButtons()
    {
        ImGui.SameLine();
        DrawTracksButton();
        ImGui.SameLine();
        DrawPanelViewButton(PanelView.Settings, FontAwesomeIcon.SlidersH, Language.main_music_controls);
    }

    /// <summary>The party leader's line above the tracks: the ensemble toolbar, and the pop-out on the right.</summary>
    private void DrawEnsembleHeader(bool ensembleInWindow)
    {
        var size = Style.Dimensions.ButtonLarge;
        using var spacing = ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, ImGuiHelpers.ScaledVector2(4, 4));

        if (!ensembleInWindow)
        {
            _trackList.DrawToolbar();
            ImGui.SameLine();
        }

        // the pop-out goes on the right; on the next line when the toolbar leaves no room
        var x = ImGui.GetWindowContentRegionMax().X - size.X;
        if (x < ImGui.GetCursorPosX())
            ImGui.NewLine();
        ImGui.SetCursorPosX(Math.Max(x, ImGui.GetCursorPosX()));

        Vector4? color = ensembleInWindow ? Config.themeColor : null;
        if (ImUi.IconButton(FontAwesomeIcon.ExternalLinkAlt, "##panelPopOut", Language.tracklist_popout_tooltip, color, size: size))
            Windows.Toggle<TrackListWindow>();
    }

    /// <summary>
    /// The Tracks button. For the party leader it is also the Ensemble / Solo toggle: a click while the
    /// tracks are shown switches between the ensemble assignment and the solo list (playing alone in a party).
    /// </summary>
    private void DrawTracksButton()
    {
        if (!TrackListPanel.CanAssignEnsemble)
        {
            DrawPanelViewButton(PanelView.Tracks, FontAwesomeIcon.Tasks, Language.main_tracks);
            return;
        }

        var ensemble = TrackListPanel.Mode == TrackListMode.Ensemble;
        var active = _panelView == PanelView.Tracks;
        var icon = ensemble ? FontAwesomeIcon.Users : FontAwesomeIcon.Tasks;
        var tooltip = (ensemble ? Language.tracklist_mode_ensemble : Language.tracklist_mode_solo)
            + (active ? "\n" + (ensemble ? Language.tracklist_switch_to_solo : Language.tracklist_switch_to_ensemble) : "");
        Vector4? color = active ? Config.themeColor : null;
        if (!ImUi.IconButton(icon, "##panelViewTracks", tooltip, color, size: Style.Dimensions.ButtonLarge))
            return;

        if (active)
            TrackListPanel.SoloInParty = !TrackListPanel.SoloInParty;
        else
            _panelView = PanelView.Tracks;
    }

    private void DrawPanelViewButton(PanelView view, FontAwesomeIcon icon, string tooltip)
    {
        Vector4? color = _panelView == view ? Config.themeColor : null;
        if (ImUi.IconButton(icon, $"##panelView{view}", tooltip, color, size: Style.Dimensions.ButtonLarge))
            _panelView = view;
    }
}
