using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Melanchall.DryWetMidi.Interaction;

using MidiBard.Control.MidiControl;
using MidiBard.Control.SongFlow;
using MidiBard.Control;
using MidiBard.Extensions.Dalamud.Party;
using MidiBard.Playlist;
using MidiBard.Structs;

using PlaylistModel = MidiBard.Playlist.Playlist;

namespace MidiBard.RemoteControl;

/// <summary>
/// Song requests from the public /request page: catalog, queue state, admin operations,
/// and the hook that lets pending requests jump ahead of the play-mode navigation.
///
/// The catalog is the active playlist, so a request is only "play playlist index N";
/// ensemble clients that share the playlist stay in sync through the existing IPC.
/// </summary>
internal sealed class SongRequestService : ISongRequestPublicApi
{
    private const int MaxLongPollMs = 25000;

    private readonly Plugin _plugin;
    private readonly object _navigationSync = new();

    // The playlist song that was current before the first request of a run took over,
    // and the song the last request loaded. Play-mode navigation resumes from the anchor
    // while the request song is still the current one.
    private PlaylistSong? _resumeAnchor;
    private PlaylistSong? _requestSong;

    public SongRequestQueue Queue { get; } = new();

    private readonly PlaybackSession _session;

    private readonly PlaylistNavigator _navigator;
    private readonly SongFlowCoordinator _songFlow;

    internal SongRequestService(Plugin plugin, PlaybackSession session, PlaylistNavigator navigator, SongFlowCoordinator songFlow)
    {
        _plugin = plugin;
        _navigator = navigator;
        _songFlow = songFlow;
        _session = session;
    }

    private SongRequestOptions Options => _plugin.Config.SongRequests ??= new SongRequestOptions();

    public bool IsEnabled => Options.Enabled;

    /// <summary>Play only requests: when the queue is empty, playback stops instead of continuing the playlist.</summary>
    public bool IsRequestsOnly => Options.Enabled && Options.RequestsOnly;

    // 1 while an auto-start is loading, so two quick requests start only one song.
    private int _autoStarting;

    /// <summary>
    /// When auto-play is on and nothing is playing, takes the next request, loads it and starts it
    /// (an ensemble ready check when this client leads a synchronized party, otherwise solo).
    /// Does nothing while a song plays, is paused or loaded and waiting, or between songs.
    /// </summary>
    public void TryAutoStart() => TryAutoStart(logRefusal: true);

    private void TryAutoStart(bool logRefusal)
    {
        var options = Options;
        if (!options.Enabled || !options.AutoPlayRequests || Queue.Count == 0)
            return;

        if (Interlocked.Exchange(ref _autoStarting, 1) == 1)
            return;

        _ = DalamudApi.Framework.Run(async () =>
        {
            try
            {
                if (AutoStartBlocker() is string reason)
                {
                    if (logRefusal)
                        DalamudApi.PluginLog.Debug($"[SongRequests] Auto-start waits: {reason}.");
                    return;
                }

                if (TryTakeNextRequestIndex() is not int songIndex)
                    return;

                DalamudApi.PluginLog.Information($"[SongRequests] Auto-starting request at playlist index {songIndex}.");
                if (!await _plugin.PlaybackUserActions.LoadPlaylistSong(songIndex))
                {
                    DalamudApi.PluginLog.Warning("[SongRequests] Auto-start could not load the requested song.");
                    return;
                }

                _plugin.PlaybackUserActions.StartLoadedPlayback();
            }
            catch (Exception e)
            {
                DalamudApi.PluginLog.Error(e, "[SongRequests] Auto-start failed.");
            }
            finally
            {
                Interlocked.Exchange(ref _autoStarting, 0);
            }
        });
    }

    /// <summary>
    /// Called when one step of the automatic song change ends (gap wait, ensemble tail,
    /// next-song load). A request that arrived during that step was refused with
    /// "moving to the next song" and, if the step did not take it, nothing else would
    /// start it. Whichever step ends last finds the plugin idle and starts it.
    /// </summary>
    public void OnSongTransitionStepEnded()
    {
        // Only after a song finished on its own: a Stop during the gap leaves the state
        // Idle, and a loaded next song leaves it Ready/Playing; both stay the performer's call.
        if (_plugin.RemotePlaybackLifecycle.GetSnapshot().State == RemotePlaybackState.Completed)
            TryAutoStart(logRefusal: false);
    }

