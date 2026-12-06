using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;

using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;

using MidiBard.Ipc;
using MidiBard.Playlist;
using MidiBard.Resources;

namespace MidiBard;

internal class TagsWindow : ThemedWindow
{
    private enum SortColumn : uint { Name = 1, Songs = 2, Created = 3 }

    private const string NewTagPopup = "##NewTagPopup";
    private const string EditTagPopup = "##EditTagPopup";
    private const string MergePopup = "##MergeTagsPopup";
    private const string DeleteAllPopup = "##DeleteAllTagsPopup";
    private const string DeleteUnusedPopup = "##DeleteUnusedTagsPopup";

    private WindowManager Windows { get; }
    private Configuration Config { get; }
    private IpcProvider IpcProvider { get; }
    private readonly DatabaseAccessor _database;

    private List<Tag> _tags = new();
    private Dictionary<int, int> _songCounts = new();

    // filtered + sorted view, as indexes into _tags
    private readonly List<int> _view = new();
    private string _search = string.Empty;
    private SortColumn _sortColumn = SortColumn.Name;
    private bool _sortDescending;

    private readonly HashSet<int> _selectedIds = new();

    // popups are opened from Draw() (same ID stack as BeginPopup); rows only request them
    private string? _pendingPopup;

    private string _newTagName = string.Empty;
    private Tag? _editingTag;
    private string _editTagName = string.Empty;
    private Tag? _renameConflict;

    private List<int> _mergeSourceIds = new();
    private string _mergeTargetName = string.Empty;
    private bool _mergeAddMapping = true;

    private bool _isLoading;
    private bool _isBusy;
    // what the running operation does, shown while it runs
    private string _busyText = string.Empty;

    private readonly MessageBanner _messageDisplay = new();

