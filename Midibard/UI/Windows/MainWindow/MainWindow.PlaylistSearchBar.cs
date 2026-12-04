using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text.RegularExpressions;

using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;

using MidiBard.Resources;
using MidiBard.Playlist;

namespace MidiBard;

public partial class MainWindow
{
    private Regex? PlaylistSearchRegex = null;
    private string PlaylistSearchString = "";
    private readonly List<int> searchedPlaylistIndexs = new();
    private int _lastRefreshedPlaylistId = -1;
    private bool RegexError;
    private string RegexErrorMessage = "";

    private void DrawPlaylistSearchBar()
    {
        using (ImRaii.Disabled(_importHelper.IsRunning))
        {
            var regexError = Plugin.Config.SearchUseRegex && RegexError;

            if (regexError)
                ImGui.PushStyleColor(ImGuiCol.FrameBg, Vector4.Lerp(Style.Components.FrameBg, Style.Colors.RedVivid, 0.5f));

            float iconButtonWidth = ImGui.GetFontSize() + ImGui.GetStyle().FramePadding.X * 2;
            float spacing = ImGui.GetStyle().ItemSpacing.X;
            int totalButtons = 2;
            float totalButtonsWidth = iconButtonWidth * totalButtons + spacing * totalButtons;
            float inputWidth = ImGui.GetContentRegionAvail().X - totalButtonsWidth;
            ImGui.SetNextItemWidth(inputWidth);
            if (ImGui.InputTextWithHint("##searchplaylist", Plugin.Config.SearchUseRegex ? "Enter regex to search" : Language.common_hint_search, ref PlaylistSearchString, 255, ImGuiInputTextFlags.AutoSelectAll))
            {
                RefreshPlaylistSearchResult();
            }

            if (regexError)
            {
                if (ImGui.IsItemFocused())
                {
                    ImGui.SetNextWindowPos(ImGui.GetItemRectMin() + new Vector2(0, ImGui.GetFrameHeightWithSpacing()));
                    if (ImGui.Begin("##TooltipRegexError", ImGuiWindowFlags.Tooltip | ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoInputs | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.AlwaysAutoResize))
                    {
                        ImGui.Text(RegexErrorMessage);
                    }
                    ImGui.End();
                }
                ImGui.PopStyleColor();
            }

            DrawUseRegexButton();
            DrawFilterPlayedSongsButton();
        }
    }

    private void DrawUseRegexButton()
    {
        Vector4? color = Plugin.Config.SearchUseRegex ? Plugin.Config.themeColor : null;
        ImGui.SameLine();
        if (ImGuiUtil.IconButton(FontAwesomeIcon.StarOfLife, "buttonUseRegex", "Use regex", color))
        {
            Plugin.Config.SearchUseRegex = !Plugin.Config.SearchUseRegex;
            RefreshPlaylistSearchResult();
        }
    }

    private void DrawFilterPlayedSongsButton()
    {
        (var filterPlayedSongsIcon, Vector4? filterPlayedSongsIconColor, string filterPlayedSongsTooltip) = Plugin.Config.SearchFilterPlayedOption switch
        {
            FilterPlayedSongOptions.ShowAll => (FontAwesomeIcon.Music, null, "Show all songs"),
            FilterPlayedSongOptions.ShowPlayed => (FontAwesomeIcon.Check, Plugin.Config.playedSongColor, "Filter played songs"),
            FilterPlayedSongOptions.ShowUnPlayed => (FontAwesomeIcon.Times, Style.Colors.Red, "Filter unplayed songs"),
            _ => (FontAwesomeIcon.List, (Vector4?)null, "Show all songs")
        };

        ImGui.SameLine();
        if (ImGuiUtil.IconButton(filterPlayedSongsIcon, "##btnFilterPlayedSongs", filterPlayedSongsTooltip, filterPlayedSongsIconColor))
        {
            Plugin.Config.ToggleSearchFilterPlayedOption();
            RefreshPlaylistSearchResult();
        }
    }

    private void RefreshPlaylistSearchResult()
    {
        searchedPlaylistIndexs.Clear();
        _lastRefreshedPlaylistId = Plugin.PlaylistManager.CurrentPlaylist?.Id ?? -1;

        try
        {
            PlaylistSearchRegex = new Regex(PlaylistSearchString, RegexOptions.Compiled | RegexOptions.IgnoreCase);
            RegexError = false;
        }
        catch (Exception e)
        {
            RegexErrorMessage = e.Message;
            RegexError = true;
        }

        searchedPlaylistIndexs.AddRange(
            (Plugin.PlaylistManager.CurrentPlaylist?.Songs ?? [])
            .Select((item, index) => new { Index = index, FileName = item.GetFileName(), IsFilePlayed = item.IsPlayed })
            .Where((item) =>
            {
                var showPlayedSongsFilterResult = Plugin.Config.SearchFilterPlayedOption switch
                {
                    FilterPlayedSongOptions.ShowPlayed => item.IsFilePlayed == true,
                    FilterPlayedSongOptions.ShowUnPlayed => item.IsFilePlayed == false,
                    _ => true
                };

                var isRegexSearch = Plugin.Config.SearchUseRegex && !RegexError && PlaylistSearchRegex != null;
                var textSearchResult = isRegexSearch ? PlaylistSearchRegex.IsMatch(item.FileName) : item.FileName.ContainsIgnoreCase(PlaylistSearchString);

                return showPlayedSongsFilterResult && textSearchResult;
            })
            .Select(item => item.Index)
            .ToList()
        );
    }
}
