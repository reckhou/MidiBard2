using System.Collections.Generic;
using System.Threading.Tasks;

namespace MidiBard.Playlist.Services;

/// <summary>
/// Service interface for managing tags.
/// </summary>
public interface ITagService
{
    Task<Tag?> GetByIdAsync(int id);
    Task<Tag?> GetByNameAsync(string name);
    Task<List<Tag>> GetAllAsync();
    Task<Tag?> CreateAsync(string name);
    Task<Tag?> CreateOrGetAsync(string name);
    Task<bool> UpdateAsync(Tag tag);
    Task<bool> DeleteAsync(int tagId);

    /// <summary>Number of songs using each tag, by tag id. Tags no song uses are missing from the result.</summary>
    Task<Dictionary<int, int>> GetSongCountsAsync();

    /// <summary>
    /// Moves the songs of the source tags to the target tag, then deletes the source tags.
    /// Returns the number of songs changed, or null when it failed.
    /// </summary>
    Task<int?> MergeAsync(IReadOnlyCollection<int> sourceTagIds, int targetTagId);
}