    // Framework thread. Returns why auto-start must wait, or null when it can go.
    private string? AutoStartBlocker()
    {
        if (!PlaybackControlAvailability.GetPlayerSnapshot().CanPerform)
            return "not on Bard";
        if (AgentPerformanceMetronome.IsEnsembleModeRunning)
            return "an ensemble is running";
        if (_session.IsRunning == true)
            return "a song is playing";
        // The automatic flow (gap, ensemble tail, next song) will take the request itself.
        if (_songFlow.IsBetweenSongs)
            return "moving to the next song";
        // In a party only the leader picks songs; members follow its loads.
        if (DalamudApi.PartyList.IsInParty() && !DalamudApi.PartyList.IsPartyLeader())
            return "not the party leader";

        // Paused or loaded-and-waiting means the performer is in control.
        var state = _plugin.RemotePlaybackLifecycle.GetSnapshot().State;
        return state is RemotePlaybackState.Idle or RemotePlaybackState.Completed
            ? null
            : $"the current song is {state.ToString().ToLowerInvariant()} (performer in control)";
    }

    // Playback hooks

    /// <summary>
    /// Takes the next pending request and returns its index in the active playlist,
    /// or null when no request is pending (or requests are disabled).
    /// </summary>
    public int? TryTakeNextRequestIndex()
    {
        if (!Options.Enabled || Queue.Count == 0)
            return null;

        var playlist = _navigator.CurrentPlaylist;
        if (playlist == null)
            return null;

        var entry = Queue.TryDequeue(songId => FindSongIndex(playlist, songId) >= 0);
        return entry == null ? null : StartRequest(playlist, entry);
    }

    /// <summary>
    /// Takes one specific request chosen by the performer (controller / admin "load"),
    /// even when requests are closed, and returns its playlist index.
    /// </summary>
    public int? TryTakeRequestIndex(long requestId)
    {
        var playlist = _navigator.CurrentPlaylist;
        if (playlist == null)
            return null;

        var entry = Queue.TryTake(requestId, songId => FindSongIndex(playlist, songId) >= 0);
        return entry == null ? null : StartRequest(playlist, entry);
    }

    private int? StartRequest(PlaylistModel playlist, SongRequestEntry entry)
    {
        var index = FindSongIndex(playlist, entry.Song.SongId);
        if (index < 0)
            return null;

        lock (_navigationSync)
        {
            var current = _navigator.CurrentPlayingSong;
            // Keep the anchor across consecutive requests; set it only when leaving
            // a regular playlist song.
            if (_requestSong == null || !ReferenceEquals(current, _requestSong))
                _resumeAnchor = current;

            _requestSong = playlist.Songs[index];
        }

        DalamudApi.PluginLog.Information(
            $"[SongRequests] Playing request #{entry.RequestId} '{entry.Song.Name}' from {entry.RequesterName}.");
        return index;
    }

    /// <summary>
    /// Index the play-mode navigation should continue from. While a requested song is
    /// current this is the playlist position from before the requests, so the playlist
    /// picks up where it left off instead of after the requested song.
    /// </summary>
    public int NavigationBaseIndex(int currentIndex)
    {
        lock (_navigationSync)
        {
            var playlist = _navigator.CurrentPlaylist;
            var current = _navigator.CurrentPlayingSong;
            if (playlist == null ||
                _requestSong == null ||
                !ReferenceEquals(current, _requestSong))
            {
                return currentIndex;
            }

            if (_resumeAnchor == null)
                return -1; // nothing was playing before: start the playlist from the top

            var anchorIndex = playlist.Songs.IndexOf(_resumeAnchor);
            return anchorIndex >= 0 ? anchorIndex : currentIndex;
        }
    }

    /// <summary>Records that the current song finished, for the song cooldown.</summary>
    public void OnCurrentSongFinished()
    {
        var songId = _navigator.CurrentPlayingSong?.Song?.Id;
        if (songId is > 0)
            Queue.MarkPlayed(songId.Value, DateTime.UtcNow);
    }

    public void OnPlaybackEvent() => Queue.NotifyChanged();

