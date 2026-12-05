using System;
using System.Collections.Generic;
using System.Linq;

using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.ImGuiNotification;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

namespace MidiBard;

/// <summary>
/// Every "/midibard" slash command, read from the command registry, with buttons to copy or run it.
/// Commands that take arguments get an input; running one goes through the game's command handler,
/// exactly like typing it in chat.
/// </summary>
internal sealed class SlashCommandsSettingsWidget : Widget
{
    private readonly PluginCommandManager _commands;
    private readonly Dictionary<string, string> _arguments = new();
    private string _filter = string.Empty;

    public SlashCommandsSettingsWidget(PluginCommandManager commands)
    {
        _commands = commands;
    }

    public override string? Subtitle => "Copy a command for a macro, or run it here.";

    public override void Draw()
    {
        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("##SlashCommandFilter", "Search commands...", ref _filter, 128);
        ImGui.Spacing();

        if (Matches(PluginCommandManager.Root, "Toggle the main window", [PluginCommandManager.RootAlias]))
        {
            using (ImUi.Card(PluginCommandManager.Root, FontAwesomeIcon.Terminal))
            {
                using var table = ImRaii.Table("##SlashCommandsMain", 4, TableFlags);
                if (table)
                {
                    SetupColumns();
                    DrawRow(PluginCommandManager.Root, PluginCommandManager.Root, "Toggle the main window",
                        [PluginCommandManager.RootAlias], takesArguments: false, requiredArguments: 0);
                }
            }
        }

        foreach (var group in _commands.Groups)
        {
            var rows = group.Commands.SelectMany(Flatten).Where(c => Matches(c.Path, c.Description, c.Aliases)).ToList();
            if (rows.Count == 0)
                continue;

            using (ImUi.Card(group.Title, FontAwesomeIcon.Terminal, trailing: rows.Count.ToString()))
            {
                using var table = ImRaii.Table($"##SlashCommands{group.Title}", 4, TableFlags);
                if (!table)
                    continue;

                SetupColumns();

                foreach (var command in rows)
                {
                    DrawRow(command.Path, command.Usage, command.Description, command.Aliases,
                        takesArguments: command.RequiredArgs > 0 || command.HasCustomUsage,
                        requiredArguments: command.RequiredArgs);
                }
            }
        }
    }

    private static IEnumerable<Subcommand> Flatten(Subcommand command) =>
        new[] { command }.Concat(command.Children.Values.Distinct().SelectMany(Flatten));

    private bool Matches(string path, string? description, IReadOnlyList<string> aliases) =>
        _filter.Length == 0 ||
        path.Contains(_filter, StringComparison.OrdinalIgnoreCase) ||
        (description?.Contains(_filter, StringComparison.OrdinalIgnoreCase) ?? false) ||
        aliases.Any(a => a.Contains(_filter, StringComparison.OrdinalIgnoreCase));

    private const ImGuiTableFlags TableFlags = ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.SizingFixedFit;

    private static void SetupColumns()
    {
        {
            ImGui.TableSetupColumn("Command", ImGuiTableColumnFlags.WidthFixed, 200 * ImGuiHelpers.GlobalScale);
            ImGui.TableSetupColumn("Description", ImGuiTableColumnFlags.WidthStretch);
            ImGui.TableSetupColumn("Arguments", ImGuiTableColumnFlags.WidthFixed, 120 * ImGuiHelpers.GlobalScale);
            ImGui.TableSetupColumn("Actions", ImGuiTableColumnFlags.WidthFixed, (ImUi.GetIconButtonWidth(FontAwesomeIcon.Copy) + ImUi.GetIconButtonWidth(FontAwesomeIcon.Play)) + ImGui.GetStyle().ItemSpacing.X);
        }
    }

    private void DrawRow(string path, string usage, string? description, IReadOnlyList<string> aliases, bool takesArguments, int requiredArguments)
    {
        using var id = ImRaii.PushId(path);
        ImGui.TableNextRow();

        ImGui.TableNextColumn();
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted(path);
        if (usage != path)
            ImUi.ToolTip(usage);

        ImGui.TableNextColumn();
        ImGui.AlignTextToFramePadding();
        ImGui.TextWrapped(string.IsNullOrEmpty(description) ? "-" : description);
        if (aliases.Count > 0)
            ImUi.TextMuted($"aliases: {string.Join(", ", aliases)}");

        ImGui.TableNextColumn();
        var arguments = string.Empty;
        if (takesArguments)
        {
            _arguments.TryGetValue(path, out var current);
            arguments = current ?? string.Empty;
            ImGui.SetNextItemWidth(-1);
            if (ImGui.InputTextWithHint("##Args", ArgumentsHint(path, usage), ref arguments, 256))
                _arguments[path] = arguments;
            ImUi.ToolTip(usage);
        }

        var text = arguments.Trim().Length > 0 ? $"{path} {arguments.Trim()}" : path;

        ImGui.TableNextColumn();
        if (ImUi.IconButton(FontAwesomeIcon.Copy, "##Copy", $"Copy \"{text}\""))
        {
            ImGui.SetClipboardText(text);
            DalamudApi.ShowNotification($"Copied {text}", NotificationType.Info, 3000);
        }

        ImGui.SameLine();
        var missingArguments = requiredArguments > 0 && arguments.Trim().Length == 0;
        using (ImRaii.Disabled(missingArguments))
        {
            if (ImUi.IconButton(FontAwesomeIcon.Play, "##Run", missingArguments ? $"Needs arguments: {usage}" : $"Run \"{text}\""))
                DalamudApi.CommandManager.ProcessCommand(text);
        }
    }

    // "/midibard transpose <+/-semitones | set <semitones>>" -> "<+/-semitones | set <semitones>>"
    private static string ArgumentsHint(string path, string usage) =>
        usage.StartsWith(path, StringComparison.Ordinal) && usage.Length > path.Length
            ? usage[path.Length..].Trim()
            : "arguments";
}
