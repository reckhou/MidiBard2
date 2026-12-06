using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;

using MidiBard.Ipc;
using MidiBard.Playlist;
using MidiBard.Playlist.Helpers;
using MidiBard.Resources;

namespace MidiBard;

internal partial class ExtractionRulesWindow : ThemedWindow
{
    private Configuration Config { get; }
    private IpcProvider IpcProvider { get; }
    private WindowManager Windows { get; }
    private readonly DatabaseAccessor _database;

    // registered tags, for the tag mappings and the preview
    private List<Tag> _tags = new();

    // Edit/Add form state
    private int _editingIndex = -1; // -1 = adding new rule
    private ExtractionField _editField = ExtractionField.SongName;
    private string _editLabel = string.Empty;
    private string _editPattern = string.Empty;
    private string _editOutputFormat = "$1";
    private bool _editIgnoreCase = true;
    private string _editSeparator = string.Empty;
    private string _editSanitizePattern = string.Empty;
    private string _editSanitizeReplacement = string.Empty;
    private string _editPatternError = string.Empty;
    private string _editSanitizePatternError = string.Empty;
    private UnmappedTagMode _editUnmapped = UnmappedTagMode.Create;
    private ExtractionTarget _editTarget = ExtractionTarget.FileName;

    // Rules list filter
    private string _rulesSearch = string.Empty;

    // Preview state
    private string _testInput = string.Empty;
    private List<(ExtractionField Field, string Value, string RuleLabel, Vector4? Color)>? _testResults;
    private string _testError = string.Empty;

    private readonly MessageBanner _messageDisplay = new();

    // rules read from the clipboard, waiting for add/replace in the import popup
    private List<ExtractionRule>? _pendingImport;

    private static readonly ExtractionField[] FieldValues = Enum.GetValues<ExtractionField>();
    private static readonly string[] FieldNames = Enum.GetNames<ExtractionField>();
    private static readonly ExtractionTarget[] TargetValues = Enum.GetValues<ExtractionTarget>();
    private static readonly string[] TargetNames = ["File name", "Folder", "Full path"];