    // Public API
    public Task<SongRequestCatalogResponse> GetCatalogAsync()
    {
        RequireEnabled();
        return DalamudApi.Framework.RunOnFrameworkThread(() =>
        {
            var playlist = _navigator.CurrentPlaylist;
            var songs = CatalogSongs(playlist)
                .Select(song => new SongRequestCatalogSongResponse(
                    song.Id,
                    DisplayName(song),
                    song.Artist ?? string.Empty,
                    song.ReleaseYear,
                    DurationMs(song.Duration),
                    song.Tags
                        .Select(tag => tag.Name ?? string.Empty)
                        .Where(name => !string.IsNullOrWhiteSpace(name))
                        .ToArray()))
                .ToArray();

            return new SongRequestCatalogResponse(
                playlist?.Id,
                playlist?.Name,
                CatalogSignature(playlist),
                songs);
        });
    }

    public async Task<SongRequestPublicStateResponse> GetPublicStateAsync(
        SongRequestCaller caller,
        long? sinceVersion,
        int timeoutMs,
        CancellationToken cancellationToken)
    {
        var requesterId = SongRequestQueue.IsValidRequesterId(caller.RequesterId)
            ? caller.RequesterId!
            : null;

        if (sinceVersion is long since)
        {
            await Queue.WaitForChangeAsync(
                since,
                TimeSpan.FromMilliseconds(Math.Clamp(timeoutMs, 0, MaxLongPollMs)),
                cancellationToken);
        }

        return await DalamudApi.Framework.RunOnFrameworkThread(() => BuildPublicState(requesterId));
    }

    public Task<SongRequestQueueItemResponse> CreateRequestAsync(
        SongRequestCaller caller,
        SongRequestCreateRequest request)
    {
        RequireEnabled();
        var requesterId = RequireRequesterId(caller);
        if (request.SongId <= 0)
            throw new RemoteControlException(400, "invalid_request", "songId must be greater than zero.");

        if (!Queue.TryRegisterAction(caller.ClientAddress, DateTime.UtcNow))
            throw Rejected(new SongRequestAddResult(null, SongRequestRejection.RateLimited, 60));

        return DalamudApi.Framework.RunOnFrameworkThread(() =>
        {
            var playlist = _navigator.CurrentPlaylist;
            var song = CatalogSongs(playlist).FirstOrDefault(candidate => candidate.Id == request.SongId);
            if (song == null)
            {
                throw new RemoteControlException(
                    404,
                    "song_not_found",
                    "That song is not in the current playlist anymore.");
            }

            var options = Options;
            var result = Queue.TryAdd(
                new SongRequestSong(song.Id, DisplayName(song), song.Artist ?? string.Empty, DurationMs(song.Duration)),
                requesterId,
                SongRequestQueue.ResolveRequesterName(request.Nickname, requesterId),
                caller.ClientAddress,
                CurrentSongId(),
                options,
                DateTime.UtcNow);

            if (!result.Accepted)
                throw Rejected(result);

            var entry = result.Entry!;
            var queue = Queue.Snapshot();
            var position = queue.ToList().FindIndex(item => item.RequestId == entry.RequestId);
            var startsIn = StartsInByRequest(queue);
            var response = ToPublicItem(entry, position, requesterId, startsIn);
            TryAutoStart();
            return response;
        });
    }

    public Task CancelRequestAsync(SongRequestCaller caller, SongRequestCancelRequest request)
    {
        var requesterId = RequireRequesterId(caller);
        if (!Options.AllowCancelOwnRequests)
        {
            throw new RemoteControlException(
                403,
                "cancel_disabled",
                "Cancelling requests is turned off by the performer.");
        }

        if (!Queue.TryRegisterAction(caller.ClientAddress, DateTime.UtcNow))
            throw Rejected(new SongRequestAddResult(null, SongRequestRejection.RateLimited, 60));

        if (!Queue.RemoveOwn(request.RequestId, requesterId))
        {
            throw new RemoteControlException(
                404,
                "request_not_found",
                "That request is not yours or has already been played.");
        }

        return Task.CompletedTask;
    }

