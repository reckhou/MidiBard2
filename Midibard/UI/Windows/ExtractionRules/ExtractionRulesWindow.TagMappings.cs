using System;
using System.Collections.Generic;
using System.Linq;

using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

using MidiBard.Resources;

namespace MidiBard;

internal partial class ExtractionRulesWindow
{
    private static string[] UnmappedModeLabels() =>
    [
        Language.import_rules_unmapped_create,
        Language.import_rules_unmapped_existing,
        Language.import_rules_unmapped_ignore,
    ];

    /// <summary>The tag mapping tab: extracted value -> registered tag.</summary>
    private void DrawTagMappings()
    {
        var mappings = Config.TagMappings;

        if (ImUi.IconButtonStyled(FontAwesomeIcon.Plus, ImUiTone.Primary, "##AddTagMappingBtn", Language.tag_mapping_add, size: Style.Dimensions.ButtonLarge))
        {
            mappings.Add(new TagMapping());
            IpcProvider.SyncAllSettings();
        }

        ImGui.SameLine();
        if (ImUi.IconButton(FontAwesomeIcon.Tags, "##OpenTagsWindowBtn", Language.tag_mapping_manage_tags, size: Style.Dimensions.ButtonLarge))
            Windows.Toggle<TagsWindow>();

        ImGui.SameLine();
        ImUi.HelpMarker(Language.tag_mapping_help, sameline: false);
        ImGuiHelpers.ScaledDummy(0, 2);

        if (mappings.Count == 0)
        {
            ImGui.TextDisabled(Language.tag_mapping_empty);
            return;
        }

        var tagNames = _tags.Select(t => t.Name).Where(n => !string.IsNullOrEmpty(n)).ToList();
        var tagsById = _tags.GroupBy(t => t.Id).ToDictionary(g => g.Key, g => g.First());

        // first enabled mapping of each value, to flag the later duplicates
        var firstByValue = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < mappings.Count; i++)
        {
            var value = mappings[i].Value?.Trim();
            if (mappings[i].Enabled && !string.IsNullOrEmpty(value))
                firstByValue.TryAdd(value, i);
        }

        using var table = ImRaii.Table("##TagMappingsTable", 5,
            ImGuiTableFlags.RowBg | ImGuiTableFlags.PadOuterX | ImGuiTableFlags.NoSavedSettings |
            ImGuiTableFlags.BordersInnerV | ImGuiTableFlags.ScrollY);
        if (!table) return;

        ImGui.TableSetupColumn("##on", ImGuiTableColumnFlags.WidthFixed);
        ImGui.TableSetupColumn(Language.tag_mapping_col_value, ImGuiTableColumnFlags.WidthStretch, 1f);
        ImGui.TableSetupColumn("##arrow", ImGuiTableColumnFlags.WidthFixed);
        ImGui.TableSetupColumn(Language.tag_mapping_col_tag, ImGuiTableColumnFlags.WidthStretch, 1.4f);
        ImGui.TableSetupColumn("##actions", ImGuiTableColumnFlags.WidthFixed);
        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableHeadersRow();

        for (int i = 0; i < mappings.Count; i++)
        {
            var mapping = mappings[i];
            using var id = ImRaii.PushId(i);
            ImGui.TableNextRow();

            ImGui.TableNextColumn();
            if (ImGui.Checkbox("##on", ref mapping.Enabled))
                IpcProvider.SyncAllSettings();

            ImGui.TableNextColumn();
            ImGui.SetNextItemWidth(-1);
            ImGui.InputTextWithHint("##value", Language.tag_mapping_value_hint, ref mapping.Value, 100);
            if (ImGui.IsItemDeactivatedAfterEdit())
            {
                mapping.Value = mapping.Value.Trim();
                IpcProvider.SyncAllSettings();
                _testResults = null;
            }

            ImGui.TableNextColumn();
            ImGui.AlignTextToFramePadding();
            ImUi.TextIcon(FontAwesomeIcon.ArrowRight, ImUi.MutedTextColor);

            ImGui.TableNextColumn();
            var hasTag = tagsById.TryGetValue(mapping.TagId, out var tag);
            var selectedName = hasTag ? tag!.Name : string.Empty;
            ImGui.SetNextItemWidth(-1);
            if (ImUi.SearchCombo("##tag", tagNames, ref selectedName, Language.tag_mapping_tag_hint, maxVisible: 10))
            {
                var chosen = _tags.FirstOrDefault(t => t.Name == selectedName);
                if (chosen != null)
                {
                    mapping.TagId = chosen.Id;
                    IpcProvider.SyncAllSettings();
                    _testResults = null;
                }
            }

            ImGui.TableNextColumn();
            var value = mapping.Value?.Trim();
            if (!hasTag && mapping.TagId != 0)
            {
                ImUi.TextIcon(FontAwesomeIcon.ExclamationTriangle, Style.Colors.Red);
                ImUi.ToolTip(Language.tag_mapping_deleted_tag);
                ImGui.SameLine();
            }
            else if (mapping.Enabled && !string.IsNullOrEmpty(value) && firstByValue.TryGetValue(value, out var first) && first != i)
            {
                ImUi.TextIcon(FontAwesomeIcon.ExclamationTriangle, Style.Colors.Orange);
                ImUi.ToolTip(Language.tag_mapping_duplicate);
                ImGui.SameLine();
            }

            if (ImUi.IconButton(FontAwesomeIcon.TrashAlt, "##delete", Language.common_tooltip_confirm) && ImGui.GetIO().KeyCtrl)
            {
                mappings.RemoveAt(i);
                IpcProvider.SyncAllSettings();
                _testResults = null;
                break;
            }
        }
    }
}
