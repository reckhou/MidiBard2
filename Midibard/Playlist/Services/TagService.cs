using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace MidiBard.Playlist.Services;

/// <summary>
/// Service for managing tags globally with cascading cleanup.
/// </summary>
public class TagService : ITagService
{
    private readonly ITagRepository _tagRepository;
    private readonly ISongRepository _songRepository;

    public TagService(
        ITagRepository tagRepository,
        ISongRepository songRepository)
    {
        ArgumentNullException.ThrowIfNull(tagRepository);
        ArgumentNullException.ThrowIfNull(songRepository);

        _tagRepository = tagRepository;
        _songRepository = songRepository;
    }

    public async Task<Tag?> GetByIdAsync(int id)
    {
        try
        {
            return await _tagRepository.GetByIdAsync(id);
        }
        catch (Exception ex)
        {
            DalamudApi.PluginLog.Error(ex, $"[TagService] Error getting tag {id}");
            return null;
        }
    }

    public async Task<Tag?> GetByNameAsync(string name)
    {
        try
        {
            return await _tagRepository.GetByNameAsync(name);
        }
        catch (Exception ex)
        {
            DalamudApi.PluginLog.Error(ex, $"[TagService] Error getting tag by name {name}");
            return null;
        }
    }

    public async Task<List<Tag>> GetAllAsync()
    {
        try
        {
            return await _tagRepository.GetAllAsync();
        }
        catch (Exception ex)
        {
            DalamudApi.PluginLog.Error(ex, "[TagService] Error getting all tags");
            return new List<Tag>();
        }
    }

    public async Task<Tag?> CreateAsync(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            DalamudApi.PluginLog.Warning("[TagService] Cannot create tag with empty name");
            return null;
        }

        try
        {
            return await _tagRepository.CreateAsync(name);
        }
        catch (Exception ex)
        {
            DalamudApi.PluginLog.Error(ex, $"[TagService] Error creating tag {name}");
            return null;
        }
    }

    public async Task<Tag?> CreateOrGetAsync(string name)
    {
        try
        {
            return await _tagRepository.CreateOrGetAsync(name);
        }
        catch (Exception ex)
        {
            DalamudApi.PluginLog.Error(ex, $"[TagService] Error creating or getting tag {name}");
            return null;
        }
    }

    public async Task<bool> UpdateAsync(Tag tag)
    {
        if (tag == null)
        {
            DalamudApi.PluginLog.Warning("[TagService] Cannot update null tag");
            return false;
        }

        try
        {
            await _tagRepository.UpdateAsync(tag);
            return true;
        }
        catch (Exception ex)
        {
            DalamudApi.PluginLog.Error(ex, $"[TagService] Error updating tag {tag.Id}");
            return false;
        }
    }

    /// <summary>Deletes a tag and removes it from every song that has it. See <see cref="DeleteManyAsync"/>.</summary>
    public async Task<bool> DeleteAsync(int tagId)
    {
        if (await _tagRepository.GetByIdAsync(tagId) == null)
        {
            DalamudApi.PluginLog.Warning($"[TagService] Tag {tagId} not found for deletion");
            return false;
        }

        return await DeleteManyAsync([tagId]) != null;
    }

    /// <summary>
    /// Deletes the tags and removes them from every song that has them: the songs are read once
    /// and saved in one bulk update. Returns the number of songs changed, or null when it failed.
    /// </summary>
    public async Task<int?> DeleteManyAsync(IReadOnlyCollection<int> tagIds)
    {
        var ids = tagIds.ToHashSet();
        if (ids.Count == 0)
            return 0;

        try
        {
            var changed = new List<Song>();
            foreach (var song in await _songRepository.GetAllSongsAsync())
            {
                if (song.Tags == null || song.Tags.RemoveAll(t => ids.Contains(t.Id)) == 0)
                    continue;

                song.UpdatedAt = DateTime.UtcNow;
                changed.Add(song);
            }

            if (changed.Count > 0)
                await _songRepository.BulkUpdateAsync(changed);

            foreach (var id in ids)
                await _tagRepository.DeleteAsync(id);

            DalamudApi.PluginLog.Information($"[TagService] Deleted tags [{string.Join(", ", ids)}] (removed from {changed.Count} songs)");
            return changed.Count;
        }
        catch (Exception ex)
        {
            DalamudApi.PluginLog.Error(ex, $"[TagService] Error deleting tags [{string.Join(", ", ids)}]");
            return null;
        }
    }

    public async Task<Dictionary<int, int>> GetSongCountsAsync()
    {
        try
        {
            var songs = await _songRepository.GetAllSongsAsync();
            return songs
                .SelectMany(s => (s.Tags ?? []).Select(t => t.Id).Distinct())
                .GroupBy(id => id)
                .ToDictionary(g => g.Key, g => g.Count());
        }
        catch (Exception ex)
        {
            DalamudApi.PluginLog.Error(ex, "[TagService] Error counting songs per tag");
            return new Dictionary<int, int>();
        }
    }

    public async Task<int?> MergeAsync(IReadOnlyCollection<int> sourceTagIds, int targetTagId)
    {
        try
        {
            var target = await _tagRepository.GetByIdAsync(targetTagId);
            if (target == null)
            {
                DalamudApi.PluginLog.Warning($"[TagService] Merge target tag {targetTagId} not found");
                return null;
            }

            var sources = sourceTagIds.Where(id => id != targetTagId).ToHashSet();
            if (sources.Count == 0)
                return 0;

            var changed = new List<Song>();
            foreach (var song in await _songRepository.GetAllSongsAsync())
            {
                if (song.Tags == null || !song.Tags.Any(t => sources.Contains(t.Id)))
                    continue;

                song.Tags.RemoveAll(t => sources.Contains(t.Id));
                if (song.Tags.All(t => t.Id != targetTagId))
                    song.Tags.Add(new Tag { Id = target.Id, Name = target.Name });
                song.UpdatedAt = DateTime.UtcNow;
                changed.Add(song);
            }

            if (changed.Count > 0)
                await _songRepository.BulkUpdateAsync(changed);

            foreach (var id in sources)
                await _tagRepository.DeleteAsync(id);

            DalamudApi.PluginLog.Information($"[TagService] Merged tags [{string.Join(", ", sources)}] into {targetTagId}: {target.Name} ({changed.Count} songs)");
            return changed.Count;
        }
        catch (Exception ex)
        {
            DalamudApi.PluginLog.Error(ex, $"[TagService] Error merging tags into {targetTagId}");
            return null;
        }
    }
}