    // Admin API (token)
    public async Task<SongRequestAdminStateResponse> GetAdminStateAsync(long? sinceVersion, int timeoutMs)
    {
        if (sinceVersion is long since)
        {
            await Queue.WaitForChangeAsync(
                since,
                TimeSpan.FromMilliseconds(Math.Clamp(timeoutMs, 0, MaxLongPollMs)),
                CancellationToken.None);
        }

        return await DalamudApi.Framework.RunOnFrameworkThread(BuildAdminState);
    }

    public async Task<SongRequestAdminStateResponse> UpdateSettingsAsync(SongRequestOptions settings)
    {
        if (settings == null)
            throw new RemoteControlException(400, "invalid_request", "Settings are required.");

        return await DalamudApi.Framework.RunOnFrameworkThread(() =>
        {
            _plugin.Config.SongRequests = settings.Normalized();
            _plugin.SaveConfig();
            Queue.NotifyChanged();
            // Turning auto-play on with requests already waiting starts the first one.
            TryAutoStart();
            return BuildAdminState();
        });
    }

    public Task RemoveAsync(SongRequestRemoveRequest request)
    {
        if (!Queue.Remove(request.RequestId))
            throw RequestNotFound();
        return Task.CompletedTask;
    }

    public Task MoveAsync(SongRequestMoveRequest request)
    {
        if (!Queue.Move(request.RequestId, request.ToIndex))
            throw RequestNotFound();
        return Task.CompletedTask;
    }

    public Task ClearAsync()
    {
        Queue.Clear();
        return Task.CompletedTask;
    }

    // State builders (framework thread)
    private SongRequestPublicStateResponse BuildPublicState(string? requesterId)
    {
        var options = Options;
        var playlist = _navigator.CurrentPlaylist;
        DropUnavailable(playlist);

        var version = Queue.Version;
        var now = DateTime.UtcNow;
        var queue = Queue.Snapshot();
        var startsIn = StartsInByRequest(queue);

        var items = options.Enabled
            ? queue.Select((entry, index) => ToPublicItem(entry, index, requesterId, startsIn)).ToArray()
            : Array.Empty<SongRequestQueueItemResponse>();

        var cooldowns = options.Enabled
            ? Queue.SongCooldowns(options, now)
                .Select(item => new SongRequestCooldownResponse(
                    item.SongId,
                    (int)Math.Ceiling(item.Remaining.TotalSeconds)))
                .ToArray()
            : Array.Empty<SongRequestCooldownResponse>();

        var you = new SongRequestRequesterResponse(
            requesterId == null ? "Guest" : SongRequestQueue.DefaultRequesterName(requesterId),
            requesterId == null ? 0 : queue.Count(entry => entry.RequesterId == requesterId),
            requesterId == null
                ? 0
                : (int)Math.Ceiling(Queue.RequesterCooldownRemaining(requesterId, options, now).TotalSeconds));

        return new SongRequestPublicStateResponse(
            version,
            options.Enabled,
            options.Enabled && options.AcceptingRequests,
            options.Enabled ? playlist?.Name : null,
            options.Enabled ? CatalogSignature(playlist) : string.Empty,
            options.Enabled ? BuildNowPlaying(requesterId) : null,
            items,
            cooldowns,
            new SongRequestLimitsResponse(
                options.MaxPendingPerRequester,
                options.MaxQueueSize,
                options.RequestCooldownSeconds,
                options.SongCooldownMinutes,
                options.MaxSongDurationSeconds,
                options.AllowCancelOwnRequests),
            you,
            // Only sent when the performer chose to show it; otherwise it never leaves this machine.
            options.Enabled && options.ShowLocationOnPage ? options.PerformanceLocation : null);
    }

    private SongRequestAdminStateResponse BuildAdminState()
    {
        var playlist = _navigator.CurrentPlaylist;
        DropUnavailable(playlist);

        var version = Queue.Version;
        var queue = Queue.Snapshot();
        var startsIn = StartsInByRequest(queue);

        var items = queue
            .Select((entry, index) => new SongRequestAdminQueueItemResponse(
                entry.RequestId,
                index + 1,
                entry.Song.SongId,
                entry.Song.Name,
                entry.Song.Artist,
                entry.Song.DurationMs,
                entry.RequesterName,
                SongRequestQueue.RequesterTag(entry.RequesterId),
                entry.ClientAddress,
                entry.RequestedAtUtc.ToString("O"),
                startsIn.GetValueOrDefault(entry.RequestId)))
            .ToArray();

        var tunnelUrl = _plugin.TunnelService?.PublicUrl?.TrimEnd('/');

        return new SongRequestAdminStateResponse(
            version,
            Options.Normalized(),
            playlist?.Name,
            BuildNowPlaying(null),
            items,
            new SongRequestLinksResponse(
                $"http://localhost:{_plugin.Config.RemoteControlPort}{SongRequestRoutes.PublicPage}",
                tunnelUrl == null ? null : tunnelUrl + SongRequestRoutes.PublicPage));
    }