    public TagsWindow(WindowManager windows, DatabaseAccessor database, Configuration config, IpcProvider ipcProvider) : base($"{Plugin.Name} {Language.window_tags}###TagsWindow")
    {
        _database = database;
        Windows = windows;
        Config = config;
        IpcProvider = ipcProvider;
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
            MinimumSize = ImGuiHelpers.ScaledVector2(380, 300),
        };
        base.PreDraw();
    }

    private async Task LoadTagsAsync()
    {
        _isLoading = true;
        try
        {
            _tags = await _database.TagService.GetAllAsync();
            _songCounts = await _database.TagService.GetSongCountsAsync();
            _selectedIds.IntersectWith(_tags.Select(t => t.Id));
            RebuildView();
        }
        finally
        {
            _isLoading = false;
        }
    }

    private int SongCount(Tag tag) => _songCounts.GetValueOrDefault(tag.Id);

    private void RebuildView()
    {
        _view.Clear();
        var indexes = Enumerable.Range(0, _tags.Count);
        if (!string.IsNullOrWhiteSpace(_search))
            indexes = indexes.Where(i => _tags[i].Name?.Contains(_search, StringComparison.OrdinalIgnoreCase) ?? false);

        indexes = _sortColumn switch
        {
            SortColumn.Songs => indexes.OrderBy(i => SongCount(_tags[i])).ThenBy(i => _tags[i].Name, StringComparer.OrdinalIgnoreCase),
            // tags without a date (created before it was recorded) count as the oldest
            SortColumn.Created => indexes.OrderBy(i => _tags[i].CreatedAt ?? DateTime.MinValue).ThenBy(i => _tags[i].Name, StringComparer.OrdinalIgnoreCase),
            _ => indexes.OrderBy(i => _tags[i].Name, StringComparer.OrdinalIgnoreCase),
        };

        _view.AddRange(indexes);
        if (_sortDescending)
            _view.Reverse();
    }

    public override void Draw()
    {
        if (_isLoading)
        {
            ImUi.DrawColoredBanner("Loading...", Style.Colors.Violet);
            return;
        }

        // a running operation (e.g. deleting a tag with many songs) locks the list until it ends
        if (_isBusy)
            ImUi.DrawColoredBanner(_busyText, Style.Colors.Violet);

        using (ImRaii.Disabled(_isBusy))
        {
            DrawHeader();
            DrawTagsTable();
        }

        if (_pendingPopup != null)
        {
            ImGui.OpenPopup(_pendingPopup);
            _pendingPopup = null;
        }

        DrawNewTagPopup();
        DrawEditTagPopup();
        DrawMergePopup();
        DrawDeleteUnusedPopup();
        DrawDeleteAllTagsPopup();
    }

    private void DrawHeader()
    {
        _messageDisplay.Draw();

        var buttons = new[] { FontAwesomeIcon.Plus, FontAwesomeIcon.ObjectGroup, FontAwesomeIcon.Broom, FontAwesomeIcon.TrashAlt };
        var spacing = ImGui.GetStyle().ItemSpacing.X;
        var buttonsWidth = buttons.Sum(b => ImUi.GetIconButtonWidth(b) + spacing) + ImGui.GetFrameHeight() + spacing;

        ImGui.SetNextItemWidth(ImGui.GetContentRegionAvail().X - buttonsWidth);
        if (ImGui.InputTextWithHint("##TagsSearchInput", Language.common_label_search, ref _search, 200))
            RebuildView();

        ImGui.SameLine();
        if (ImUi.IconButtonStyled(FontAwesomeIcon.Plus, ImUiTone.Primary, "##NewTagBtn", Language.tags_btn_new))
            _pendingPopup = NewTagPopup;

        ImGui.SameLine();
        using (ImRaii.Disabled(_selectedIds.Count == 0))
        {
            if (ImUi.IconButton(FontAwesomeIcon.ObjectGroup, "##MergeSelectedBtn", Language.tags_btn_merge_selected))
                BeginMerge(_selectedIds);
        }

        ImGui.SameLine();
        if (ImUi.IconButton(FontAwesomeIcon.Broom, "##DeleteUnusedTagsBtn", Language.tags_btn_delete_unused))
            _pendingPopup = DeleteUnusedPopup;

        ImGui.SameLine();
        if (ImUi.IconButtonStyled(FontAwesomeIcon.TrashAlt, ImUiTone.Danger, "##DeleteAllTagsBtn", Language.tags_btn_delete_all))
            _pendingPopup = DeleteAllPopup;

        ImGui.SameLine();
        ImUi.HelpMarker(Language.tags_help, sameline: false);

        if (_selectedIds.Count > 0)
            ImUi.TextMuted(string.Format(Language.tags_selected, _selectedIds.Count));

        ImGui.Separator();
        ImGuiHelpers.ScaledDummy(0, 4);
    }

    private void DrawTagsTable()
    {
        using var table = ImRaii.Table("##TagsTable", 5,
            ImGuiTableFlags.RowBg | ImGuiTableFlags.PadOuterX | ImGuiTableFlags.Sortable |
            ImGuiTableFlags.NoSavedSettings | ImGuiTableFlags.BordersInnerV |
            ImGuiTableFlags.ScrollY, new Vector2(-1, 0));
        if (!table) return;

        ImGui.TableSetupColumn("##chk", ImGuiTableColumnFlags.WidthFixed | ImGuiTableColumnFlags.NoSort);
        ImGui.TableSetupColumn(Language.tags_col_name, ImGuiTableColumnFlags.WidthStretch | ImGuiTableColumnFlags.DefaultSort, 0, (uint)SortColumn.Name);
        ImGui.TableSetupColumn(Language.tags_col_songs, ImGuiTableColumnFlags.WidthFixed | ImGuiTableColumnFlags.PreferSortDescending, 0, (uint)SortColumn.Songs);
        ImGui.TableSetupColumn("Created", ImGuiTableColumnFlags.WidthFixed | ImGuiTableColumnFlags.PreferSortDescending, 0, (uint)SortColumn.Created);
        ImGui.TableSetupColumn("##actions", ImGuiTableColumnFlags.WidthFixed | ImGuiTableColumnFlags.NoSort);
        ImGui.TableSetupScrollFreeze(0, 1);
        DrawHeaderRow();

        var sortSpecs = ImGui.TableGetSortSpecs();
        if (!sortSpecs.IsNull && sortSpecs.SpecsDirty && sortSpecs.SpecsCount > 0)
        {
            _sortColumn = (SortColumn)sortSpecs.Specs.ColumnUserID;
            _sortDescending = sortSpecs.Specs.SortDirection == ImGuiSortDirection.Descending;
            sortSpecs.SpecsDirty = false;
            RebuildView();
        }

        var clipper = new ImGuiListClipper();
        clipper.Begin(_view.Count);
        while (clipper.Step())
        {
            for (int i = clipper.DisplayStart; i < clipper.DisplayEnd; i++)
            {
                if (i >= _view.Count) break;
                var tagIndex = _view[i];
                if (tagIndex >= _tags.Count) continue;
                DrawTagRow(_tags[tagIndex]);
            }
        }
        clipper.End();
    }

    /// <summary>Header row with a select-all checkbox in the first column (over the filtered tags).</summary>
    private void DrawHeaderRow()
    {
        ImGui.TableNextRow(ImGuiTableRowFlags.Headers);

        ImGui.TableSetColumnIndex(0);
        var visibleIds = _view.Select(i => _tags[i].Id).ToList();
        var allSelected = visibleIds.Count > 0 && visibleIds.All(_selectedIds.Contains);
        if (ImGui.Checkbox("##SelectAllTags", ref allSelected))
        {
            if (allSelected) _selectedIds.UnionWith(visibleIds);
            else _selectedIds.ExceptWith(visibleIds);
        }

        for (int column = 1; column < 5; column++)
        {
            ImGui.TableSetColumnIndex(column);
            ImGui.TableHeader(ImGui.TableGetColumnName(column));
        }
    }

    private void DrawTagRow(Tag tag)
    {
        using var id = ImRaii.PushId(tag.Id);
        ImGui.TableNextRow();

        ImGui.TableNextColumn();
        var selected = _selectedIds.Contains(tag.Id);
        if (ImGui.Checkbox("##sel", ref selected))
        {
            if (selected) _selectedIds.Add(tag.Id);
            else _selectedIds.Remove(tag.Id);
        }

        ImGui.TableNextColumn();
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted(tag.Name);

        ImGui.TableNextColumn();
        var count = SongCount(tag);
        if (count == 0)
        {
            ImUi.TextMuted("0");
        }
        else
        {
            if (ImGui.Selectable($"{count}##songs"))
                ShowSongs(tag);
            ImUi.ToolTip(Language.tags_songs_tooltip);
        }

        ImGui.TableNextColumn();
        ImGui.AlignTextToFramePadding();
        if (tag.CreatedAt is { } created)
        {
            // stored as UTC, read back as local time (LiteDbContext)
            ImGui.TextUnformatted(created.ToString("yyyy-MM-dd"));
            ImUi.ToolTip(created.ToString("yyyy-MM-dd HH:mm"));
        }
        else
        {
            ImUi.TextMuted("-");
            ImUi.ToolTip("Created before tag dates were recorded");
        }

        ImGui.TableNextColumn();
        if (ImUi.IconButton(FontAwesomeIcon.Edit, "##EditTagBtn", Language.tags_action_edit))
        {
            _editingTag = tag;
            _editTagName = tag.Name ?? string.Empty;
            _renameConflict = null;
            _pendingPopup = EditTagPopup;
        }

        ImGui.SameLine();
        if (ImUi.IconButton(FontAwesomeIcon.ObjectGroup, "##MergeTagBtn", Language.tags_action_merge))
            BeginMerge([tag.Id]);

        ImGui.SameLine();
        if (ImUi.IconButton(FontAwesomeIcon.TrashAlt, "##DeleteTagBtn", Language.common_tooltip_confirm))
        {
            if (ImGui.GetIO().KeyCtrl)
                _ = RunAsync(() => DeleteTagsAsync([tag.Id]), $"Deleting the {tag.Name} tag...");
        }
    }

    private void ShowSongs(Tag tag)
    {
        Windows.Open<SongsWindow>().FilterByTag(tag.Name ?? string.Empty);
    }

    // ---------- popups ----------

    private void DrawNewTagPopup()
    {
        ImGui.SetNextWindowSize(ImGuiHelpers.ScaledVector2(300, 0));
        using var borderColor = ImRaii.PushColor(ImGuiCol.Border, Style.Components.TooltipBorderColor);
        using var popupBorder = ImRaii.PushStyle(ImGuiStyleVar.PopupBorderSize, 1);
        using var popup = ImRaii.Popup(NewTagPopup);
        if (!popup) return;

        ImGui.Text(Language.tags_btn_new);
        ImGui.Separator();
        ImGui.SetNextItemWidth(-1);
        if (ImGui.IsWindowAppearing())
            ImGui.SetKeyboardFocusHere();
        ImGui.InputTextWithHint("##NewTagNameInput", "Tag Name", ref _newTagName, 100);

        if (ImUi.ButtonStyled("Create##createTagPopup", ImUiTone.Success) || ImGui.IsKeyPressed(ImGuiKey.Enter))
        {
            var name = _newTagName.Trim();
            _newTagName = string.Empty;
            if (name.Length > 0)
                _ = RunAsync(() => CreateTagAsync(name));
            ImGui.CloseCurrentPopup();
        }

        ImGui.SameLine();
        if (ImGui.Button($"{Language.common_action_cancel}##cancelCreateTagPopup"))
            ImGui.CloseCurrentPopup();
    }

    private void DrawEditTagPopup()
    {
        ImGui.SetNextWindowSize(ImGuiHelpers.ScaledVector2(320, 0));
        using var borderColor = ImRaii.PushColor(ImGuiCol.Border, Style.Components.TooltipBorderColor);
        using var popupBorder = ImRaii.PushStyle(ImGuiStyleVar.PopupBorderSize, 1);
        using var popup = ImRaii.Popup(EditTagPopup);
        if (!popup) return;

        ImGui.Text(Language.tags_action_edit);
        ImGui.Separator();
        ImGui.SetNextItemWidth(-1);
        if (ImGui.IsWindowAppearing())
            ImGui.SetKeyboardFocusHere();
        if (ImGui.InputTextWithHint("##EditTagNameInput", "Tag Name", ref _editTagName, 200))
            _renameConflict = null;

        if (_renameConflict != null)
        {
            ImGui.TextWrapped(string.Format(Language.tags_rename_exists, _renameConflict.Name));
            if (ImUi.ButtonStyled($"{Language.tags_merge_confirm}##RenameMerge", ImUiTone.Primary) && _editingTag != null)
            {
                var source = _editingTag.Id;
                var target = _renameConflict;
                ImGui.CloseCurrentPopup();
                _ = RunAsync(() => MergeAsync([source], target, addMapping: false));
            }
        }
        else if (ImUi.ButtonStyled("Save", ImUiTone.Success) || ImGui.IsKeyPressed(ImGuiKey.Enter))
        {
            var name = _editTagName.Trim();
            if (_editingTag != null && name.Length > 0)
            {
                var existing = _tags.FirstOrDefault(t => t.Id != _editingTag.Id && string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase));
                if (existing != null)
                {
                    _renameConflict = existing; // ask to merge instead of creating a duplicate name
                }
                else
                {
                    var tag = _editingTag;
                    tag.Name = name;
                    _ = RunAsync(() => SaveTagAsync(tag));
                    ImGui.CloseCurrentPopup();
                }
            }
            else
            {
                ImGui.CloseCurrentPopup();
            }
        }

        ImGui.SameLine();
        if (ImUi.ButtonStyled(Language.common_action_cancel, ImUiTone.Danger))
            ImGui.CloseCurrentPopup();
    }

    private void BeginMerge(IEnumerable<int> sourceIds)
    {
        _mergeSourceIds = sourceIds.ToList();
        _mergeTargetName = string.Empty;
        _pendingPopup = MergePopup;
    }

    private void DrawMergePopup()
    {
        ImGui.SetNextWindowSize(ImGuiHelpers.ScaledVector2(380, 0));
        using var borderColor = ImRaii.PushColor(ImGuiCol.Border, Style.Components.TooltipBorderColor);
        using var popupBorder = ImRaii.PushStyle(ImGuiStyleVar.PopupBorderSize, 1);
        using var popup = ImRaii.Popup(MergePopup);
        if (!popup) return;

        var sources = _tags.Where(t => _mergeSourceIds.Contains(t.Id)).ToList();
        if (sources.Count == 0)
        {
            ImGui.CloseCurrentPopup();
            return;
        }

        ImGui.Text(Language.tags_merge_title);
        ImGui.Separator();
        ImGui.TextWrapped(string.Join(", ", sources.Select(t => t.Name)));
        ImGuiHelpers.ScaledDummy(0, 2);

        ImGui.Text(Language.tags_merge_into);
        var targets = _tags.Where(t => !_mergeSourceIds.Contains(t.Id)).Select(t => t.Name ?? string.Empty).ToList();
        ImGui.SetNextItemWidth(-1);
        ImUi.SearchCombo("##MergeTarget", targets, ref _mergeTargetName, Language.tags_merge_target_hint, maxVisible: 10);

        var target = _tags.FirstOrDefault(t => !_mergeSourceIds.Contains(t.Id) && t.Name == _mergeTargetName);
        var songs = sources.Sum(SongCount);
        ImGuiHelpers.ScaledDummy(0, 2);
        ImUi.TextMuted(string.Format(sources.Count == 1 ? Language.tags_merge_songs_one : Language.tags_merge_songs_many, songs));
        ImUi.TextMuted(Language.tags_merge_deletes);
        ImGui.Checkbox($"{string.Format(Language.tags_merge_add_mapping, target?.Name ?? "...")}##MergeAddMapping", ref _mergeAddMapping);
        ImUi.HelpMarker(Language.tags_merge_add_mapping_help);

        ImGuiHelpers.ScaledDummy(0, 4);
        using (ImRaii.Disabled(target == null || _isBusy))
        {
            if (ImUi.ButtonStyled($"{Language.tags_merge_confirm}##MergeConfirm", ImUiTone.Primary) && target != null)
            {
                var sourceIds = _mergeSourceIds.ToList();
                ImGui.CloseCurrentPopup();
                var addMapping = _mergeAddMapping;
                _ = RunAsync(() => MergeAsync(sourceIds, target, addMapping));
            }
        }

        ImGui.SameLine();
        if (ImGui.Button($"{Language.common_action_cancel}##MergeCancel"))
            ImGui.CloseCurrentPopup();
    }

    private void DrawDeleteUnusedPopup()
    {
        ImGui.SetNextWindowSize(ImGuiHelpers.ScaledVector2(340, 0));
        using var borderColor = ImRaii.PushColor(ImGuiCol.Border, Style.Components.TooltipBorderColor);
        using var popupBorder = ImRaii.PushStyle(ImGuiStyleVar.PopupBorderSize, 1);
        using var popup = ImRaii.Popup(DeleteUnusedPopup);
        if (!popup) return;

        var unused = _tags.Where(t => SongCount(t) == 0).ToList();
        ImGui.Text(Language.tags_delete_unused_title);
        ImGui.Separator();

        if (unused.Count == 0)
        {
            ImGui.TextWrapped(Language.tags_delete_unused_none);
            if (ImGui.Button("OK##DeleteUnusedOk"))
                ImGui.CloseCurrentPopup();
            return;
        }

        ImGui.TextWrapped(string.Format(Language.tags_delete_unused_body, unused.Count));
        ImUi.TextMuted(string.Join(", ", unused.Take(20).Select(t => t.Name)) + (unused.Count > 20 ? ", ..." : string.Empty));
        ImGui.Spacing();

        if (ImUi.ButtonStyled("Delete##DeleteUnusedConfirm", ImUiTone.Danger))
        {
            var ids = unused.Select(t => t.Id).ToList();
            ImGui.CloseCurrentPopup();
            _ = RunAsync(() => DeleteTagsAsync(ids), $"Deleting {ids.Count} unused tag(s)...");
        }

        ImGui.SameLine();
        if (ImGui.Button($"{Language.common_action_cancel}##DeleteUnusedCancel"))
            ImGui.CloseCurrentPopup();
    }

    private void DrawDeleteAllTagsPopup()
    {
        ImGui.SetNextWindowSize(ImGuiHelpers.ScaledVector2(340, 0));
        using var borderColor = ImRaii.PushColor(ImGuiCol.Border, Style.Components.TooltipBorderColor);
        using var popupBorder = ImRaii.PushStyle(ImGuiStyleVar.PopupBorderSize, 1);
        using var popup = ImRaii.Popup(DeleteAllPopup);
        if (!popup) return;

        ImGui.Text("Delete all tags?");
        ImGui.Separator();
        ImGui.TextColored(Style.Colors.Red, "This action is irreversible.");
        ImGui.Text("All tags will be permanently deleted.");
        ImGui.Text("Tags will also be removed from all associated songs.");
        ImGui.Spacing();

        if (ImUi.ButtonStyled("Delete All##DeleteAllTagsConfirmBtn", ImUiTone.Danger))
        {
            var ids = _tags.Select(t => t.Id).ToList();
            ImGui.CloseCurrentPopup();
            _ = RunAsync(() => DeleteTagsAsync(ids), $"Deleting {ids.Count} tag(s)...");
        }

        ImGui.SameLine();
        if (ImGui.Button($"{Language.common_action_cancel}##DeleteAllTagsCancelBtn"))
            ImGui.CloseCurrentPopup();
    }

    // ---------- operations ----------

    /// <summary>Runs a database operation, then reloads the tags and refreshes the windows that show them.</summary>
    private async Task RunAsync(Func<Task> operation, string busyText = "Working...")
    {
        if (_isBusy) return;
        _isBusy = true;
        _busyText = busyText;
        try
        {
            await operation();
        }
        catch (Exception ex)
        {
            DalamudApi.PluginLog.Error(ex, "[TagsWindow] Tag operation failed");
        }
        finally
        {
            _isBusy = false;
        }

        await LoadTagsAsync();
        NotifyOpenWindows();
    }

    private async Task CreateTagAsync(string name)
    {
        if (_tags.Any(t => t.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
        {
            _messageDisplay.Show($"The {name} tag is already registered");
            return;
        }

        await _database.TagService.CreateAsync(name);
    }

    private Task SaveTagAsync(Tag tag) => _database.TagService.UpdateAsync(tag);

    /// <summary>Deletes the tags in one pass over the songs, then reports how many songs lost them.</summary>
    private async Task DeleteTagsAsync(IReadOnlyList<int> ids)
    {
        _selectedIds.ExceptWith(ids);
        var songs = await _database.TagService.DeleteManyAsync(ids);
        if (songs == null)
            _messageDisplay.ShowError("Deleting the tags failed, see the plugin log.");
        else
            _messageDisplay.ShowSuccess($"{ids.Count} tag(s) deleted, removed from {songs} song(s).");
    }

    private async Task MergeAsync(IReadOnlyCollection<int> sourceIds, Tag target, bool addMapping)
    {
        var sourceNames = _tags.Where(t => sourceIds.Contains(t.Id) && t.Id != target.Id).Select(t => t.Name).ToList();
        var moved = await _database.TagService.MergeAsync(sourceIds, target.Id);
        if (moved == null)
        {
            _messageDisplay.Show(Language.tags_merge_failed);
            return;
        }

        UpdateTagMappings(sourceIds, target, addMapping ? sourceNames : []);
        _selectedIds.ExceptWith(sourceIds);
        _messageDisplay.Show(string.Format(Language.tags_merge_done, moved, target.Name));
    }

    /// <summary>
    /// Points the tag mappings of the merged tags to the target, and maps the merged tag names to it
    /// (unless a mapping for that value already exists) so imports stop recreating them.
    /// </summary>
    private void UpdateTagMappings(IReadOnlyCollection<int> sourceIds, Tag target, IReadOnlyList<string> namesToMap)
    {
        var mappings = Config.TagMappings;
        var changed = false;

        foreach (var mapping in mappings.Where(m => sourceIds.Contains(m.TagId)))
        {
            mapping.TagId = target.Id;
            changed = true;
        }

        foreach (var name in namesToMap)
        {
            if (string.IsNullOrWhiteSpace(name) || mappings.Any(m => string.Equals(m.Value?.Trim(), name.Trim(), StringComparison.OrdinalIgnoreCase)))
                continue;
            mappings.Add(new TagMapping { Value = name.Trim(), TagId = target.Id });
            changed = true;
        }

        if (changed)
            IpcProvider.SyncAllSettings();
    }

    private void NotifyOpenWindows()
    {
        if (Windows.IsOpen<ExtractionRulesWindow>())
            _ = Windows.Get<ExtractionRulesWindow>().LoadTagsAsync();
        Windows.RefreshSongWindows();
        if (Windows.IsOpen<SongEditWindow>())
            _ = Windows.Get<SongEditWindow>().RefreshTagsAsync();
        if (Windows.IsOpen<PlaylistSongEditWindow>())
            _ = Windows.Get<PlaylistSongEditWindow>().RefreshTagsAsync();
    }
}
