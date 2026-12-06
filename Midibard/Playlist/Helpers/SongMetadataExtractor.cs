using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace MidiBard.Playlist.Helpers;

public record SongMetadata
{
    public string? SongName { get; init; }
    public string? Artist { get; init; }
    public int? ReleaseYear { get; init; }
    public int? Rating { get; init; }
    public string? Comments { get; init; }
    public List<string> Tags { get; init; } = new();
}

/// <summary>What happened to one value extracted by a Tags rule.</summary>
public enum TagValueOutcome
{
    /// <summary>A tag mapping turned the value into an existing tag.</summary>
    Mapped,
    /// <summary>The value is the name of an existing tag.</summary>
    Existing,
    /// <summary>The value becomes a new tag.</summary>
    New,
    /// <summary>The value is dropped (unmapped, and the rule does not create or match tags).</summary>
    Ignored,
}

/// <param name="Value">The value the rule extracted.</param>
/// <param name="Tag">The tag name it becomes, or null when ignored.</param>
public sealed record TagValueResult(string Value, string? Tag, TagValueOutcome Outcome, ExtractionRule Rule);

/// <summary>
/// The registered tags and the tag mappings, resolved for extraction:
/// mapped values by extracted value, and the names of the existing tags (both case-insensitive).
/// </summary>
public sealed class TagMappingContext
{
    public static readonly TagMappingContext Empty = new(new Dictionary<string, string>(), new HashSet<string>(StringComparer.OrdinalIgnoreCase));

    private readonly IReadOnlyDictionary<string, string> _mappedTagNames;
    private readonly HashSet<string> _existingTagNames;

    private TagMappingContext(IReadOnlyDictionary<string, string> mappedTagNames, HashSet<string> existingTagNames)
    {
        _mappedTagNames = mappedTagNames;
        _existingTagNames = existingTagNames;
    }

    /// <summary>
    /// Builds the context from the registered tags and the mappings. Disabled mappings and mappings whose tag
    /// no longer exists are skipped; when a value is mapped twice, the first mapping wins.
    /// </summary>
    public static TagMappingContext Create(IEnumerable<Tag> tags, IEnumerable<TagMapping>? mappings)
    {
        var tagList = tags.Where(t => !string.IsNullOrWhiteSpace(t.Name)).ToList();
        var namesById = tagList.GroupBy(t => t.Id).ToDictionary(g => g.Key, g => g.First().Name);
        var existing = new HashSet<string>(tagList.Select(t => t.Name), StringComparer.OrdinalIgnoreCase);

        var mapped = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var mapping in mappings ?? [])
        {
            var value = mapping.Value?.Trim();
            if (!mapping.Enabled || string.IsNullOrEmpty(value) || !namesById.TryGetValue(mapping.TagId, out var name))
                continue;
            mapped.TryAdd(value, name);
        }

        return new TagMappingContext(mapped, existing);
    }

    public bool TryGetMappedTag(string value, out string tagName) => _mappedTagNames.TryGetValue(value, out tagName!);

    /// <summary>The registered tag name matching <paramref name="value"/> (case-insensitive), or null.</summary>
    public string? FindExistingTag(string value) =>
        _existingTagNames.TryGetValue(value, out var actual) ? actual : null;
}

