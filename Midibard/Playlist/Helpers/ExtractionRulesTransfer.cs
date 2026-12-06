using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MidiBard.Playlist.Helpers;

/// <summary>
/// Converts import rules to and from JSON for copy/paste between builds and machines.
/// The JSON carries no type or assembly names, so ZuneBard and ZuneBardAlpha read each other's export.
/// </summary>
public static class ExtractionRulesTransfer
{
    private static readonly JsonSerializerOptions Options = new()
    {
        IncludeFields = true,
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        AllowTrailingCommas = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() },
    };

    public static string Export(IEnumerable<ExtractionRule> rules) =>
        JsonSerializer.Serialize(rules.ToList(), Options);

    /// <summary>
    /// Reads rules from <paramref name="json"/>: an array of rules, an object with an "ExtractionRules" array
    /// (e.g. the plugin config file), or the bare <c>"ExtractionRules": [...]</c> excerpt of that file.
    /// Enum values may be names or numbers; "$type" entries are ignored.
    /// </summary>
    public static bool TryImport(string? json, out List<ExtractionRule> rules, out string error)
    {
        rules = new List<ExtractionRule>();
        error = string.Empty;

        var text = json?.Trim() ?? string.Empty;
        if (text.Length == 0)
        {
            error = "Clipboard is empty.";
            return false;
        }

        // "ExtractionRules": [...] copied out of the config file: make it an object
        if (text.StartsWith('"'))
            text = "{" + text.TrimEnd(',', ' ', '\r', '\n', '\t') + "}";

        try
        {
            using var doc = JsonDocument.Parse(text, new JsonDocumentOptions
            {
                AllowTrailingCommas = true,
                CommentHandling = JsonCommentHandling.Skip,
            });

            var array = FindRulesArray(doc.RootElement);
            if (array is not { } rulesElement)
            {
                error = "No rules found: expected a JSON array of rules or an \"ExtractionRules\" array.";
                return false;
            }

            rules = rulesElement.Deserialize<List<ExtractionRule?>>(Options)?
                .Where(r => r != null)
                .Select(r => Normalize(r!))
                .ToList() ?? new List<ExtractionRule>();

            if (rules.Count == 0)
            {
                error = "No rules found in the clipboard.";
                return false;
            }

            return true;
        }
        catch (JsonException ex)
        {
            error = $"Invalid JSON: {ex.Message}";
            return false;
        }
    }

    private static JsonElement? FindRulesArray(JsonElement root)
    {
        if (root.ValueKind == JsonValueKind.Array)
            return root;

        if (root.ValueKind != JsonValueKind.Object)
            return null;

        foreach (var property in root.EnumerateObject())
        {
            if (string.Equals(property.Name, nameof(Configuration.ExtractionRules), StringComparison.OrdinalIgnoreCase)
                && property.Value.ValueKind == JsonValueKind.Array)
                return property.Value;
        }

        return null;
    }

    /// <summary>Missing strings become the defaults a new rule has, so the editor never sees null where it expects text.</summary>
    private static ExtractionRule Normalize(ExtractionRule rule)
    {
        rule.Label ??= string.Empty;
        rule.RegexPattern ??= string.Empty;
        rule.OutputFormat ??= "$1";
        return rule;
    }
}