    private SongRequestNowPlayingResponse? BuildNowPlaying(string? requesterId)
    {
        var snapshot = _plugin.RemotePlaybackLifecycle.GetSnapshot();
        if (snapshot.PlaybackId == null || snapshot.FileName == null)
            return null;

        var currentSong = _navigator.CurrentPlayingSong;
        var song = currentSong?.Song;
        var position = CurrentPositionMs();

        SongRequestEntry? request = null;
        lock (_navigationSync)
        {
            if (currentSong != null && ReferenceEquals(currentSong, _requestSong))
                request = Queue.CurrentRequest;
        }

        return new SongRequestNowPlayingResponse(
            song?.Id > 0 ? song.Id : null,
            song == null ? snapshot.FileName : DisplayName(song),
            song?.Artist ?? string.Empty,
            snapshot.State.ToString().ToLowerInvariant(),
            Math.Min(position, snapshot.DurationMs),
            snapshot.DurationMs,
            request?.RequesterName,
            request != null && requesterId != null && request.RequesterId == requesterId);
    }

    /// <summary>Estimated milliseconds until each queued request starts.</summary>
    private Dictionary<long, long> StartsInByRequest(IReadOnlyList<SongRequestEntry> queue)
    {
        var snapshot = _plugin.RemotePlaybackLifecycle.GetSnapshot();
        var gapMs = Math.Max(0, (long)(_plugin.Config.SecondsBetweenTracks * 1000));
        long cursor = 0;

        if (snapshot.PlaybackId != null &&
            snapshot.State is RemotePlaybackState.Playing or RemotePlaybackState.Paused or RemotePlaybackState.Ready)
        {
            cursor = Math.Max(0, snapshot.DurationMs - CurrentPositionMs()) + gapMs;
        }

        var result = new Dictionary<long, long>(queue.Count);
        foreach (var entry in queue)
        {
            result[entry.RequestId] = cursor;
            cursor += entry.Song.DurationMs + gapMs;
        }

        return result;
    }

    private static SongRequestQueueItemResponse ToPublicItem(
        SongRequestEntry entry,
        int index,
        string? requesterId,
        IReadOnlyDictionary<long, long> startsIn)
    {
        return new SongRequestQueueItemResponse(
            entry.RequestId,
            index + 1,
            entry.Song.SongId,
            entry.Song.Name,
            entry.Song.Artist,
            entry.Song.DurationMs,
            entry.RequesterName,
            requesterId != null && entry.RequesterId == requesterId,
            startsIn.GetValueOrDefault(entry.RequestId));
    }

    private void DropUnavailable(PlaylistModel? playlist)
    {
        // A missing playlist is usually transient (loading); keep the queue then.
        if (playlist == null || Queue.Count == 0)
            return;

        var available = CatalogSongs(playlist).Select(song => song.Id).ToHashSet();
        Queue.RemoveUnavailable(available.Contains);
    }

    private long CurrentPositionMs()
    {
        try
        {
            var time = _session.Current?.GetCurrentTime<MetricTimeSpan>();
            return time == null ? 0 : Math.Max(0, time.TotalMicroseconds / 1000);
        }
        catch
        {
            return 0;
        }
    }

    private int? CurrentSongId()
    {
        var snapshot = _plugin.RemotePlaybackLifecycle.GetSnapshot();
        if (snapshot.PlaybackId == null || snapshot.State == RemotePlaybackState.Completed)
            return null;

        var id = _navigator.CurrentPlayingSong?.Song?.Id;
        return id > 0 ? id : null;
    }