public static class SongMetadataExtractor
{
    /// <summary>
    /// Extracts the song fields from a file name with the import rules.
    /// Without <paramref name="tagContext"/>, tag values are used as they are (no mapping, every value creates a tag).
    /// <paramref name="filePath"/> is the song's full path, for rules whose <see cref="ExtractionRule.Target"/> is
    /// the folder or the full path; without it, folder rules match nothing and full-path rules see the file name.
    /// </summary>
    public static SongMetadata Extract(string filename, IEnumerable<ExtractionRule> rules, TagMappingContext? tagContext = null, string? filePath = null)
    {
        string? songName = null;
        string? artist = null;
        int? releaseYear = null;
        int? rating = null;
        string? comments = null;

        var activeRules = ActiveRules(rules);

        foreach (ExtractionField field in Enum.GetValues<ExtractionField>())
        {
            if (field == ExtractionField.Tags)
                continue;

            // First match wins for scalar fields
            foreach (var rule in activeRules.Where(r => r.Field == field))
            {
                var m = Match(filename, filePath, rule);
                if (!m.Success) continue;

                var value = Sanitize(m.Result(rule.OutputFormat ?? "$1"), rule);
                if (string.IsNullOrWhiteSpace(value)) continue;

                switch (field)
                {
                    case ExtractionField.SongName:
                        songName = value;
                        break;
                    case ExtractionField.Artist:
                        artist = value;
                        break;
                    case ExtractionField.ReleaseYear:
                        if (int.TryParse(value, out var year)) releaseYear = year;
                        break;
                    case ExtractionField.Rating:
                        if (int.TryParse(value, out var r) && r >= 0 && r <= 5) rating = r;
                        break;
                    case ExtractionField.Comments:
                        comments = value;
                        break;
                }
                break; // first match wins
            }
        }

        var tags = ExtractTagValues(filename, activeRules, tagContext, filePath)
            .Where(r => r.Tag != null)
            .Select(r => r.Tag!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new SongMetadata
        {
            SongName = songName,
            Artist = artist,
            ReleaseYear = releaseYear,
            Rating = rating,
            Comments = comments,
            Tags = tags,
        };
    }

    /// <summary>
    /// Every value the enabled Tags rules extract from <paramref name="filename"/>, in rule order,
    /// with the tag it becomes after the mappings and the rule's <see cref="ExtractionRule.UnmappedTags"/> mode.
    /// See <see cref="Extract"/> for <paramref name="filePath"/>.
    /// </summary>
    public static List<TagValueResult> ExtractTagValues(string filename, IEnumerable<ExtractionRule> rules, TagMappingContext? tagContext = null, string? filePath = null)
    {
        var results = new List<TagValueResult>();
        foreach (var rule in ActiveRules(rules).Where(r => r.Field == ExtractionField.Tags))
        {
            var m = Match(filename, filePath, rule);
            if (!m.Success) continue;

            var raw = Sanitize(m.Result(rule.OutputFormat ?? "$1"), rule);
            if (string.IsNullOrEmpty(raw)) continue;

            var values = string.IsNullOrEmpty(rule.Separator)
                ? [raw]
                : raw.Split(rule.Separator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

            foreach (var value in values.Where(v => v.Length > 0))
                results.Add(Resolve(value, rule, tagContext));
        }

        return results;
    }

    private static TagValueResult Resolve(string value, ExtractionRule rule, TagMappingContext? tagContext)
    {
        if (tagContext == null)
            return new TagValueResult(value, value, TagValueOutcome.New, rule);

        if (tagContext.TryGetMappedTag(value, out var mapped))
            return new TagValueResult(value, mapped, TagValueOutcome.Mapped, rule);

        var existing = tagContext.FindExistingTag(value);
        return rule.UnmappedTags switch
        {
            UnmappedTagMode.Ignore => new TagValueResult(value, null, TagValueOutcome.Ignored, rule),
            _ when existing != null => new TagValueResult(value, existing, TagValueOutcome.Existing, rule),
            UnmappedTagMode.ExistingOnly => new TagValueResult(value, null, TagValueOutcome.Ignored, rule),
            _ => new TagValueResult(value, value, TagValueOutcome.New, rule),
        };
    }

    private static List<ExtractionRule> ActiveRules(IEnumerable<ExtractionRule> rules) =>
        rules.Where(r => r.Enabled && !string.IsNullOrWhiteSpace(r.RegexPattern)).ToList();

    /// <summary>Runs the rule on its target text: the file name, the folder or the full path.</summary>
    public static Match Match(string filename, string? filePath, ExtractionRule rule) =>
        Regex.Match(TargetText(filename, filePath, rule.Target), rule.RegexPattern,
            rule.IgnoreCase ? RegexOptions.IgnoreCase : RegexOptions.None);

    /// <summary>
    /// The text a rule with <paramref name="target"/> runs on. Without a path, the folder is empty
    /// and the full path falls back to the file name.
    /// </summary>
    public static string TargetText(string filename, string? filePath, ExtractionTarget target) => target switch
    {
        ExtractionTarget.Folder => string.IsNullOrEmpty(filePath) ? string.Empty : Path.GetDirectoryName(filePath) ?? string.Empty,
        ExtractionTarget.FullPath => string.IsNullOrEmpty(filePath) ? filename : filePath,
        _ => filename,
    };

    internal static string Sanitize(string value, ExtractionRule rule)
    {
        if (!string.IsNullOrEmpty(rule.SanitizePattern))
        {
            var opts = rule.IgnoreCase ? RegexOptions.IgnoreCase : RegexOptions.None;
            var replacement = rule.SanitizeReplacement ?? string.Empty;
            value = Regex.Replace(value, rule.SanitizePattern, replacement, opts);
        }
        return value.Trim();
    }
}
