using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace MidiBard.RemoteControl;

// Public page (/request, no token)
internal sealed record SongRequestCatalogResponse(
    int? PlaylistId,
    string? PlaylistName,
    string Signature,
    IReadOnlyList<SongRequestCatalogSongResponse> Songs);

internal sealed record SongRequestCatalogSongResponse(
    int SongId,
    string Name,
    string Artist,
    int ReleaseYear,
    long DurationMs,
    IReadOnlyList<string> Tags);

internal sealed record SongRequestPublicStateResponse(
    long Version,
    bool Enabled,
    bool Accepting,
    string? PlaylistName,
    string CatalogSignature,
    SongRequestNowPlayingResponse? NowPlaying,
    IReadOnlyList<SongRequestQueueItemResponse> Queue,
    IReadOnlyList<SongRequestCooldownResponse> SongCooldowns,
    SongRequestLimitsResponse Limits,
    SongRequestRequesterResponse You,
    string? Location = null);

internal sealed record SongRequestNowPlayingResponse(
    int? SongId,
    string Name,
    string Artist,
    string State,
    long PositionMs,
    long DurationMs,
    string? RequestedBy,
    bool Mine);

internal sealed record SongRequestQueueItemResponse(
    long RequestId,
    int Position,
    int SongId,
    string Name,
    string Artist,
    long DurationMs,
    string RequestedBy,
    bool Mine,
    long StartsInMs);

internal sealed record SongRequestCooldownResponse(
    int SongId,
    int AvailableInSeconds);

internal sealed record SongRequestLimitsResponse(
    int MaxPendingPerRequester,
    int MaxQueueSize,
    int RequestCooldownSeconds,
    int SongCooldownMinutes,
    int MaxSongDurationSeconds,
    bool AllowCancelOwnRequests);

internal sealed record SongRequestRequesterResponse(
    string DefaultName,
    int Pending,
    int CooldownSeconds);

internal sealed record SongRequestCreateRequest(
    int SongId,
    string? Nickname);

internal sealed record SongRequestCancelRequest(long RequestId);

/// <summary>Identity of the caller on the public page.</summary>
internal sealed record SongRequestCaller(
    string? RequesterId,
    string ClientAddress);

internal interface ISongRequestPublicApi
{
    Task<SongRequestCatalogResponse> GetCatalogAsync();

    Task<SongRequestPublicStateResponse> GetPublicStateAsync(
        SongRequestCaller caller,
        long? sinceVersion,
        int timeoutMs,
        CancellationToken cancellationToken);

    Task<SongRequestQueueItemResponse> CreateRequestAsync(
        SongRequestCaller caller,
        SongRequestCreateRequest request);

    Task CancelRequestAsync(
        SongRequestCaller caller,
        SongRequestCancelRequest request);
}

// Request management (controller "Song requests" tab, token)
internal sealed record SongRequestAdminStateResponse(
    long Version,
    SongRequestOptions Settings,
    string? PlaylistName,
    SongRequestNowPlayingResponse? NowPlaying,
    IReadOnlyList<SongRequestAdminQueueItemResponse> Queue,
    SongRequestLinksResponse Links);

internal sealed record SongRequestAdminQueueItemResponse(
    long RequestId,
    int Position,
    int SongId,
    string Name,
    string Artist,
    long DurationMs,
    string RequestedBy,
    string RequesterTag,
    string ClientAddress,
    string RequestedAt,
    long StartsInMs);

internal sealed record SongRequestLinksResponse(
    string LocalUrl,
    string? PublicUrl);

internal sealed record SongRequestRemoveRequest(long RequestId);

internal sealed record SongRequestMoveRequest(
    long RequestId,
    int ToIndex);

internal sealed record SongRequestClearRequest();

/// <summary>Load one queued request now; with Play, also start solo playback.</summary>
internal sealed record SongRequestLoadRequest(
    long RequestId,
    bool Play);
