using System;
using System.Collections.Generic;

using MidiBard.Util.Lyrics;

namespace MidiBard.Tests.Lyrics;

public class LyricPostersTests
{
    private const ulong AliceCid = 1, AliceAltCid = 2, AliceAlt2Cid = 3, BobCid = 4;

    private static readonly List<EnsembleMemberConfig> Members =
    [
        new()
        {
            Cid = AliceCid,
            Name = "Alice Smith",
            LinkedEnsembleMembers =
            [
                new EnsembleMember { Cid = AliceAltCid, Name = "Alt One" },
                new EnsembleMember { Cid = AliceAlt2Cid, Name = "Alt Two" },
            ],
        },
    ];

    private static bool Posts(string performer, string me, ulong myCid, params ulong[] party)
        => LyricLine.ShouldPost([performer], me, myCid, Members, party);

    [Fact]
    public void MainMemberInParty_PostsItself_LinkedDoNot()
    {
        Posts("Alice", "Alice Smith", AliceCid, AliceCid, AliceAltCid).ShouldBeTrue();
        Posts("Alice", "Alt One", AliceAltCid, AliceCid, AliceAltCid).ShouldBeFalse();
    }

    [Fact]
    public void MainMemberAbsent_FirstLinkedInPartyPosts()
    {
        Posts("Alice", "Alt One", AliceAltCid, AliceAltCid, AliceAlt2Cid, BobCid).ShouldBeTrue();
        Posts("Alice", "Alt Two", AliceAlt2Cid, AliceAltCid, AliceAlt2Cid, BobCid).ShouldBeFalse();
        Posts("Alice", "Alt Two", AliceAlt2Cid, AliceAlt2Cid, BobCid).ShouldBeTrue();
    }

    [Fact]
    public void NobodyOfTheGroupInParty_FallsBackToTheName()
    {
        Posts("Alice", "Bob Jones", BobCid, BobCid).ShouldBeFalse();
    }

    [Fact]
    public void NotInParty_TheNamedCharacterPosts()
    {
        Posts("Alice", "Alice Smith", AliceCid).ShouldBeTrue();
        Posts("Alice", "Alt One", AliceAltCid).ShouldBeFalse();
    }

    [Fact]
    public void NotAConfiguredMember_MatchesTheName()
    {
        Posts("Bob", "Bob Jones", BobCid, BobCid, AliceCid).ShouldBeTrue();
        Posts("Bob", "Alice Smith", AliceCid, BobCid, AliceCid).ShouldBeFalse();
    }
}