    public ExtractionRulesWindow(Configuration config, IpcProvider ipcProvider, WindowManager windows, DatabaseAccessor database) : base($"{Plugin.Name} {Language.import_rules_window_title}###ExtractionRulesWindow")
    {
        Config = config;
        IpcProvider = ipcProvider;
        Windows = windows;
        _database = database;
        Size = ImGuiHelpers.ScaledVector2(600, 480);
        SizeCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = ImGuiHelpers.ScaledVector2(450, 320),
        };
    }

    public override void OnOpen()
    {
        _editingIndex = -1;
        _testResults = null;
        _testError = string.Empty;
        _ = LoadTagsAsync();
        base.OnOpen();
    }

    public async Task LoadTagsAsync()
    {
        _tags = await _database.TagService.GetAllAsync();
    }

    public override void Draw()
    {
        _messageDisplay.Draw();

        ImUi.TextMuted(Language.import_rules_intro);
        ImUi.HelpMarker(Language.import_rules_help);
        ImGuiHelpers.ScaledDummy(0, 4);

        DrawPreviewSection();
        ImGuiHelpers.ScaledDummy(0, 4);

        using (var tabBar = ImRaii.TabBar("##ImportRulesTabs"))
        {
            if (tabBar)
            {
                using (var rulesTab = ImRaii.TabItem($"{Language.import_rules_tab_rules}###ImportRulesTab"))
                {
                    if (rulesTab)
                    {
                        ImGuiHelpers.ScaledDummy(0, 2);
                        DrawToolbar();
                        ImGuiHelpers.ScaledDummy(0, 2);
                        DrawRulesTable();
                    }
                }

                using (var mappingTab = ImRaii.TabItem($"{Language.import_rules_tab_mapping}###TagMappingTab"))
                {
                    if (mappingTab)
                    {
                        ImGuiHelpers.ScaledDummy(0, 2);
                        DrawTagMappings();
                    }
                }
            }
        }

        DrawEditRulePopup();
    }

    private void DrawPreviewSection()
    {
        ImGui.Text("Preview");

        var inputWidth = ImGui.GetContentRegionAvail().X - 70f * ImGuiHelpers.GlobalScale;
        ImGui.SetNextItemWidth(inputWidth);
        ImGui.InputTextWithHint(
            "##PreviewInput",
            @"e.g. Beethoven - Moonlight Sonata _ classical 1801  (or a full path, for folder rules)",
            ref _testInput, 300);

        ImGui.SameLine();
        if (ImGui.Button("Test##PreviewBtn", ImGuiHelpers.ScaledVector2(60, 0)))
            RunPreview();

        if (_testResults == null) return;

        ImGuiHelpers.ScaledDummy(0, 3);

        if (!string.IsNullOrEmpty(_testError))
        {
            ImGui.TextColored(Style.Colors.Red, _testError);
            return;
        }

        if (_testResults.Count == 0)
        {
            ImGui.TextDisabled("No rules matched.");
            return;
        }

        var tableFlags = ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerV |
                         ImGuiTableFlags.NoSavedSettings | ImGuiTableFlags.SizingStretchProp;
        if (ImGui.BeginTable("##PreviewResults", 3, tableFlags))
        {
            ImGui.TableSetupColumn("Field", ImGuiTableColumnFlags.WidthFixed, 60f * ImGuiHelpers.GlobalScale);
            ImGui.TableSetupColumn("Result", ImGuiTableColumnFlags.WidthStretch);
            ImGui.TableSetupColumn("Matched Rule", ImGuiTableColumnFlags.WidthStretch);
            ImGui.TableHeadersRow();

            foreach (var (field, value, ruleLabel, color) in _testResults)
            {
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                ImGui.TextColored(Style.Colors.Violet, field.ToString());
                ImGui.TableNextColumn();
                if (color is { } c)
                    ImGui.TextColored(c, value);
                else
                    ImGui.Text(value);
                ImGui.TableNextColumn();
                ImGui.TextDisabled(ruleLabel);
            }

            ImGui.EndTable();
        }
    }

    private void DrawToolbar()
    {
        if (ImUi.IconButtonStyled(FontAwesomeIcon.Plus, ImUiTone.Primary, "##AddRuleBtn", "Add New Rule", size: Style.Dimensions.ButtonLarge))
        {
            BeginAddRule();
            ImGui.OpenPopup("##EditRulePopup");
        }

        ImGui.SameLine();
        using (ImRaii.Disabled(Config.ExtractionRules.Count == 0))
        {
            if (ImUi.IconButtonStyled(FontAwesomeIcon.FileExport, ImUiTone.Default, "##ExportRulesBtn",
                    "Export rules: copy every rule to the clipboard as JSON", size: Style.Dimensions.ButtonLarge))
            {
                ImGui.SetClipboardText(ExtractionRulesTransfer.Export(Config.ExtractionRules));
                _messageDisplay.ShowSuccess($"{Config.ExtractionRules.Count} rule(s) copied to the clipboard.");
            }
        }

        ImGui.SameLine();
        if (ImUi.IconButtonStyled(FontAwesomeIcon.FileImport, ImUiTone.Default, "##ImportRulesBtn",
                "Import rules from JSON in the clipboard (an export, or the ExtractionRules of a plugin config file)",
                size: Style.Dimensions.ButtonLarge))
        {
            if (ExtractionRulesTransfer.TryImport(ImGui.GetClipboardText(), out var imported, out var error))
            {
                _pendingImport = imported;
                ImGui.OpenPopup("##ImportRulesPopup");
            }
            else
            {
                _messageDisplay.ShowError(error);
            }
        }

        DrawImportRulesPopup();

        ImGuiHelpers.ScaledDummy(0, 2);
        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("##RulesSearch", "Search rules (label, pattern, output, field, target)", ref _rulesSearch, 200);
    }

    private static string TargetName(ExtractionTarget target) =>
        (int)target >= 0 && (int)target < TargetNames.Length ? TargetNames[(int)target] : target.ToString();

    private bool RuleMatchesSearch(ExtractionRule rule)
    {
        var search = _rulesSearch.Trim();
        if (search.Length == 0)
            return true;

        return Contains(rule.Label) || Contains(rule.RegexPattern) || Contains(rule.OutputFormat)
               || Contains(rule.Field.ToString()) || Contains(TargetName(rule.Target));

        bool Contains(string? text) => text?.Contains(search, StringComparison.OrdinalIgnoreCase) == true;
    }

    private void DrawImportRulesPopup()
    {
        using var popup = ImRaii.Popup("##ImportRulesPopup");
        if (!popup)
            return;

        if (_pendingImport == null)
        {
            ImGui.CloseCurrentPopup();
            return;
        }

        ImGui.Text($"Import {_pendingImport.Count} rule(s) from the clipboard?");
        ImGuiHelpers.ScaledDummy(0, 2);

        if (ImGui.Button("Add to current rules"))
        {
            ApplyImport(replace: false);
            ImGui.CloseCurrentPopup();
        }

        ImGui.SameLine();
        if (ImGui.Button($"Replace all {Config.ExtractionRules.Count} rule(s)"))
        {
            ApplyImport(replace: true);
            ImGui.CloseCurrentPopup();
        }

        ImGui.SameLine();
        if (ImGui.Button(Language.common_action_cancel))
        {
            _pendingImport = null;
            ImGui.CloseCurrentPopup();
        }
    }

    private void ApplyImport(bool replace)
    {
        if (_pendingImport == null)
            return;

        if (replace)
            Config.ExtractionRules.Clear();
        Config.ExtractionRules.AddRange(_pendingImport);

        _messageDisplay.ShowSuccess(replace
            ? $"Rules replaced: {_pendingImport.Count} rule(s) imported."
            : $"{_pendingImport.Count} rule(s) added.");
        _pendingImport = null;
        _testResults = null;
        IpcProvider.SyncAllSettings();
    }

    private void DrawRulesTable()
    {
        var rules = Config.ExtractionRules;

        if (rules.Count == 0)
        {
            ImGui.TextDisabled("No rules defined. Click + to add one.");
            return;
        }

        var tableFlags = ImGuiTableFlags.RowBg | ImGuiTableFlags.PadOuterX |
                         ImGuiTableFlags.NoSavedSettings | ImGuiTableFlags.BordersInnerV |
                         ImGuiTableFlags.ScrollY;

        if (!ImGui.BeginTable("##ExtractionRulesTable", 6, tableFlags))
            return;

        ImGui.TableSetupColumn("#", ImGuiTableColumnFlags.WidthFixed, 28f * ImGuiHelpers.GlobalScale);
        ImGui.TableSetupColumn("Field", ImGuiTableColumnFlags.WidthFixed, 65f * ImGuiHelpers.GlobalScale);
        ImGui.TableSetupColumn("Label", ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableSetupColumn("Pattern", ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableSetupColumn("On", ImGuiTableColumnFlags.WidthFixed, 24f * ImGuiHelpers.GlobalScale);
        ImGui.TableSetupColumn("Actions", ImGuiTableColumnFlags.WidthFixed, 60f * ImGuiHelpers.GlobalScale);
        ImGui.TableHeadersRow();

        for (int i = 0; i < rules.Count; i++)
        {
            var rule = rules[i];
            if (!RuleMatchesSearch(rule))
                continue;

            ImGui.PushID(i);
            ImGui.TableNextRow();

            // # column - Selectable spans all columns, drag source/target live here
            ImGui.TableNextColumn();
            ImGui.Text($"{i + 1:00}");

            // Field name
            ImGui.TableNextColumn();
            ImGui.TextColored(Style.Colors.Violet, rule.Field.ToString());

            // Label
            ImGui.TableNextColumn();
            ImGui.Selectable($"{rule.Label}##rule_{i}", false);

            if (ImGui.BeginDragDropSource())
            {
                unsafe
                {
                    ImGui.SetDragDropPayload("DND_EXTRACTION_RULES", new ReadOnlySpan<byte>(&i, sizeof(int)), ImGuiCond.None);
                }
                var dragLabel = string.IsNullOrWhiteSpace(rule.Label) ? rule.Field.ToString() : rule.Label;
                ImGui.Text($"({i + 1}) {dragLabel}");
                ImGui.EndDragDropSource();
            }

            using (ImRaii.PushColor(ImGuiCol.DragDropTarget, Style.Components.DragDropTarget))
            {
                if (ImGui.BeginDragDropTarget())
                {
                    var payload = ImGui.AcceptDragDropPayload("DND_EXTRACTION_RULES");
                    bool dropping;
                    unsafe { dropping = !payload.IsNull; }

                    if (dropping && payload.IsDelivery())
                    {
                        int original;
                        unsafe { original = *(int*)payload.Data; }
                        var offset = i - original;
                        if (offset != 0 && original + offset >= 0)
                        {
                            rules.MoveItemToIndex(original, original + offset);
                            IpcProvider.SyncAllSettings();
                        }
                    }
                    ImGui.EndDragDropTarget();
                }
            }

            // Pattern
            ImGui.TableNextColumn();
            var patternText = string.IsNullOrWhiteSpace(rule.RegexPattern) ? "(no pattern)" : $"/{rule.RegexPattern}/";
            if (rule.Target != ExtractionTarget.FileName)
            {
                ImGui.TextColored(Style.Colors.Orange, $"[{TargetName(rule.Target)}]");
                ImGui.SameLine();
            }
            ImGui.Text(patternText);

            // Enabled toggle
            ImGui.TableNextColumn();
            var enabled = rule.Enabled;
            if (ImGui.Checkbox($"##EnabledRuleCheckbox", ref enabled))
            {
                rule.Enabled = enabled;
                IpcProvider.SyncAllSettings();
            }

            // Actions
            ImGui.TableNextColumn();
            if (ImUi.IconButton(FontAwesomeIcon.Edit, $"##EditRule_{i}", "Edit"))
            {
                BeginEditRule(i, rule);
                ImGui.OpenPopup("##EditRulePopup");
            }

            ImGui.SameLine();
            if (ImUi.IconButton(FontAwesomeIcon.TrashAlt, $"##DelRule_{i}", Language.common_tooltip_confirm))
            {
                if (ImGui.GetIO().KeyCtrl)
                {
                    rules.SafeRemoveAt(i);
                    IpcProvider.SyncAllSettings();
                    _testResults = null;
                    ImGui.PopID();
                    break;
                }
            }

            DrawEditRulePopup();
            ImGui.PopID();
        }

        ImGui.EndTable();
    }

    private void DrawEditRulePopup()
    {
        using var borderColor = ImRaii.PushColor(ImGuiCol.Border, Style.Components.TooltipBorderColor);
        using var popupBorder = ImRaii.PushStyle(ImGuiStyleVar.PopupBorderSize, 1f);
        ImGui.SetNextWindowSize(ImGuiHelpers.ScaledVector2(400, 0));
        using var popup = ImRaii.Popup("##EditRulePopup");
        if (!popup) return;

        var isNew = _editingIndex < 0;
        ImGui.Text(isNew ? "Add Import Rule" : "Edit Import Rule");
        ImGui.Separator();
        ImGuiHelpers.ScaledDummy(0, 2);

        // Field combo
        ImGui.Text("Field");
        var currentIdx = Array.IndexOf(FieldValues, _editField);
        ImGui.SetNextItemWidth(-1);
        if (ImGui.Combo("##EF", ref currentIdx, FieldNames, FieldNames.Length))
            _editField = FieldValues[currentIdx];

        ImGuiHelpers.ScaledDummy(0, 4);

        // Target combo
        ImGui.Text("Match against");
        ImUi.HelpMarker("""
            The text the pattern runs on.
            File name: the file name without extension and [ID] (default).
            Folder: the folder that holds the file, full directory path.
            Full path: folder and file name with extension.
            """);
        var targetIdx = Array.IndexOf(TargetValues, _editTarget);
        ImGui.SetNextItemWidth(-1);
        if (ImGui.Combo("##ET", ref targetIdx, TargetNames, TargetNames.Length))
            _editTarget = TargetValues[targetIdx];

        ImGuiHelpers.ScaledDummy(0, 4);

        // Label
        ImGui.Text("Label");
        ImUi.HelpMarker("Short description shown in the rules list. Optional.");
        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("##EL", "e.g. Artist before dash", ref _editLabel, 100);

        ImGuiHelpers.ScaledDummy(0, 4);

        // Pattern
        ImGui.Text("Regex Pattern");
        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("##EP", @"e.g. ^(.+?)\s*-", ref _editPattern, 300);
        if (!string.IsNullOrEmpty(_editPatternError))
        {
            ImGui.TextColored(Style.Colors.Red, _editPatternError);
        }

        ImGuiHelpers.ScaledDummy(0, 4);

        // Output format
        ImGui.Text("Output Format");
        ImUi.HelpMarker("Regex replacement: $1 = first capture group, $0 = full match.");
        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("##EO", "$1", ref _editOutputFormat, 50);

        ImGuiHelpers.ScaledDummy(0, 4);

        // Ignore case
        ImGui.Checkbox("Ignore Case##EIC", ref _editIgnoreCase);

        // Separator (Tags only)
        if (_editField == ExtractionField.Tags)
        {
            ImGuiHelpers.ScaledDummy(0, 4);
            ImGui.Text("Separator");
            ImUi.HelpMarker("Split the result into multiple tag names by this string. Leave empty for a single tag.");
            ImGui.SameLine();
            ImGui.SetNextItemWidth(-1);
            ImGui.InputTextWithHint("##ES", @"e.g. "","" or "" """, ref _editSeparator, 10);

            ImGuiHelpers.ScaledDummy(0, 4);
            ImGui.Text(Language.import_rules_unmapped);
            ImUi.HelpMarker(Language.import_rules_unmapped_help);
            var modes = UnmappedModeLabels();
            var modeIndex = (int)_editUnmapped;
            ImGui.SetNextItemWidth(-1);
            if (ImGui.Combo("##EUM", ref modeIndex, modes, modes.Length))
                _editUnmapped = (UnmappedTagMode)modeIndex;
        }

        // Sanitize
        ImGuiHelpers.ScaledDummy(0, 4);
        ImGui.Text("Sanitize Find");
        ImUi.HelpMarker("Optional regex find pattern applied to the captured value.");
        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("##ESN", @"e.g. \s*-\s*v\d+$", ref _editSanitizePattern, 200);
        if (!string.IsNullOrEmpty(_editSanitizePatternError))
        {
            ImGui.TextColored(Style.Colors.Red, _editSanitizePatternError);
        }

        ImGuiHelpers.ScaledDummy(0, 4);
        ImGui.Text("Sanitize Replace By");
        ImUi.HelpMarker("Replacement text for Sanitize Find. Leave empty to remove matches.");
        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("##ESR", @"e.g. "" """, ref _editSanitizeReplacement, 50);

        ImGuiHelpers.ScaledDummy(0, 6);
        ImGui.Separator();
        ImGuiHelpers.ScaledDummy(0, 4);

        var btnW = ImGuiHelpers.ScaledVector2(90, 0);
        if (ImGui.Button(isNew ? "Add##SR" : "Save##SR", btnW))
        {
            _editPatternError = string.Empty;
            _editSanitizePatternError = string.Empty;
            if (!ValidatePattern(_editPattern, out var err))
            {
                _editPatternError = err;
            }
            else if (!ValidateOptionalPattern(_editSanitizePattern, out var sanitizeErr))
            {
                _editSanitizePatternError = sanitizeErr;
            }
            else
            {
                CommitEditRule();
                ImGui.CloseCurrentPopup();
            }
        }

        ImGui.SameLine();
        if (ImGui.Button("Cancel##CR", btnW))
            ImGui.CloseCurrentPopup();
    }

    private void BeginAddRule()
    {
        _editingIndex = -1;
        _editField = ExtractionField.SongName;
        _editLabel = string.Empty;
        _editPattern = string.Empty;
        _editOutputFormat = "$1";
        _editIgnoreCase = true;
        _editSeparator = string.Empty;
        _editSanitizePattern = string.Empty;
        _editSanitizeReplacement = string.Empty;
        _editPatternError = string.Empty;
        _editSanitizePatternError = string.Empty;
        _editUnmapped = UnmappedTagMode.Create;
        _editTarget = ExtractionTarget.FileName;
    }

    private void BeginEditRule(int index, ExtractionRule rule)
    {
        _editingIndex = index;
        _editField = rule.Field;
        _editLabel = rule.Label ?? string.Empty;
        _editPattern = rule.RegexPattern ?? string.Empty;
        _editOutputFormat = rule.OutputFormat ?? "$1";
        _editIgnoreCase = rule.IgnoreCase;
        _editSeparator = rule.Separator ?? string.Empty;
        _editSanitizePattern = rule.SanitizePattern ?? string.Empty;
        _editSanitizeReplacement = rule.SanitizeReplacement ?? string.Empty;
        _editPatternError = string.Empty;
        _editSanitizePatternError = string.Empty;
        _editUnmapped = rule.UnmappedTags;
        _editTarget = rule.Target;
    }

    private void CommitEditRule()
    {
        var rules = Config.ExtractionRules;
        var separator = string.IsNullOrEmpty(_editSeparator) ? null : _editSeparator;
        var sanitize = string.IsNullOrEmpty(_editSanitizePattern) ? null : _editSanitizePattern.Trim();
        var sanitizeReplacement = string.IsNullOrEmpty(_editSanitizeReplacement) ? null : _editSanitizeReplacement;

        if (_editingIndex < 0)
        {
            rules.Add(new ExtractionRule
            {
                Field = _editField,
                Enabled = true,
                Label = _editLabel.Trim(),
                RegexPattern = _editPattern.Trim(),
                OutputFormat = _editOutputFormat.Trim(),
                IgnoreCase = _editIgnoreCase,
                Separator = separator,
                SanitizePattern = sanitize,
                SanitizeReplacement = sanitizeReplacement,
                UnmappedTags = _editUnmapped,
                Target = _editTarget,
            });
        }
        else
        {
            var rule = rules[_editingIndex];
            rule.Field = _editField;
            rule.Label = _editLabel.Trim();
            rule.RegexPattern = _editPattern.Trim();
            rule.OutputFormat = _editOutputFormat.Trim();
            rule.IgnoreCase = _editIgnoreCase;
            rule.Separator = separator;
            rule.SanitizePattern = sanitize;
            rule.SanitizeReplacement = sanitizeReplacement;
            rule.UnmappedTags = _editUnmapped;
            rule.Target = _editTarget;
        }

        IpcProvider.SyncAllSettings();
        _testResults = null;
    }

    private static bool ValidatePattern(string pattern, out string error)
    {
        if (string.IsNullOrWhiteSpace(pattern))
        {
            error = "Pattern cannot be empty.";
            return false;
        }

        try
        {
            _ = new Regex(pattern);
            error = string.Empty;
            return true;
        }
        catch (RegexParseException ex)
        {
            error = $"Invalid regex: {ex.Message}";
            return false;
        }
    }

    private static bool ValidateOptionalPattern(string pattern, out string error)
    {
        if (string.IsNullOrWhiteSpace(pattern))
        {
            error = string.Empty;
            return true;
        }

        try
        {
            _ = new Regex(pattern);
            error = string.Empty;
            return true;
        }
        catch (RegexParseException ex)
        {
            error = $"Invalid sanitize regex: {ex.Message}";
            return false;
        }
    }

    private void RunPreview()
    {
        _testResults = null;
        _testError = string.Empty;

        var rawInput = _testInput.Trim();
        if (string.IsNullOrWhiteSpace(rawInput))
        {
            _testError = "Enter a filename first.";
            _testResults = new();
            return;
        }

        // a path (with a folder) feeds the folder and full-path rules too
        var filePath = rawInput.IndexOfAny(['\\', '/']) >= 0 ? rawInput : null;
        var withoutExt = System.IO.Path.GetFileNameWithoutExtension(rawInput);
        var input = SongFileOperationHelper.CleanNameFromSyncId(
            string.IsNullOrEmpty(withoutExt) ? rawInput : withoutExt
        );

        var results = new List<(ExtractionField, string, string, Vector4?)>();

        try
        {
            foreach (var field in FieldValues)
            {
                var fieldRules = Config.ExtractionRules
                    .Where(r => r.Enabled && r.Field == field && !string.IsNullOrWhiteSpace(r.RegexPattern));

                if (field == ExtractionField.Tags)
                {
                    var context = TagMappingContext.Create(_tags, Config.TagMappings);
                    foreach (var tag in SongMetadataExtractor.ExtractTagValues(input, Config.ExtractionRules, context, filePath))
                    {
                        var label = string.IsNullOrWhiteSpace(tag.Rule.Label) ? tag.Rule.RegexPattern : tag.Rule.Label;
                        var (text, color) = tag.Outcome switch
                        {
                            TagValueOutcome.Mapped => ($"{tag.Value} -> {tag.Tag}  ({Language.import_rules_preview_mapped})", (Vector4?)Style.Colors.GrassGreen),
                            TagValueOutcome.Existing => ($"{tag.Tag}  ({Language.import_rules_preview_existing})", null),
                            TagValueOutcome.New => ($"{tag.Tag}  ({Language.import_rules_preview_new})", Style.Colors.Orange),
                            _ => ($"{tag.Value}  ({Language.import_rules_preview_ignored})", ImUi.MutedTextColor),
                        };
                        results.Add((ExtractionField.Tags, text, label, color));
                    }
                }
                else
                {
                    // first enabled rule that matches wins
                    foreach (var rule in fieldRules)
                    {
                        var m = SongMetadataExtractor.Match(input, filePath, rule);
                        if (!m.Success) continue;

                        var value = SongMetadataExtractor.Sanitize(m.Result(rule.OutputFormat ?? "$1"), rule);
                        var label = string.IsNullOrWhiteSpace(rule.Label) ? rule.RegexPattern : rule.Label;
                        results.Add((field, value, label, null));
                        break;
                    }
                }
            }
        }
        catch (Exception ex)
        {
            _testError = $"Error: {ex.Message}";
        }

        _testResults = results;
    }
}
