using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

using ZuneCommon.Web;

namespace MidiBard.RemoteControl;

/// <summary>
/// MidiBard's remote control routes on the shared <see cref="HttpServer"/>: web UI assets, OpenAPI document,
/// instrument icons, the public song-request API and the token-protected <c>/api/v1/</c> endpoints.
/// </summary>
internal sealed class RemoteControlServer : IDisposable
{
    private const string ApiPrefix = "/api/v1/";
    private static readonly byte[] OpenApiDocument =
        OpenApiSpecGenerator.Generate(RemoteControlApiContract.Endpoints);

    private readonly IRemoteControlApi _api;
    private readonly ISongRequestPublicApi? _songRequests;
    private readonly Func<string?>? _requestPageEmbedOrigins;
    private readonly HttpServer _server;

    public bool IsListening => _server.IsListening;

    /// <summary>
    /// Raised (on a thread-pool thread) whenever the active-sessions collection changes.
    /// Subscribers should take a new snapshot via <see cref="SnapshotActiveSessions"/>.
    /// </summary>
    public event Action? SessionsChanged
    {
        add => _server.Clients.Changed += value;
        remove => _server.Clients.Changed -= value;
    }

    /// <summary>
    /// Returns a point-in-time snapshot of active sessions, pruning stale ones (idle > 5 min).
    /// Intended to be called from the UI thread in response to <see cref="SessionsChanged"/>.
    /// </summary>
    public List<ActiveClient> SnapshotActiveSessions() => _server.Clients.Snapshot();