    private static IEnumerable<Song> CatalogSongs(PlaylistModel? playlist)
    {
        if (playlist == null)
            return Array.Empty<Song>();

        return playlist.Songs
            .Select(playlistSong => playlistSong.Song)
            .Where(song => song is { Id: > 0, IsValid: true })
            .Select(song => song!);
    }

    internal static string CatalogSignature(PlaylistModel? playlist)
    {
        if (playlist == null)
            return "none";

        var hash = new HashCode();
        var count = 0;
        foreach (var song in CatalogSongs(playlist))
        {
            hash.Add(song.Id);
            hash.Add(song.Name);
            hash.Add(song.Artist);
            count++;
        }

        return $"{playlist.Id}:{count}:{hash.ToHashCode():x8}";
    }

    private static int FindSongIndex(PlaylistModel playlist, int songId)
        => playlist.Songs.FindIndex(playlistSong =>
            playlistSong.Song is { IsValid: true } song && song.Id == songId);

    private static string DisplayName(Song song)
        => string.IsNullOrWhiteSpace(song.Name)
            ? System.IO.Path.GetFileNameWithoutExtension(song.FilePath)
            : song.Name;

    private static long DurationMs(TimeSpan duration)
        => Math.Max(0, (long)duration.TotalMilliseconds);

    private void RequireEnabled()
    {
        if (!Options.Enabled)
        {
            throw new RemoteControlException(
                403,
                "requests_disabled",
                "Song requests are closed right now.");
        }
    }

    private static string RequireRequesterId(SongRequestCaller caller)
    {
        if (!SongRequestQueue.IsValidRequesterId(caller.RequesterId))
        {
            throw new RemoteControlException(
                400,
                "invalid_request",
                "Missing or invalid " + SongRequestRoutes.RequesterHeader + " header.");
        }

        return caller.RequesterId!;
    }

    private static RemoteControlException RequestNotFound()
        => new(404, "request_not_found", "That request is no longer in the queue.");

    internal static RemoteControlException Rejected(SongRequestAddResult result)
    {
        var retry = result.RetryAfterSeconds;
        return result.Rejection switch
        {
            SongRequestRejection.Disabled =>
                new RemoteControlException(403, "requests_disabled", "Song requests are closed right now."),
            SongRequestRejection.Paused =>
                new RemoteControlException(409, "requests_paused", "Requests are paused for a moment. Try again soon."),
            SongRequestRejection.QueueFull =>
                new RemoteControlException(409, "queue_full", "The request queue is full. Try again after a few songs."),
            SongRequestRejection.RequesterLimit =>
                new RemoteControlException(429, "request_limit", "You already have the maximum number of songs in the queue."),
            SongRequestRejection.AddressLimit =>
                new RemoteControlException(429, "request_limit", "Your network already has the maximum number of songs in the queue."),
            SongRequestRejection.RequesterCooldown =>
                new RemoteControlException(429, "request_cooldown", $"Please wait {FormatWait(retry)} before your next request."),
            SongRequestRejection.RateLimited =>
                new RemoteControlException(429, "rate_limited", "Too many actions. Wait a minute and try again."),
            SongRequestRejection.AlreadyQueued =>
                new RemoteControlException(409, "already_queued", "That song is already in the queue."),
            SongRequestRejection.CurrentlyPlaying =>
                new RemoteControlException(409, "currently_playing", "That song is playing right now."),
            SongRequestRejection.SongCooldown =>
                new RemoteControlException(409, "song_cooldown", $"That song played recently. It can be requested again in {FormatWait(retry)}."),
            SongRequestRejection.SongTooLong =>
                new RemoteControlException(409, "song_too_long", "That song is longer than the performer allows."),
            _ => new RemoteControlException(409, "request_rejected", "The request was not accepted."),
        };
    }

    private static string FormatWait(int seconds)
    {
        if (seconds < 60)
            return seconds + "s";

        var minutes = (int)Math.Ceiling(seconds / 60.0);
        return minutes + " min";
    }
}

internal static class SongRequestRoutes
{
    public const string PublicPage = "/request";
    /// <summary>Controller URL fragment that opens the song-request management tab.</summary>
    public const string ManageTabFragment = "tab=requests";
    public const string PublicApiPrefix = "/api/requests/v1/";
    public const string RequesterHeader = "X-Requester-Id";
}
