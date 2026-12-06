using System.Collections.Generic;

namespace MidiBard;

public enum PlayMode
{
    Single,
    SingleRepeat,
    ListOrdered,
    ListRepeat,
    Random
}

public enum GuitarToneMode
{
    Off,
    Standard,
    Simple,
    OverrideByTrack,
    ProgramElectricGuitarMode,
    //OverrideByChannel,
}

public class TrackStatus
{
    public bool Enabled = false;
    public int Tone = 0;
    public int Transpose = 0;
}

public class EnsembleMember
{
    public ulong Cid;
    public string Name;
}

public class EnsembleMemberConfig
{
    public ulong Cid;
    public string Name;
    public string TrackAssignmentRegex;
    public List<EnsembleMember> LinkedEnsembleMembers { get; set; } = new();
    public bool TrackAssignmentEnabled = false;
    public List<TrackAssignmentRule> TrackRules { get; set; } = new();
}

public enum AntiStackType
{
    Off = 0,
    KeepFirstNote = 1,
    KeepShortestNote = 2,
    KeepLongestNote = 3,
}

public enum FilterPlayedSongOptions
{
    ShowAll = 0,
    ShowPlayed = 1,
    ShowUnPlayed = 2,
}

public enum CompensationModes
{
    None = 0,
    ByInstrument = 1,
    ByInstrumentNote = 2,
}

public enum ExtractionField
{
    SongName = 0,
    Artist = 1,
    ReleaseYear = 2,
    Rating = 3,
    Comments = 4,
    Tags = 5,
}

/// <summary>
/// Defines how to extract a value from text using a regex pattern.
/// OutputFormat supports regex replacement syntax (e.g. "$1").
/// For Field == Tags, Separator splits the result into multiple tag names.
/// </summary>
public class ExtractionRule
{
    public ExtractionField Field = ExtractionField.SongName;
    public bool Enabled = false;
    public string Label = string.Empty;
    public string RegexPattern = string.Empty;
    public string OutputFormat = "$1";
    public bool IgnoreCase = true;
    public string? Separator = null;
    /// <summary>Regex applied to the captured value for sanitization.</summary>
    public string? SanitizePattern = null;
    /// <summary>Replacement used when SanitizePattern matches. Empty/null removes the match.</summary>
    public string? SanitizeReplacement = null;
    /// <summary>For Field == Tags: what happens to a value that no <see cref="TagMapping"/> maps.</summary>
    public UnmappedTagMode UnmappedTags = UnmappedTagMode.Create;
    /// <summary>The text the pattern runs on: the file name (default), the file's folder, or the full path.</summary>
    public ExtractionTarget Target = ExtractionTarget.FileName;
}

/// <summary>The text an <see cref="ExtractionRule"/> runs on.</summary>
public enum ExtractionTarget
{
    /// <summary>The file name without extension and without the trailing [ID].</summary>
    FileName = 0,
    /// <summary>The folder that holds the file (full directory path).</summary>
    Folder = 1,
    /// <summary>The full file path, folder and file name with extension.</summary>
    FullPath = 2,
}

/// <summary>What a Tags import rule does with a value that no tag mapping maps.</summary>
public enum UnmappedTagMode
{
    /// <summary>Use the value as the tag name, creating the tag when it does not exist.</summary>
    Create = 0,
    /// <summary>Use the value only when a tag with that name already exists.</summary>
    ExistingOnly = 1,
    /// <summary>Drop the value: only mapped values become tags.</summary>
    Ignore = 2,
}

/// <summary>
/// Maps a value extracted by a Tags import rule (e.g. "techno") to an existing tag (e.g. "EDM / Techno").
/// The tag is kept by id, so renaming it keeps the mapping.
/// </summary>
public class TagMapping
{
    public bool Enabled = true;
    /// <summary>The extracted value, compared whole and case-insensitively.</summary>
    public string Value = string.Empty;
    public int TagId;
}