    public RemoteControlServer(
        IRemoteControlApi api,
        int port,
        string token,
        ISongRequestPublicApi? songRequests = null,
        Func<string?>? requestPageEmbedOrigins = null)
    {
        if (port is < 1 or > 65535)
            throw new ArgumentOutOfRangeException(nameof(port));
        if (string.IsNullOrWhiteSpace(token))
            throw new ArgumentException("Remote-control token is required.", nameof(token));

        _api = api;
        _songRequests = songRequests;
        _requestPageEmbedOrigins = requestPageEmbedOrigins;

        var auth = new BearerTokenAuthorizer(() => token)
        {
            UnauthorizedMessage = "Invalid remote-control token.",
        };

        var router = new HttpRouter
            {
                NotFound = _ => Task.FromResult(UnknownEndpoint()),
            }
            .MapGet("/openapi.json", _ => Task.FromResult(
                HttpResponse.Bytes(200, HttpResponse.JsonContentType, OpenApiDocument)))
            .MapAssets(
                RemoteControlWebAssets.TryGet,
                (request, response) => response.WithHeader(
                    "Content-Security-Policy",
                    ContentSecurityPolicy(FrameAncestorsFor(request.Path))))
            .MapWhen(
                request => request.Method == "GET" && request.Path.StartsWith(InstrumentIconPrefix, StringComparison.Ordinal),
                GetInstrumentIconAsync)
            // Public song-request API: no token, limited to requesting songs.
            .MapPrefix(SongRequestRoutes.PublicApiPrefix, RouteSongRequestAsync)
            .MapPrefix(ApiPrefix, RouteApiAsync, auth);

        _server = new HttpServer(router, new HttpServerOptions
        {
            Port = port,
            DefaultHeaders = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Cache-Control"] = "no-store",
                ["X-Content-Type-Options"] = "nosniff",
                ["Referrer-Policy"] = "no-referrer",
                ["Content-Security-Policy"] = ContentSecurityPolicy(FrameAncestorsPolicy.None),
            },
            Log = DalamudApi.PluginLog,
            LogName = "RemoteControl",
        });
    }

    public void Start() => _server.Start();

    private static HttpResponse UnknownEndpoint() =>
        HttpResponse.Error(404, "invalid_request", "Unknown remote-control endpoint.");

    private async Task<HttpResponse> RouteApiAsync(HttpRequest request)
    {
        var endpoint = RemoteControlApiContract.Endpoints.FirstOrDefault(candidate =>
            candidate.Method == request.Method && candidate.Path == request.Path);

        if (endpoint == null)
            return UnknownEndpoint();

        var result = await endpoint.ExecuteAsync(
            _api,
            new RemoteControlRequestContext(request.Target, request.Body));

        if (result.StatusCode == 204 || result.Body == null)
            return HttpResponse.NoContent();

        return HttpResponse.Json(result.StatusCode, result.Body, RemoteControlJson.Options);
    }

    private async Task<HttpResponse> RouteSongRequestAsync(HttpRequest request)
    {
        if (_songRequests == null)
            return HttpResponse.Error(404, "invalid_request", "Song requests are not available.");

        var route = request.Path[SongRequestRoutes.PublicApiPrefix.Length..];
        var context = new RemoteControlRequestContext(request.Target, request.Body);
        var caller = new SongRequestCaller(
            request.Header(SongRequestRoutes.RequesterHeader),
            request.ClientAddress);

        switch (request.Method, route)
        {
            case ("GET", "catalog"):
                return Json(await _songRequests.GetCatalogAsync());

            case ("GET", "state"):
                return Json(await _songRequests.GetPublicStateAsync(
                    caller,
                    context.GetOptionalLongQuery("since"),
                    context.GetIntQuery("timeoutMs", 0),
                    request.Aborted));

            case ("POST", "requests"):
                return Json(await _songRequests.CreateRequestAsync(
                    caller,
                    request.ReadJson<SongRequestCreateRequest>(RemoteControlJson.Options)));

            case ("POST", "requests/cancel"):
                await _songRequests.CancelRequestAsync(
                    caller,
                    request.ReadJson<SongRequestCancelRequest>(RemoteControlJson.Options));
                return HttpResponse.NoContent();

            default:
                return HttpResponse.Error(404, "invalid_request", "Unknown song-request endpoint.");
        }
    }

    private const string InstrumentIconPrefix = "/instrument-icons/";

    private async Task<HttpResponse> GetInstrumentIconAsync(HttpRequest request)
    {
        if (!TryParseInstrumentIconPath(request.Path, out var iconId) ||
            _api is not IRemoteControlWebAssetProvider assetProvider)
        {
            return UnknownEndpoint();
        }

        var instrumentIcon = await assetProvider.GetInstrumentIconAsync(iconId);
        if (instrumentIcon == null)
            return HttpResponse.Error(404, "invalid_request", "Instrument icon was not found.");

        return HttpResponse.Bytes(200, instrumentIcon.ContentType, instrumentIcon.Content);
    }

    private static bool TryParseInstrumentIconPath(string path, out int iconId)
    {
        const string suffix = ".png";

        iconId = 0;
        if (!path.StartsWith(InstrumentIconPrefix, StringComparison.Ordinal) ||
            !path.EndsWith(suffix, StringComparison.Ordinal))
        {
            return false;
        }

        var value = path[InstrumentIconPrefix.Length..^suffix.Length];
        return int.TryParse(value, out iconId) && iconId > 0;
    }

    private static HttpResponse Json<T>(T value) => HttpResponse.Json(200, value, RemoteControlJson.Options);

    /// <summary>
    /// Only the public /request document may be framed, and only by the origins the
    /// user configured. Everything else (controller, token routes, APIs) stays 'none'.
    /// </summary>
    private string FrameAncestorsFor(string path)
    {
        if (_requestPageEmbedOrigins == null)
            return FrameAncestorsPolicy.None;
        if (path != SongRequestRoutes.PublicPage && path != SongRequestRoutes.PublicPage + "/")
            return FrameAncestorsPolicy.None;
        return FrameAncestorsPolicy.Build(_requestPageEmbedOrigins());
    }

    private static string ContentSecurityPolicy(string frameAncestors) =>
        "default-src 'self'; connect-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; " +
        "object-src 'none'; base-uri 'none'; frame-ancestors " + frameAncestors;

    public void Dispose() => _server.Dispose();
}
