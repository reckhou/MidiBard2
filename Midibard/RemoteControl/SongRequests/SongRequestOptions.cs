using System;

namespace MidiBard.RemoteControl;

/// <summary>
/// Persisted settings for the public song-request page.
/// Edited from the request admin page (token protected) or from the in-game settings.
/// </summary>
public sealed class SongRequestOptions
{
    public const int MaxNameLength = 24;
    public const int MaxLocationLength = 120;
    public const int MaxLocationTemplateLength = 200;

    /// <summary>Serve the public /request page and its API (no token required).</summary>
    public bool Enabled { get; set; }

    /// <summary>When false the page stays online but new requests are refused.</summary>
    public bool AcceptingRequests { get; set; } = true;

    /// <summary>Pending requests one person (browser) may hold at once.</summary>
    public int MaxPendingPerRequester { get; set; } = 2;

    /// <summary>Pending requests one network address may hold at once. 0 = no limit.</summary>
    public int MaxPendingPerAddress { get; set; } = 6;

    /// <summary>Total pending requests in the queue.</summary>
    public int MaxQueueSize { get; set; } = 30;

    /// <summary>Seconds one person must wait between two requests. 0 = no wait.</summary>
    public int RequestCooldownSeconds { get; set; } = 30;

    /// <summary>Minutes before a song that just played can be requested again. 0 = no wait.</summary>
    public int SongCooldownMinutes { get; set; } = 30;

    /// <summary>Longest song that may be requested, in seconds. 0 = no limit.</summary>
    public int MaxSongDurationSeconds { get; set; }

    /// <summary>Let people cancel their own pending requests.</summary>
    public bool AllowCancelOwnRequests { get; set; } = true;

    /// <summary>
    /// Play only queued requests: when the queue is empty, playback stops instead of
    /// continuing the playlist with the play mode.
    /// </summary>
    public bool RequestsOnly { get; set; }

    /// <summary>
    /// Start the next request on its own when one arrives and nothing is playing
    /// (solo, or a ready check when this client leads a synchronized ensemble).
    /// </summary>
    public bool AutoPlayRequests { get; set; }

    /// <summary>Where the performance takes place, shown on the public page. Free text.</summary>
    public string? PerformanceLocation { get; set; }

    /// <summary>Show <see cref="PerformanceLocation"/> on the public page (kept but hidden when false).</summary>
    public bool ShowLocationOnPage { get; set; } = true;

    /// <summary>{Token} template used to fill <see cref="PerformanceLocation"/> from the game (see GameLocation.Tokens).</summary>
    public string LocationTemplate { get; set; } = Util.GameLocation.DefaultTemplate;

    public SongRequestOptions Normalized()
    {
        return new SongRequestOptions
        {
            Enabled = Enabled,
            AcceptingRequests = AcceptingRequests,
            MaxPendingPerRequester = Math.Clamp(MaxPendingPerRequester, 1, 50),
            MaxPendingPerAddress = Math.Clamp(MaxPendingPerAddress, 0, 200),
            MaxQueueSize = Math.Clamp(MaxQueueSize, 1, 500),
            RequestCooldownSeconds = Math.Clamp(RequestCooldownSeconds, 0, 3600),
            SongCooldownMinutes = Math.Clamp(SongCooldownMinutes, 0, 24 * 60),
            MaxSongDurationSeconds = Math.Clamp(MaxSongDurationSeconds, 0, 6 * 3600),
            AllowCancelOwnRequests = AllowCancelOwnRequests,
            RequestsOnly = RequestsOnly,
            AutoPlayRequests = AutoPlayRequests,
            PerformanceLocation = Clip(PerformanceLocation, MaxLocationLength),
            ShowLocationOnPage = ShowLocationOnPage,
            LocationTemplate = string.IsNullOrWhiteSpace(LocationTemplate)
                ? Util.GameLocation.DefaultTemplate
                : Clip(LocationTemplate, MaxLocationTemplateLength)!,
        };
    }

    private static string? Clip(string? value, int maxLength)
    {
        var trimmed = value?.Trim();
        if (string.IsNullOrEmpty(trimmed))
            return null;
        return trimmed.Length <= maxLength ? trimmed : trimmed[..maxLength].TrimEnd();
    }
}
