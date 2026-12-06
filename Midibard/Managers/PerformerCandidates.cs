using System.Collections.Generic;
using System.Linq;

using MidiBard.Extensions.Dalamud.Party;

namespace MidiBard.Managers;

/// <summary>A character that can be given a part: an ensemble track or a lyric line.</summary>
/// <param name="World">Empty for a configured character that is not in the party.</param>
internal readonly record struct PerformerCandidate(ulong Cid, string Name, string World, bool InParty)
{
    /// <summary>"Name·World", or the name alone when the world is unknown.</summary>
    public string DisplayName => string.IsNullOrEmpty(World) ? Name : $"{Name}·{World}";
}

/// <summary>
/// The characters to pick a performer from: the party members, plus (optionally) the characters configured in
/// the ensemble settings (<see cref="Configuration.EnsembleMemberConfigs"/> and their linked members), ordered
/// as configured. Shared by the ensemble track assignment and the lyrics editor.
/// </summary>
internal static class PerformerCandidates
{
    public static List<PerformerCandidate> Get(Configuration config, bool includeConfigured)
    {
        var partyCids = PartyWatcher.PartyMemberCIDs.ToHashSet();
        var list = DalamudApi.PartyList
            .Select(p => p.GetPartyMemberData())
            .Select(m => new PerformerCandidate(m.Cid, m.Name, m.World, true))
            .ToList();

        if (includeConfigured)
        {
            foreach (var (cid, name) in ConfiguredCharacters(config))
            {
                if (partyCids.Add(cid))
                    list.Add(new PerformerCandidate(cid, name, "", false));
            }
        }

        var order = ConfigOrder(config);
        return list
            .OrderBy(p => order.TryGetValue(p.Cid, out var idx) ? idx : int.MaxValue)
            .ToList();
    }

    private static IEnumerable<(ulong Cid, string Name)> ConfiguredCharacters(Configuration config)
        => config.EnsembleMemberConfigs.SelectMany(cfg =>
            new[] { (cfg.Cid, cfg.Name) }
                .Concat(cfg.LinkedEnsembleMembers?.Select(l => (l.Cid, l.Name)) ?? Enumerable.Empty<(ulong, string)>()));

    /// <summary>Each configured cid (linked members included) to the position of its member config.</summary>
    private static Dictionary<ulong, int> ConfigOrder(Configuration config)
    {
        var order = new Dictionary<ulong, int>();
        for (var i = 0; i < config.EnsembleMemberConfigs.Count; i++)
        {
            var cfg = config.EnsembleMemberConfigs[i];
            order.TryAdd(cfg.Cid, i);
            foreach (var linked in cfg.LinkedEnsembleMembers ?? Enumerable.Empty<EnsembleMember>())
                order.TryAdd(linked.Cid, i);
        }

        return order;
    }
}
