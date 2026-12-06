using MidiBard.Playlist;
using MidiBard.Playlist.Services;
using MidiBard.Tests.Infrastructure;

using Moq;

namespace MidiBard.Tests.Services;

public class TagServiceTests
{
    private readonly Mock<ITagRepository> _tagRepo;
    private readonly Mock<ISongRepository> _songRepo;
    private readonly TagService _service;

    public TagServiceTests()
    {
        DalamudTestSetup.Initialize();
        _tagRepo = new Mock<ITagRepository>();
        _songRepo = new Mock<ISongRepository>();
        _service = new TagService(_tagRepo.Object, _songRepo.Object);
    }

    // CreateAsync 

    [Fact]
    public async Task CreateAsync_ValidName_DelegatesToRepository()
    {
        var expected = new Tag { Id = 1, Name = "Rock" };
        _tagRepo.Setup(r => r.CreateAsync("Rock")).ReturnsAsync(expected);

        var result = await _service.CreateAsync("Rock");

        result.ShouldBe(expected);
        _tagRepo.Verify(r => r.CreateAsync("Rock"), Times.Once);
    }

    [Fact]
    public async Task CreateAsync_EmptyName_ReturnsNull()
    {
        var result = await _service.CreateAsync(string.Empty);

        result.ShouldBeNull();
        _tagRepo.Verify(r => r.CreateAsync(It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public async Task CreateAsync_WhitespaceName_ReturnsNull()
    {
        var result = await _service.CreateAsync("   ");

        result.ShouldBeNull();
    }

    // CreateOrGetAsync 

    [Fact]
    public async Task CreateOrGetAsync_DelegatesToRepository()
    {
        var tag = new Tag { Id = 2, Name = "Jazz" };
        _tagRepo.Setup(r => r.CreateOrGetAsync("Jazz")).ReturnsAsync(tag);

        var result = await _service.CreateOrGetAsync("Jazz");

        result.ShouldBe(tag);
    }

    // GetByIdAsync 

    [Fact]
    public async Task GetByIdAsync_DelegatesToRepository()
    {
        var tag = new Tag { Id = 5, Name = "Pop" };
        _tagRepo.Setup(r => r.GetByIdAsync(5)).ReturnsAsync(tag);

        var result = await _service.GetByIdAsync(5);

        result.ShouldBe(tag);
    }

    // GetAllAsync 

    [Fact]
    public async Task GetAllAsync_DelegatesToRepository()
    {
        var tags = new List<Tag> { new() { Id = 1, Name = "A" }, new() { Id = 2, Name = "B" } };
        _tagRepo.Setup(r => r.GetAllAsync()).ReturnsAsync(tags);

        var result = await _service.GetAllAsync();

        result.Count.ShouldBe(2);
    }

    // DeleteAsync (cascade) 

    [Fact]
    public async Task DeleteAsync_RemovesTagFromAffectedSongsAndDeletesTag()
    {
        var tagId = 10;
        var tag = new Tag { Id = tagId, Name = "OldTag" };
        var songs = new List<Song>
        {
            new() { Id = 1, Tags = new List<Tag> { tag } },
            new() { Id = 2, Tags = new List<Tag> { new() { Id = 20, Name = "Other" } } },
            new() { Id = 3, Tags = new List<Tag> { tag } },
        };

        _tagRepo.Setup(r => r.GetByIdAsync(tagId)).ReturnsAsync(tag);
        _songRepo.Setup(r => r.GetAllSongsAsync()).ReturnsAsync(songs);
        List<Song>? saved = null;
        _songRepo.Setup(r => r.BulkUpdateAsync(It.IsAny<IEnumerable<Song>>()))
            .Callback<IEnumerable<Song>>(s => saved = s.ToList())
            .ReturnsAsync(2);
        _tagRepo.Setup(r => r.DeleteAsync(tagId)).Returns(Task.CompletedTask);

        var result = await _service.DeleteAsync(tagId);

        result.ShouldBeTrue();
        songs[0].Tags.ShouldNotContain(t => t.Id == tagId);
        songs[2].Tags.ShouldNotContain(t => t.Id == tagId);
        songs[1].Tags.ShouldContain(t => t.Id == 20);

        // one bulk save with only the songs that had the tag
        saved.ShouldNotBeNull().Select(s => s.Id).ShouldBe([1, 3]);
        _songRepo.Verify(r => r.BulkUpdateAsync(It.IsAny<IEnumerable<Song>>()), Times.Once);
        _songRepo.Verify(r => r.UpdateAsync(It.IsAny<Song>()), Times.Never);
        _tagRepo.Verify(r => r.DeleteAsync(tagId), Times.Once);
    }

    [Fact]
    public async Task DeleteManyAsync_ReadsSongsOnceAndSavesThemInOneBulkUpdate()
    {
        var songs = new List<Song>
        {
            new() { Id = 1, Tags = new List<Tag> { new() { Id = 10, Name = "A" }, new() { Id = 11, Name = "B" } } },
            new() { Id = 2, Tags = new List<Tag> { new() { Id = 20, Name = "Other" } } },
            new() { Id = 3, Tags = new List<Tag> { new() { Id = 11, Name = "B" } } },
        };

        _songRepo.Setup(r => r.GetAllSongsAsync()).ReturnsAsync(songs);
        _songRepo.Setup(r => r.BulkUpdateAsync(It.IsAny<IEnumerable<Song>>())).ReturnsAsync(2);
        _tagRepo.Setup(r => r.DeleteAsync(It.IsAny<int>())).Returns(Task.CompletedTask);

        var changed = await _service.DeleteManyAsync([10, 11]);

        changed.ShouldBe(2);
        songs[0].Tags.ShouldBeEmpty();
        songs[2].Tags.ShouldBeEmpty();
        songs[1].Tags.ShouldHaveSingleItem().Id.ShouldBe(20);
        _songRepo.Verify(r => r.GetAllSongsAsync(), Times.Once);
        _songRepo.Verify(r => r.BulkUpdateAsync(It.IsAny<IEnumerable<Song>>()), Times.Once);
        _tagRepo.Verify(r => r.DeleteAsync(10), Times.Once);
        _tagRepo.Verify(r => r.DeleteAsync(11), Times.Once);
    }

    [Fact]
    public async Task DeleteAsync_TagNotFound_ReturnsFalse()
    {
        _tagRepo.Setup(r => r.GetByIdAsync(999)).ReturnsAsync((Tag?)null);

        var result = await _service.DeleteAsync(999);

        result.ShouldBeFalse();
        _tagRepo.Verify(r => r.DeleteAsync(It.IsAny<int>()), Times.Never);
    }

    [Fact]
    public async Task DeleteAsync_NoSongsWithTag_StillDeletesTag()
    {
        var tag = new Tag { Id = 7, Name = "Unused" };
        _tagRepo.Setup(r => r.GetByIdAsync(7)).ReturnsAsync(tag);
        _songRepo.Setup(r => r.GetAllSongsAsync()).ReturnsAsync(new List<Song>());
        _tagRepo.Setup(r => r.DeleteAsync(7)).Returns(Task.CompletedTask);

        var result = await _service.DeleteAsync(7);

        result.ShouldBeTrue();
        _tagRepo.Verify(r => r.DeleteAsync(7), Times.Once);
    }

    // GetSongCountsAsync

    [Fact]
    public async Task GetSongCountsAsync_CountsSongsPerTag()
    {
        _songRepo.Setup(r => r.GetAllSongsAsync()).ReturnsAsync(new List<Song>
        {
            new() { Id = 1, Tags = [new Tag { Id = 1 }, new Tag { Id = 2 }] },
            new() { Id = 2, Tags = [new Tag { Id = 1 }] },
            new() { Id = 3, Tags = [] },
        });

        var counts = await _service.GetSongCountsAsync();

        counts[1].ShouldBe(2);
        counts[2].ShouldBe(1);
        counts.ContainsKey(3).ShouldBeFalse();
    }

    // MergeAsync

    [Fact]
    public async Task MergeAsync_MovesSongsToTargetAndDeletesSources()
    {
        var target = new Tag { Id = 1, Name = "Rock" };
        var onlySource = new Song { Id = 10, Tags = [new Tag { Id = 2, Name = "Rock Old" }] };
        var both = new Song { Id = 11, Tags = [new Tag { Id = 1, Name = "Rock" }, new Tag { Id = 2, Name = "Rock Old" }] };
        var other = new Song { Id = 12, Tags = [new Tag { Id = 3, Name = "Jazz" }] };
        _tagRepo.Setup(r => r.GetByIdAsync(1)).ReturnsAsync(target);
        _songRepo.Setup(r => r.GetAllSongsAsync()).ReturnsAsync(new List<Song> { onlySource, both, other });
        List<Song>? updated = null;
        _songRepo.Setup(r => r.BulkUpdateAsync(It.IsAny<IEnumerable<Song>>()))
            .Callback<IEnumerable<Song>>(s => updated = s.ToList())
            .ReturnsAsync(2);

        var result = await _service.MergeAsync([2], 1);

        result.ShouldBe(2);
        updated.ShouldNotBeNull();
        updated.Select(s => s.Id).ShouldBe([10, 11], ignoreOrder: true);
        onlySource.Tags.Select(t => t.Id).ShouldBe([1]);
        both.Tags.Select(t => t.Id).ShouldBe([1]);
        other.Tags.Select(t => t.Id).ShouldBe([3]);
        _tagRepo.Verify(r => r.DeleteAsync(2), Times.Once);
        _tagRepo.Verify(r => r.DeleteAsync(1), Times.Never);
    }

    [Fact]
    public async Task MergeAsync_TargetAmongSources_IsKept()
    {
        _tagRepo.Setup(r => r.GetByIdAsync(1)).ReturnsAsync(new Tag { Id = 1, Name = "Rock" });

        var result = await _service.MergeAsync([1], 1);

        result.ShouldBe(0);
        _tagRepo.Verify(r => r.DeleteAsync(It.IsAny<int>()), Times.Never);
    }

    [Fact]
    public async Task MergeAsync_MissingTarget_ReturnsNull()
    {
        _tagRepo.Setup(r => r.GetByIdAsync(9)).ReturnsAsync((Tag?)null);

        var result = await _service.MergeAsync([2], 9);

        result.ShouldBeNull();
        _tagRepo.Verify(r => r.DeleteAsync(It.IsAny<int>()), Times.Never);
    }
}
