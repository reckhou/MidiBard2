using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace MidiBard.Managers;

/// <summary>
/// Edits of the default performer's track mapping (performer content id → track indices, 0-based) made in the
/// settings: tracks as text ("1, 3-5", 1-based), add and remove performers, swap two performers' tracks.
/// </summary>
internal static class DefaultPerformerEditing
{
    /// <summary>1-based track numbers, ranges collapsed: [0, 2, 3, 4] → "1, 3-5".</summary>
    public static string FormatTracks(IEnumerable<int> trackIndices)
    {
        var numbers = trackIndices.Where(i => i >= 0).Select(i => i + 1).Distinct().Order().ToList();
        var parts = new List<string>();
        for (var i = 0; i < numbers.Count; i++)
        {
            var start = numbers[i];
            while (i + 1 < numbers.Count && numbers[i + 1] == numbers[i] + 1)
                i++;
            parts.Add(start == numbers[i] ? start.ToString(CultureInfo.InvariantCulture) : $"{start}-{numbers[i]}");
        }

        return string.Join(", ", parts);
    }

    /// <summary>
    /// Parses 1-based track numbers and ranges separated by commas or spaces ("1, 3-5") into sorted 0-based
    /// indices. Numbers outside 1..<paramref name="maxTrack"/> and unreadable parts are ignored.
    /// </summary>
    public static List<int> ParseTracks(string text, int maxTrack = 100)
    {
        var result = new SortedSet<int>();
        foreach (var part in text.Split([',', ' ', ';'], StringSplitOptions.RemoveEmptyEntries))
        {
            var bounds = part.Split('-');
            if (bounds.Length > 2 || bounds.Any(string.IsNullOrEmpty) ||
                !int.TryParse(bounds[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var from))
                continue;

            var to = from;
            if (bounds.Length == 2 && !int.TryParse(bounds[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out to))
                continue;

            if (from > to) (from, to) = (to, from);
            for (var number = Math.Max(1, from); number <= Math.Min(maxTrack, to); number++)
                result.Add(number - 1);
        }

        return result.ToList();
    }

    /// <summary>Adds a performer with the first track nobody plays yet; false when already there.</summary>
    public static bool AddPerformer(Dictionary<ulong, List<int>> mapping, ulong cid)
    {
        if (cid == 0 || mapping.ContainsKey(cid))
            return false;

        var used = mapping.Values.SelectMany(t => t).ToHashSet();
        var track = 0;
        while (used.Contains(track))
            track++;
        mapping[cid] = [track];
        return true;
    }

    /// <summary>Swaps the tracks of two performers (one takes the other's place).</summary>
    public static void SwapTracks(Dictionary<ulong, List<int>> mapping, ulong first, ulong second)
    {
        if (first == second || !mapping.TryGetValue(first, out var firstTracks) || !mapping.TryGetValue(second, out var secondTracks))
            return;

        mapping[first] = secondTracks;
        mapping[second] = firstTracks;
    }

    /// <summary>
    /// The performers in display order: the ensemble members order first (linked members after their parent),
    /// then the others by their first track.
    /// </summary>
    public static List<ulong> OrderPerformers(Dictionary<ulong, List<int>> mapping, IEnumerable<ulong> memberOrder)
    {
        var ordered = memberOrder.Where(mapping.ContainsKey).Distinct().ToList();
        ordered.AddRange(mapping
            .Where(pair => !ordered.Contains(pair.Key))
            .OrderBy(pair => pair.Value.Count > 0 ? pair.Value.Min() : int.MaxValue)
            .Select(pair => pair.Key));
        return ordered;
    }
}
