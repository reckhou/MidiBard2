using System;

namespace MidiBard.Playlist;

/// <summary>
/// Represents a tag that can be applied to songs.
/// </summary>
public class Tag
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// When the tag was created; null for tags created before this field existed.
    /// No default value: LiteDB keeps the constructor's value for a missing field.
    /// </summary>
    public DateTime? CreatedAt { get; set; }
}
