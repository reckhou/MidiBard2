using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

using MidiBard.RemoteControl;

namespace MidiBard.Tests.RemoteControl;

public class RemoteControlServerTests
{
    [Fact]
    public async Task AuthenticatedRequestsUseTheDefinedWireContract()
    {
        var port = GetFreePort();
        var api = new FakeApi();
        using var server = new RemoteControlServer(api, port, "test-token");
        server.Start();

        using var client = new HttpClient
        {
            BaseAddress = new Uri($"http://localhost:{port}/api/v1/")
        };
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", "test-token");

        var statusResponse = await client.GetAsync("status");
        statusResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var statusJson = JsonDocument.Parse(await statusResponse.Content.ReadAsStringAsync());
        statusJson.RootElement.GetProperty("latestEventSequence").GetInt64().ShouldBe(7);

        var playlistsResponse = await client.GetAsync("playlists");
        playlistsResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var playlistsJson = JsonDocument.Parse(await playlistsResponse.Content.ReadAsStringAsync());
        playlistsJson.RootElement.GetProperty("playlists")[0]
            .GetProperty("name").GetString().ShouldBe("Recording");

        var playlistResponse = await client.GetAsync("playlist?playlistId=4");
        playlistResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        api.RequestedPlaylistId.ShouldBe(4);
        using var playlistJson = JsonDocument.Parse(await playlistResponse.Content.ReadAsStringAsync());
        playlistJson.RootElement.GetProperty("songs")[0]
            .GetProperty("fileName").GetString().ShouldBe("Exact Song.mid");

        var visualizationResponse =
            await client.GetAsync("ensemble/visualization");
        visualizationResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var visualizationJson = JsonDocument.Parse(
            await visualizationResponse.Content.ReadAsStringAsync());
        visualizationJson.RootElement.GetProperty("instruments")[0]
            .GetProperty("instrumentName").GetString().ShouldBe("Flute");

        var loadResponse = await client.PostAsync(
            "playback/load",
            new StringContent(
                """{"fileName":"Exact Song.mid"}""",
                Encoding.UTF8,
                "application/json"));
        loadResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        api.LoadedFileName.ShouldBe("Exact Song.mid");
        using var loadJson = JsonDocument.Parse(await loadResponse.Content.ReadAsStringAsync());
        loadJson.RootElement.GetProperty("playbackId").GetGuid().ShouldBe(api.PlaybackId);
        loadJson.RootElement.GetProperty("fileName").GetString().ShouldBe("Exact Song.mid");

        var loadSongResponse = await client.PostAsync(
            "playback/load-song",
            new StringContent(
                """{"playlistId":4,"songId":42}""",
                Encoding.UTF8,
                "application/json"));
        loadSongResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        api.LoadedPlaylistId.ShouldBe(4);
        api.LoadedSongId.ShouldBe(42);

        var pauseResponse = await client.PostAsync(
            "playback/pause",
            new StringContent(
                "{\"playbackId\":\"" + api.PlaybackId + "\"}",
                Encoding.UTF8,
                "application/json"));
        pauseResponse.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        api.PauseCalls.ShouldBe(1);

        var previousResponse = await client.PostAsync(
            "playback/previous",
            new StringContent(
                "{\"playbackId\":\"" + api.PlaybackId + "\"}",
                Encoding.UTF8,
                "application/json"));
        previousResponse.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        api.PreviousCalls.ShouldBe(1);

        var nextResponse = await client.PostAsync(
            "playback/next",
            new StringContent(
                "{\"playbackId\":\"" + api.PlaybackId + "\"}",
                Encoding.UTF8,
                "application/json"));
        nextResponse.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        api.NextCalls.ShouldBe(1);

        var seekResponse = await client.PostAsync(
            "playback/seek",
            new StringContent(
                "{\"playbackId\":\"" + api.PlaybackId + "\",\"positionMs\":4321}",
                Encoding.UTF8,
                "application/json"));
        seekResponse.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        api.SeekPositionMs.ShouldBe(4321);

        var playModeResponse = await client.PostAsync(
            "playback/play-mode",
            new StringContent(
                """{"playMode":"list_repeat"}""",
                Encoding.UTF8,
                "application/json"));
        playModeResponse.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        api.PlayMode.ShouldBe("list_repeat");

        var removedAutoAdvanceResponse = await client.PostAsync(
            "ensemble/auto-advance",
            new StringContent(
                """{"enabled":true}""",
                Encoding.UTF8,
                "application/json"));
        removedAutoAdvanceResponse.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task InvalidPlaylistQueryIsRejectedByEndpointParser()
    {
        var port = GetFreePort();
        using var server = new RemoteControlServer(new FakeApi(), port, "test-token");
        server.Start();

        using var client = new HttpClient
        {
            BaseAddress = new Uri($"http://localhost:{port}/api/v1/")
        };
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", "test-token");

        var response = await client.GetAsync("playlist?playlistId=not-an-int");

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task MissingBearerTokenCannotMutatePlayback()
    {
        var port = GetFreePort();
        var api = new FakeApi();
        using var server = new RemoteControlServer(api, port, "test-token");
        server.Start();

        using var client = new HttpClient
        {
            BaseAddress = new Uri($"http://localhost:{port}/api/v1/")
        };

        var response = await client.PostAsync(
            "playback/play",
            new StringContent(
                $$"""{"playbackId":"{{api.PlaybackId}}"}""",
                Encoding.UTF8,
                "application/json"));

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        api.PlayCalls.ShouldBe(0);
    }

    [Fact]
    public async Task ControllerAndDocsShellsAreAvailableWithoutBearerToken()
    {
        var port = GetFreePort();
        using var server = new RemoteControlServer(new FakeApi(), port, "test-token");
        server.Start();

        using var client = new HttpClient
        {
            BaseAddress = new Uri("http://localhost:" + port + "/")
        };

        var controller = await client.GetAsync("");
        controller.StatusCode.ShouldBe(HttpStatusCode.OK);
        controller.Content.Headers.ContentType?.MediaType.ShouldBe("text/html");
        (await controller.Content.ReadAsStringAsync()).ShouldContain("/app.js");

        var docs = await client.GetAsync("docs/");
        docs.StatusCode.ShouldBe(HttpStatusCode.OK);
        docs.Content.Headers.ContentType?.MediaType.ShouldBe("text/html");
    }

    [Fact]
    public async Task InstrumentIconsAreAvailableWithoutBearerToken()
    {
        var port = GetFreePort();
        using var server = new RemoteControlServer(
            new FakeApi(),
            port,
            "test-token");
        server.Start();

        using var client = new HttpClient
        {
            BaseAddress = new Uri("http://localhost:" + port + "/")
        };

        var response = await client.GetAsync("instrument-icons/60555.png");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Content.Headers.ContentType?.MediaType.ShouldBe("image/png");
        (await response.Content.ReadAsByteArrayAsync())
            .ShouldBe(new byte[] { 1, 2, 3 });
    }

    [Fact]
    public async Task OpenApiDocumentIsAvailableWithoutBearerToken()
    {
        var port = GetFreePort();
        using var server = new RemoteControlServer(new FakeApi(), port, "test-token");
        server.Start();

        using var client = new HttpClient
        {
            BaseAddress = new Uri("http://localhost:" + port + "/")
        };

        var response = await client.GetAsync("openapi.json");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Content.Headers.ContentType?.MediaType.ShouldBe("application/json");

        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        document.RootElement
            .GetProperty("info")
            .GetProperty("title")
            .GetString()
            .ShouldBe("MidiBard 2 Remote Control API");
    }

    [Fact]
    public async Task SongRequestPagesAndApiWorkWithoutBearerToken()
    {
        var port = GetFreePort();
        var requests = new FakeSongRequests();
        using var server = new RemoteControlServer(new FakeApi(), port, "test-token", requests);
        server.Start();

        using var client = new HttpClient
        {
            BaseAddress = new Uri("http://localhost:" + port + "/")
        };

        var page = await client.GetAsync("request");
        page.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await page.Content.ReadAsStringAsync()).ShouldContain("/requests.js");

        // Management moved into the controller's "Song requests" tab.
        var adminPage = await client.GetAsync("request/admin");
        adminPage.StatusCode.ShouldBe(HttpStatusCode.NotFound);

        var catalog = await client.GetAsync("api/requests/v1/catalog");
        catalog.StatusCode.ShouldBe(HttpStatusCode.OK);
        using (var catalogJson = JsonDocument.Parse(await catalog.Content.ReadAsStringAsync()))
        {
            var song = catalogJson.RootElement.GetProperty("songs")[0];
            song.GetProperty("releaseYear").GetInt32().ShouldBe(2010);
            song.GetProperty("tags")[0].GetString().ShouldBe("rock");
            song.TryGetProperty("fileName", out _).ShouldBeFalse();
        }

        using var stateRequest = new HttpRequestMessage(HttpMethod.Get, "api/requests/v1/state?since=4&timeoutMs=10");
        stateRequest.Headers.Add("X-Requester-Id", "0123456789abcdef0123456789abcdef");
        stateRequest.Headers.Add("X-Forwarded-For", "1.1.1.1, 203.0.113.9");
        var state = await client.SendAsync(stateRequest);
        state.StatusCode.ShouldBe(HttpStatusCode.OK);
        requests.LastSince.ShouldBe(4);
        requests.LastCaller!.RequesterId.ShouldBe("0123456789abcdef0123456789abcdef");
        requests.LastCaller.ClientAddress.ShouldBe("203.0.113.9");

        var created = await client.PostAsync(
            "api/requests/v1/requests",
            new StringContent("""{"songId":11,"nickname":"Momo"}""", Encoding.UTF8, "application/json"));
        created.StatusCode.ShouldBe(HttpStatusCode.OK);
        requests.LastCreate!.Nickname.ShouldBe("Momo");

        var limited = await client.PostAsync(
            "api/requests/v1/requests",
            new StringContent("""{"songId":99}""", Encoding.UTF8, "application/json"));
        ((int)limited.StatusCode).ShouldBe(429);
        using (var errorJson = JsonDocument.Parse(await limited.Content.ReadAsStringAsync()))
            errorJson.RootElement.GetProperty("code").GetString().ShouldBe("request_limit");

        var cancelled = await client.PostAsync(
            "api/requests/v1/requests/cancel",
            new StringContent("""{"requestId":1}""", Encoding.UTF8, "application/json"));
        cancelled.StatusCode.ShouldBe(HttpStatusCode.NoContent);

        var unknown = await client.GetAsync("api/requests/v1/playback/play");
        unknown.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task SongRequestAdminApiRequiresBearerToken()
    {
        var port = GetFreePort();
        var api = new FakeApi();
        using var server = new RemoteControlServer(api, port, "test-token", new FakeSongRequests());
        server.Start();

        using var client = new HttpClient
        {
            BaseAddress = new Uri($"http://localhost:{port}/api/v1/")
        };

        (await client.GetAsync("requests")).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);

        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", "test-token");

        var admin = await client.GetAsync("requests?since=2&timeoutMs=10");
        admin.StatusCode.ShouldBe(HttpStatusCode.OK);
        api.RequestedSongRequestsSince.ShouldBe(2);

        var settings = await client.PostAsync(
            "requests/settings",
            new StringContent("""{"enabled":true,"maxPendingPerRequester":999}""", Encoding.UTF8, "application/json"));
        settings.StatusCode.ShouldBe(HttpStatusCode.OK);
        using (var json = JsonDocument.Parse(await settings.Content.ReadAsStringAsync()))
        {
            json.RootElement.GetProperty("settings").GetProperty("maxPendingPerRequester").GetInt32().ShouldBe(50);
        }

        var removed = await client.PostAsync(
            "requests/remove",
            new StringContent("""{"requestId":8}""", Encoding.UTF8, "application/json"));
        removed.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        api.RemovedRequestId.ShouldBe(8);

        var cleared = await client.PostAsync(
            "requests/clear",
            new StringContent("{}", Encoding.UTF8, "application/json"));
        cleared.StatusCode.ShouldBe(HttpStatusCode.NoContent);

        var loaded = await client.PostAsync(
            "requests/load",
            new StringContent("{\"requestId\":5,\"play\":true}", Encoding.UTF8, "application/json"));
        loaded.StatusCode.ShouldBe(HttpStatusCode.OK);
        api.LoadedRequest.ShouldBe(new SongRequestLoadRequest(5, true));
    }

    [Theory]
    [InlineData(null, null, "127.0.0.1")]
    [InlineData("198.51.100.4", "1.1.1.1", "198.51.100.4")]
    [InlineData(null, "spoofed, 203.0.113.9", "203.0.113.9")]
    public void ClientAddressPrefersTunnelHeaders(string? cloudflare, string? forwarded, string expected)
    {
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (cloudflare != null) headers["CF-Connecting-IP"] = cloudflare;
        if (forwarded != null) headers["X-Forwarded-For"] = forwarded;

        RemoteControlServer.ResolveClientAddress(headers, "127.0.0.1").ShouldBe(expected);
    }

    private static int GetFreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    internal sealed class FakeApi :
        IRemoteControlApi,
        IRemoteControlWebAssetProvider
    {
        public Guid PlaybackId { get; } = Guid.NewGuid();
        public string? LoadedFileName { get; private set; }
        public int? RequestedPlaylistId { get; private set; }
        public int? LoadedPlaylistId { get; private set; }
        public int? LoadedSongId { get; private set; }
        public int PlayCalls { get; private set; }
        public int PauseCalls { get; private set; }
        public int PreviousCalls { get; private set; }
        public int NextCalls { get; private set; }
        public long? SeekPositionMs { get; private set; }
        public string? PlayMode { get; private set; }

        public Task<StatusResponse> GetStatusAsync() => Task.FromResult(
            new StatusResponse(
                7,
                new PlaybackStatusResponse("idle", "single", null),
                new EnsembleStatusResponse(
                    false,
                    false,
                    false,
                    true,
                    true),
                new PlayerStatusResponse(true, 23, "BRD", true),
                new PlaybackControlsResponse(
                    true,
                    false,
                    false,
                    false,
                    false,
                    false,
                    false,
                    false),
                new CurrentPlaylistResponse(4, "Recording", false)));

        public Task<PlaylistsResponse> GetPlaylistsAsync() => Task.FromResult(
            new PlaylistsResponse(
                new[] { new PlaylistSummaryResponse(4, "Recording", 1, 1234, true) }));

        public Task<PlaylistResponse> GetPlaylistAsync(int? playlistId)
        {
            RequestedPlaylistId = playlistId;
            return Task.FromResult(
                new PlaylistResponse(
                    4,
                    "Recording",
                    true,
                    false,
                    1,
                    1234,
                    new[]
                    {
                        new PlaylistSongResponse(
                            42,
                            1,
                            "Exact Song.mid",
                            "Exact Song",
                            "Composer",
                            2026,
                            1234,
                            0,
                            null,
                            false,
                            0,
                            Array.Empty<string>(),
                            string.Empty,
                            true,
                            "2026-09-01T00:00:00.0000000Z",
                            "2026-09-01T00:00:00.0000000Z"),
                    }));
        }

        public Task<LoadPlaybackResponse> LoadPlaybackAsync(LoadPlaybackRequest request)
        {
            LoadedFileName = request.FileName;
            return Task.FromResult(
                new LoadPlaybackResponse(
                    PlaybackId,
                    request.FileName ?? string.Empty,
                    1234));
        }

        public Task<LoadPlaybackResponse> LoadPlaylistSongAsync(LoadPlaylistSongRequest request)
        {
            LoadedPlaylistId = request.PlaylistId;
            LoadedSongId = request.SongId;
            return Task.FromResult(
                new LoadPlaybackResponse(PlaybackId, "Exact Song.mid", 1234));
        }

        public Task PlayAsync(PlaybackHandleRequest request)
        {
            PlayCalls++;
            return Task.CompletedTask;
        }

        public Task PauseAsync(PlaybackHandleRequest request)
        {
            PauseCalls++;
            return Task.CompletedTask;
        }

        public Task StopAsync(PlaybackHandleRequest request) => Task.CompletedTask;

        public Task PreviousAsync(PlaybackHandleRequest request)
        {
            PreviousCalls++;
            return Task.CompletedTask;
        }

        public Task NextAsync(PlaybackHandleRequest request)
        {
            NextCalls++;
            return Task.CompletedTask;
        }

        public Task SeekAsync(SeekPlaybackRequest request)
        {
            SeekPositionMs = request.PositionMs;
            return Task.CompletedTask;
        }

        public Task SetPlayModeAsync(SetPlayModeRequest request)
        {
            PlayMode = request.PlayMode;
            return Task.CompletedTask;
        }

        public Task<EnsembleVisualizationResponse>
            GetEnsembleVisualizationAsync()
            => Task.FromResult(
                new EnsembleVisualizationResponse(
                    PlaybackId,
                    new[]
                    {
                        new EnsembleInstrumentResponse(
                            5,
                            60555,
                            "Flute",
                            "Bard One·Gilgamesh"),
                    }));

        public Task<RemoteControlWebAsset?> GetInstrumentIconAsync(int iconId)
            => Task.FromResult(
                iconId == 60555
                    ? new RemoteControlWebAsset(
                        "image/png",
                        new byte[] { 1, 2, 3 })
                    : null);

        public Task BeginEnsembleReadyCheckAsync(PlaybackHandleRequest request)
            => Task.CompletedTask;

        public EventPollResponse PollEvents(long afterSequence, int timeoutMs)
            => new(Array.Empty<PlaybackEventResponse>(), 7);

        public long? RequestedSongRequestsSince { get; private set; }
        public long? RemovedRequestId { get; private set; }

        public Task<SongRequestAdminStateResponse> GetSongRequestsAsync(long? sinceVersion, int timeoutMs)
        {
            RequestedSongRequestsSince = sinceVersion;
            return Task.FromResult(AdminState(new SongRequestOptions { Enabled = true }));
        }

        public Task<SongRequestAdminStateResponse> UpdateSongRequestSettingsAsync(SongRequestOptions settings)
            => Task.FromResult(AdminState(settings.Normalized()));

        public Task RemoveSongRequestAsync(SongRequestRemoveRequest request)
        {
            RemovedRequestId = request.RequestId;
            return Task.CompletedTask;
        }

        public Task MoveSongRequestAsync(SongRequestMoveRequest request) => Task.CompletedTask;

        public Task ClearSongRequestsAsync(SongRequestClearRequest request) => Task.CompletedTask;

        public SongRequestLoadRequest? LoadedRequest { get; private set; }

        public Task<LoadPlaybackResponse> LoadSongRequestAsync(SongRequestLoadRequest request)
        {
            LoadedRequest = request;
            return Task.FromResult(new LoadPlaybackResponse(PlaybackId, "Exact Song.mid", 1000));
        }

        private static SongRequestAdminStateResponse AdminState(SongRequestOptions settings)
            => new(
                3,
                settings,
                "Recording",
                null,
                Array.Empty<SongRequestAdminQueueItemResponse>(),
                new SongRequestLinksResponse("http://localhost:3333/request", null));
    }

    private sealed class FakeSongRequests : ISongRequestPublicApi
    {
        public SongRequestCaller? LastCaller { get; private set; }
        public SongRequestCreateRequest? LastCreate { get; private set; }
        public long? LastSince { get; private set; }

        public Task<SongRequestCatalogResponse> GetCatalogAsync()
            => Task.FromResult(new SongRequestCatalogResponse(
                4,
                "Recording",
                "4:1:0",
                new[] { new SongRequestCatalogSongResponse(11, "Exact Song", "Artist", 2010, 1000, new[] { "rock" }) }));

        public Task<SongRequestPublicStateResponse> GetPublicStateAsync(
            SongRequestCaller caller,
            long? sinceVersion,
            int timeoutMs,
            CancellationToken cancellationToken)
        {
            LastCaller = caller;
            LastSince = sinceVersion;
            return Task.FromResult(new SongRequestPublicStateResponse(
                5,
                true,
                true,
                "Recording",
                "4:1:0",
                null,
                Array.Empty<SongRequestQueueItemResponse>(),
                Array.Empty<SongRequestCooldownResponse>(),
                new SongRequestLimitsResponse(2, 30, 30, 30, 0, true),
                new SongRequestRequesterResponse("Guest-ABCD", 0, 0)));
        }

        public Task<SongRequestQueueItemResponse> CreateRequestAsync(
            SongRequestCaller caller,
            SongRequestCreateRequest request)
        {
            LastCaller = caller;
            LastCreate = request;
            if (request.SongId == 99)
                throw SongRequestService.Rejected(new SongRequestAddResult(null, SongRequestRejection.RequesterLimit));

            return Task.FromResult(new SongRequestQueueItemResponse(
                1, 1, request.SongId, "Exact Song", "Artist", 1000, request.Nickname ?? "Guest-ABCD", true, 0));
        }

        public Task CancelRequestAsync(SongRequestCaller caller, SongRequestCancelRequest request)
        {
            LastCaller = caller;
            return Task.CompletedTask;
        }
    }
}
