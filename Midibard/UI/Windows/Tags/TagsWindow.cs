using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;

using MidiBard.Playlist;
using MidiBard.Resources;

namespace MidiBard;

public class TagsWindow : ThemedWindow
{
    private Plugin Plugin { get; }

    // UI State
    private List<Tag> _tags = new();
    private Tag? _selectedTag;

    // Edit state
    private string _newTagName = string.Empty;
    private string _editTagName = string.Empty;

    // Search
    private readonly List<int> _searchIndexes = new();
    private string _search = string.Empty;

    private bool _isLoading;
    private bool _openEditPopup;

    // Components
    private readonly MessageBanner _messageDisplay = new();

    private readonly DatabaseAccessor _database;

    public TagsWindow(Plugin plugin, DatabaseAccessor database) : base($"{Plugin.Name} {Language.window_tags}###TagsWindow")
    {
        _database = database;
        Plugin = plugin;
        Size = ImGuiHelpers.ScaledVector2(600, 400);
        SizeCondition = ImGuiCond.FirstUseEver;
    }

    public override void OnOpen()
    {
        base.OnOpen();
        _ = LoadTagsAsync();
    }

    public override void PreDraw()
    {
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = ImGuiHelpers.ScaledVector2(350, 300),
        };
        base.PreDraw();
    }

    private async Task LoadTagsAsync()
    {
        _isLoading = true;
        try
        {
            _tags = await _database.TagService.GetAllAsync();
            _searchIndexes.Clear();
            _searchIndexes.AddRange(Enumerable.Range(0, _tags.Count));
        }
        finally
        {
            _isLoading = false;
        }
    }

    private void Search()
    {
        _searchIndexes.Clear();

        if (string.IsNullOrWhiteSpace(_search))
        {
            _searchIndexes.AddRange(Enumerable.Range(0, _tags.Count));
            return;
        }

        _searchIndexes.AddRange(
            _tags
                .Select((tag, index) => new { tag, index })
                .Where(x => x.tag.Name.Contains(_search, StringComparison.OrdinalIgnoreCase))
                .Select(x => x.index)
        );
    }

    public override void Draw()
    {
        if (_isLoading)
        {
            ImUi.DrawColoredBanner("Loading...", Style.Colors.Violet);
            return;
        }

        // Fixed header at top
        ImGui.BeginGroup();
        DrawHeader();
        ImGui.EndGroup();

        DrawTagsTable();
        DrawDeleteAllTagsPopup();
        DrawEditTagPopup();
    }

    private void DrawHeader()
    {
        _messageDisplay.Draw();

        var buttonSize = ImGui.GetFrameHeight();
        var spacing = ImGui.GetStyle().ItemSpacing.X;
        ImGui.SetNextItemWidth(ImGui.GetContentRegionAvail().X - (buttonSize + spacing) * 2 - spacing);
        if (ImGui.InputTextWithHint("##TagsSearchInput", Language.common_label_search, ref _search, 200))
            Search();

        ImGui.SameLine();
        if (ImUi.IconButtonStyled(FontAwesomeIcon.Plus, ImUiTone.Primary, "##NewTagBtn", "New Tag"))
            ImGui.OpenPopup("##NewTagPopup");

        ImGui.SameLine();
        if (ImUi.IconButtonStyled(FontAwesomeIcon.TrashAlt, ImUiTone.Danger, "##DeleteAllTagsBtn", "Delete All Tags"))
            ImGui.OpenPopup("##DeleteAllTagsPopup");

        ImGui.Separator();
        DrawNewTagPopup();
        ImGuiHelpers.ScaledDummy(0, 5);
    }

    private void DrawNewTagPopup()
    {
        using var borderColor = ImRaii.PushColor(ImGuiCol.Border, Style.Components.TooltipBorderColor);
        using var popupBorder = ImRaii.PushStyle(ImGuiStyleVar.PopupBorderSize, 1);
        using var popUp = ImRaii.Popup("##NewTagPopup");
        if (!popUp) return;

        ImGui.Text("New Tag");
        ImGui.InputTextWithHint("##NewTagNameInput", "Tag Name", ref _newTagName, 100);

        if (ImGui.Button("Create##createTagPopup"))
        {
            if (!string.IsNullOrWhiteSpace(_newTagName))
            {
                _ = CreateTagAsync(_newTagName);
                _newTagName = string.Empty;
            }
            ImGui.CloseCurrentPopup();
        }

        ImGui.SameLine();
        if (ImGui.Button("Cancel##cancelCreateTagPopup"))
        {
            ImGui.CloseCurrentPopup();
        }
    }

    private void DrawTagsTable()
    {
        using var table = ImRaii.Table("##TagsTable", 3,
            ImGuiTableFlags.RowBg | ImGuiTableFlags.PadOuterX |
            ImGuiTableFlags.NoSavedSettings | ImGuiTableFlags.BordersInnerV |
            ImGuiTableFlags.ScrollY, new System.Numerics.Vector2(-1, 0));
        if (!table) return;

        ImGui.TableSetupColumn("##col_num", ImGuiTableColumnFlags.WidthFixed);
        ImGui.TableSetupColumn("Name", ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableSetupColumn("Actions", ImGuiTableColumnFlags.WidthFixed);
        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableHeadersRow();

        var clipper = new ImGuiListClipper();
        clipper.Begin(_searchIndexes.Count);

        while (clipper.Step())
        {
            for (int i = clipper.DisplayStart; i < clipper.DisplayEnd; i++)
            {
                if (i >= _searchIndexes.Count) break;
                var tagIndex = _searchIndexes[i];
                if (tagIndex >= _tags.Count) continue;
                DrawTagRow(i, _tags[tagIndex], tagIndex);
            }
        }

        clipper.End();
    }

    private void DrawTagRow(int displayIndex, Tag tag, int tagIndex)
    {
        ImGui.PushID($"##Tag_{tagIndex}");
        ImGui.TableNextRow();

        // # column
        ImGui.TableNextColumn();
        ImGui.Text($"{displayIndex + 1:000}");

        // Name column
        ImGui.TableNextColumn();
        ImGui.Selectable(tag.Name, false);

        // Actions column
        ImGui.TableNextColumn();
        if (ImUi.IconButton(FontAwesomeIcon.Edit, $"##EditTagBtn_{tagIndex}", "Edit"))
        {
            _selectedTag = tag;
            _editTagName = tag.Name ?? string.Empty;
            _openEditPopup = true;
        }

        ImGui.SameLine();
        if (ImUi.IconButton(FontAwesomeIcon.TrashAlt, $"##DeleteTagBtn_{tagIndex}", Language.common_tooltip_confirm))
        {
            if (ImGui.GetIO().KeyCtrl)
                _ = DeleteTagAsync(tag.Id);
        }

        ImGui.PopID();
    }

    private void DrawDeleteAllTagsPopup()
    {
        using var borderColor = ImRaii.PushColor(ImGuiCol.Border, Style.Components.TooltipBorderColor);
        using var popupBorder = ImRaii.PushStyle(ImGuiStyleVar.PopupBorderSize, 1);
        using var popUp = ImRaii.Popup("##DeleteAllTagsPopup");
        if (!popUp) return;

        ImGui.Text("Delete all tags?");
        ImGui.Separator();
        ImGui.TextColored(Style.Colors.Red, "This action is irreversible.");
        ImGui.Text("All tags will be permanently deleted.");
        ImGui.Text("Tags will also be removed from all associated songs.");
        ImGui.Spacing();

        if (ImUi.ButtonStyled("Delete All##DeleteAllTagsConfirmBtn", ImUiTone.Danger))
        {
            _ = DeleteAllTagsAsync();
            ImGui.CloseCurrentPopup();
        }

        ImGui.SameLine();
        if (ImGui.Button("Cancel##DeleteAllTagsCancelBtn"))
            ImGui.CloseCurrentPopup();
    }

    private void DrawEditTagPopup()
    {
        if (_openEditPopup)
        {
            ImGui.OpenPopup("##EditTagPopup");
            _openEditPopup = false;
        }

        ImGui.SetNextWindowSize(ImGuiHelpers.ScaledVector2(300, 0));
        using var borderColor = ImRaii.PushColor(ImGuiCol.Border, Style.Components.TooltipBorderColor);
        using var popupBorder = ImRaii.PushStyle(ImGuiStyleVar.PopupBorderSize, 1);

        using var popUp = ImRaii.Popup("##EditTagPopup");
        if (!popUp) return;

        ImGui.Text("Edit Tag");
        ImGui.Separator();
        ImGui.SetNextItemWidth(-1);
        if (ImGui.IsWindowAppearing())
            ImGui.SetKeyboardFocusHere();
        ImGui.InputTextWithHint("##EditTagNameInput", "Tag Name", ref _editTagName, 200);

        if (ImUi.ButtonStyled("Save", ImUiTone.Success) || ImGui.IsKeyPressed(ImGuiKey.Enter))
        {
            if (_selectedTag != null && !string.IsNullOrWhiteSpace(_editTagName))
            {
                _selectedTag.Name = _editTagName;
                _ = SaveTagAsync();
            }
            ImGui.CloseCurrentPopup();
        }
        ImGui.SameLine();
        if (ImUi.ButtonStyled(Language.common_action_cancel, ImUiTone.Danger))
            ImGui.CloseCurrentPopup();
    }

    private async Task CreateTagAsync(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return;

        var existingTag = _tags.FirstOrDefault(t => t.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (existingTag != null)
        {
            _messageDisplay.Show($"The {name} tag is already registered");
            return;
        }

        await _database.TagService.CreateAsync(name);
        await LoadTagsAsync();
        NotifyOpenWindows();
    }

    private async Task SaveTagAsync()
    {
        if (_selectedTag == null) return;
        await _database.TagService.UpdateAsync(_selectedTag);
        await LoadTagsAsync();
        NotifyOpenWindows();
    }

    private async Task DeleteTagAsync(int tagId)
    {
        await _database.TagService.DeleteAsync(tagId);
        _selectedTag = null;
        await LoadTagsAsync();
        NotifyOpenWindows();
    }

    private async Task DeleteAllTagsAsync()
    {
        var ids = _tags.Select(t => t.Id).ToList();
        foreach (var id in ids)
            await _database.TagService.DeleteAsync(id);
        _selectedTag = null;
        await LoadTagsAsync();
        NotifyOpenWindows();
    }

    private void NotifyOpenWindows()
    {
        Plugin.RefreshOpenWindows();
        if (Plugin.Windows.IsOpen<SongEditWindow>())
            _ = Plugin.Windows.Get<SongEditWindow>().RefreshTagsAsync();
        if (Plugin.Windows.IsOpen<PlaylistSongEditWindow>())
            _ = Plugin.Windows.Get<PlaylistSongEditWindow>().RefreshTagsAsync();
    }
}
