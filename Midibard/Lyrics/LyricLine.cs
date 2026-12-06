using System;
using System.Collections.Generic;
using System.Linq;

namespace MidiBard.Util.Lyrics;

/// <summary>
/// The text of an .lrc line: <c>Performers:lyric</c>, performers comma separated, or just <c>lyric</c>
/// (posted by the party leader, or by the player when not in a party). A line that starts with
/// <c>:</c> has no performers even if its lyric holds a colon (<c>:Note: text</c> posts "Note: text").
/// </summary>
public static class LyricLine
{
    /// <summary>Splits the line into its performers (trimmed, none empty) and the lyric to post.</summary>
    public static (string[] Performers, string Lyric) Split(string? line)
    {
        line ??= "";
        if (line.StartsWith(':'))
            return (Array.Empty<string>(), line[1..]);

        var colon = line.IndexOf(':');
        if (colon <= 0 || colon == line.Length - 1)
            return (Array.Empty<string>(), line);

        var performers = line[..colon].Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        return performers.Length == 0
            ? (Array.Empty<string>(), line)
            : (performers, line[(colon + 1)..]);
    }

    /// <summary>The line for <paramref name="performers"/> (comma separated) and <paramref name="lyric"/>; the inverse of <see cref="Split"/>.</summary>
    public static string Join(string? performers, string? lyric)
    {
        lyric ??= "";
        var names = (performers ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (names.Length > 0)
            return $"{string.Join(",", names)}:{lyric}";

        // keep a colon in the lyric from reading as a performer prefix
        return Split(lyric).Performers.Length > 0 || lyric.StartsWith(':') ? ":" + lyric : lyric;
    }

    /// <summary>
    /// True when <paramref name="performer"/>, as written in the .lrc, names <paramref name="characterName"/>:
    /// the full name or one of its words, case ignored, without the <c>@World</c> suffix.
    /// </summary>
    public static bool NamesCharacter(string performer, string? characterName)
    {
        if (string.IsNullOrWhiteSpace(characterName)) return false;
        var name = StripWorld(performer).Trim();
        if (name.Length == 0) return false;

        var character = StripWorld(characterName).Trim();
        return string.Equals(name, character, StringComparison.OrdinalIgnoreCase)
            || character.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Any(word => string.Equals(word, name, StringComparison.OrdinalIgnoreCase));
    }

    public static bool NamesCharacter(IEnumerable<string> performers, string? characterName)
        => performers.Any(p => NamesCharacter(p, characterName));

    /// <summary>
    /// True when this character posts a line for <paramref name="performers"/>. Like the ensemble track assignment,
    /// a line for a configured member (<see cref="EnsembleMemberConfig"/>) is posted by that member when in the
    /// party, otherwise by the first of its linked members in the party: one character posts it, never two.
    /// </summary>
    /// <param name="partyCids">Content ids of the party; empty when not in a party.</param>
    public static bool ShouldPost(IEnumerable<string> performers, string? characterName, ulong characterCid,
        IReadOnlyList<EnsembleMemberConfig>? members, IReadOnlyCollection<ulong> partyCids)
    {
        foreach (var performer in performers)
        {
            var member = FindMember(performer, members);
            if (member is null || partyCids.Count == 0)
            {
                // not a configured member, or not in a party: the named character posts it
                if (NamesCharacter(performer, characterName)) return true;
                continue;
            }

            var poster = ResolvePoster(member, partyCids);
            if (poster is null)
            {
                if (NamesCharacter(performer, characterName)) return true;
            }
            else if (poster.Value == characterCid)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The configured member <paramref name="performer"/> names (main character only, as the ensemble assigns), or null.</summary>
    public static EnsembleMemberConfig? FindMember(string performer, IReadOnlyList<EnsembleMemberConfig>? members)
        => members?.FirstOrDefault(m => !string.IsNullOrWhiteSpace(m.Name) && NamesCharacter(performer, m.Name));

    /// <summary>Who posts for <paramref name="member"/>: itself when in the party, else the first linked member in the party.</summary>
    public static ulong? ResolvePoster(EnsembleMemberConfig member, IReadOnlyCollection<ulong> partyCids)
    {
        if (partyCids.Contains(member.Cid)) return member.Cid;
        var linked = member.LinkedEnsembleMembers?.FirstOrDefault(l => partyCids.Contains(l.Cid));
        return linked?.Cid;
    }

    private static string StripWorld(string name)
    {
        var at = name.IndexOf('@');
        return at >= 0 ? name[..at] : name;
    }
}
