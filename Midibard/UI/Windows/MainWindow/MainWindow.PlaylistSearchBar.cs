using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text.RegularExpressions;

using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;

using MidiBard.Playlist;
using MidiBard.Resources;

namespace MidiBard;

internal partial class MainWindow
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
            var regexError = Config.SearchUseRegex && RegexError;

            if (regexError)
                ImGui.PushStyleColor(ImGuiCol.FrameBg, Vector4.Lerp(Style.Components.FrameBg, Style.Colors.RedVivid, 0.5f));

            float iconButtonWidth = ImGui.GetFontSize() + ImGui.GetStyle().FramePadding.X * 2;
            float spacing = ImGui.GetStyle().ItemSpacing.X;
            int totalButtons = 2;
            float totalButtonsWidth = iconButtonWidth * totalButtons + spacing * totalButtons;
            float inputWidth = ImGui.GetContentRegionAvail().X - totalButtonsWidth;
            ImGui.SetNextItemWidth(inputWidth);
            if (ImGui.InputTextWithHint("##searchplaylist", Config.SearchUseRegex ? "Enter regex to search" : Language.common_hint_search, ref PlaylistSearchString, 255, ImGuiInputTextFlags.AutoSelectAll))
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
        Vector4? color = Config.SearchUseRegex ? Config.themeColor : null;
        ImGui.SameLine();
        if (ImUi.IconButton(FontAwesomeIcon.StarOfLife, "buttonUseRegex", "Use regex", color))
        {
            Config.SearchUseRegex = !Config.SearchUseRegex;
            RefreshPlaylistSearchResult();
        }
    }

    private void DrawFilterPlayedSongsButton()
    {
        (var filterPlayedSongsIcon, Vector4? filterPlayedSongsIconColor, string filterPlayedSongsTooltip) = Config.SearchFilterPlayedOption switch
        {
            FilterPlayedSongOptions.ShowAll => (FontAwesomeIcon.Music, null, "Show all songs"),
            FilterPlayedSongOptions.ShowPlayed => (FontAwesomeIcon.Check, Config.playedSongColor, "Filter played songs"),
            FilterPlayedSongOptions.ShowUnPlayed => (FontAwesomeIcon.Times, Style.Colors.Red, "Filter unplayed songs"),
            _ => (FontAwesomeIcon.List, (Vector4?)null, "Show all songs")
        };

        ImGui.SameLine();
        if (ImUi.IconButton(filterPlayedSongsIcon, "##btnFilterPlayedSongs", filterPlayedSongsTooltip, filterPlayedSongsIconColor))
        {
            Config.ToggleSearchFilterPlayedOption();
            RefreshPlaylistSearchResult();
        }
    }

    private void RefreshPlaylistSearchResult()
    {
        searchedPlaylistIndexs.Clear();
        _lastRefreshedPlaylistId = _navigator.CurrentPlaylist?.Id ?? -1;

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
            (_navigator.CurrentPlaylist?.Songs ?? [])
            .Select((item, index) => new
            {
                Index = index,
                FileName = item.GetFileName(),
                // the name shown in the list, when a display template is set
                DisplayName = string.IsNullOrWhiteSpace(Config.PlaylistDisplayTemplate) ? null : item.GetDisplayName(Config.PlaylistDisplayTemplate),
                IsFilePlayed = item.IsPlayed,
            })
            .Where((item) =>
            {
                var showPlayedSongsFilterResult = Config.SearchFilterPlayedOption switch
                {
                    FilterPlayedSongOptions.ShowPlayed => item.IsFilePlayed == true,
                    FilterPlayedSongOptions.ShowUnPlayed => item.IsFilePlayed == false,
                    _ => true
                };

                var isRegexSearch = Config.SearchUseRegex && !RegexError && PlaylistSearchRegex != null;
                bool Matches(string text) => isRegexSearch ? PlaylistSearchRegex!.IsMatch(text) : text.ContainsIgnoreCase(PlaylistSearchString);
                var textSearchResult = Matches(item.FileName) || (item.DisplayName != null && Matches(item.DisplayName));

                return showPlayedSongsFilterResult && textSearchResult;
            })
            .Select(item => item.Index)
            .ToList()
        );
    }
}
