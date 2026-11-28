import { Component, h, render } from "/vendor/preact/index.js";

import { formatDate, formatTime, startedToast } from "/shared/format.js";
import { SongTable, TagChips, appendTagFilter } from "/shared/song-table.js";
import { RequestsManager } from "/shared/requests-manager.js";
import { ErrorBanner, Toasts, Topbar, pushToast } from "/shared/ui.js";

const TOKEN_KEY = "midibard.remote.token";
const API = "/api/v1";
const PLAY_MODES = [
    ["single", "Single"],
    ["single_repeat", "Single Repeat"],
    ["list_ordered", "List Ordered"],
    ["list_repeat", "List Repeat"],
    ["random", "Shuffle"]
];

const PLAY_MODE_DESCRIPTIONS = {
    single: "Stop after the current song.",
    single_repeat: "Replay the current song.",
    list_ordered: "Advance through the active playlist, then stop at the end.",
    list_repeat: "Advance through the active playlist and wrap at the end.",
    random: "Play every song once in a shuffled order before reshuffling."
};

function consumeUrlToken() {
    const query = new URLSearchParams(window.location.search);
    const hash = new URLSearchParams(
        window.location.hash.startsWith("#")
            ? window.location.hash.slice(1)
            : window.location.hash);
    const token = (hash.get("token") || query.get("token") || "").trim();
    if (!token) return null;

    query.delete("token");
    hash.delete("token");
    const queryString = query.toString();
    const hashString = hash.toString();
    window.history.replaceState(
        {},
        document.title,
        window.location.pathname +
        (queryString ? "?" + queryString : "") +
        (hashString ? "#" + hashString : ""));
    return token;
}

function estimatedPlaybackPosition(playback, statusReceivedAt, clock) {
    const nowPlaying = playback?.nowPlaying;
    if (!nowPlaying) return 0;
    const elapsed = playback?.state === "playing"
        ? Math.max(0, clock - statusReceivedAt)
        : 0;
    return Math.min(
        nowPlaying.durationMs,
        Math.max(0, nowPlaying.positionMs + elapsed));
}

function schemaLabel(schema) {
    if (!schema) return "-";
    if (schema.$ref) return schema.$ref.split("/").pop();
    if (schema.allOf?.[0]?.$ref) return schema.allOf[0].$ref.split("/").pop();
    if (schema.type === "array") return "Array<" + schemaLabel(schema.items) + ">";
    return schema.format ? schema.type + " (" + schema.format + ")" : (schema.type || "object");
}

function Nav({ connectionState }) {
    return h(Topbar, {
        subtitle: "Remote Control",
        links: [
            { href: "/", label: "Controller", active: location.pathname === "/" },
            { href: "/request", label: "Request page" },
            { href: "/docs/", label: "API Docs", active: location.pathname.startsWith("/docs") }
        ],
        connectionState
    });
}

class ApiDocs extends Component {
    state = { spec: null, error: null };

    async componentDidMount() {
        try {
            const response = await fetch("/openapi.json", { cache: "no-store" });
            if (!response.ok) throw new Error("OpenAPI request failed (" + response.status + ")");
            this.setState({ spec: await response.json() });
        } catch (error) {
            this.setState({ error: error.message || String(error) });
        }
    }

    render() {
        const { spec, error } = this.state;
        return h("div", null,
            h(Nav, { connectionState: null }),
            h("main", { class: "page docs-page" },
                h("section", { class: "hero compact" },
                    h("div", null,
                        h("p", { class: "eyebrow" }, "OPENAPI 3.0"),
                        h("h1", null, spec?.info?.title || "Remote Control API"),
                        h("p", null, spec?.info?.description || "Loading API contract…")
                    ),
                    h("a", { class: "secondary button-link", href: "/openapi.json" }, "Raw OpenAPI")
                ),
                h(ErrorBanner, { message: error, onDismiss: () => this.setState({ error: null }) }),
                !spec ? h("div", { class: "card loading" }, "Loading API documentation…") :
                    h("div", { class: "docs-layout" },
                        h("aside", { class: "card docs-summary" },
                            h("h2", null, "Authentication"),
                            h("p", null, "All /api/v1 operations require the MidiBard remote-control token as a Bearer token."),
                            h("code", null, "Authorization: Bearer <token>"),
                            h("h2", null, "Server"),
                            h("p", null, "The API is bound to loopback only. The relative server URL is ", h("code", null, "/"), "."),
                            h("h2", null, "Contract"),
                            h("p", null, "This page reads the OpenAPI document generated from the same endpoint registry the server executes.")
                        ),
                        h("section", { class: "endpoint-list" },
                            Object.entries(spec.paths || {}).flatMap(([path, methods]) =>
                                Object.entries(methods).map(([method, operation]) =>
                                    h("article", { class: "card endpoint", key: method + ":" + path },
                                        h("div", { class: "endpoint-heading" },
                                            h("span", { class: "method method-" + method }, method.toUpperCase()),
                                            h("code", { class: "endpoint-path" }, path)
                                        ),
                                        h("h3", null, operation.operationId),
                                        h("p", null, operation.description),
                                        operation.parameters?.length ? h("div", { class: "doc-section" },
                                            h("strong", null, "Query parameters"),
                                            h("ul", null, operation.parameters.map(parameter =>
                                                h("li", { key: parameter.name },
                                                    h("code", null, parameter.name), " - ", parameter.description,
                                                    " (", schemaLabel(parameter.schema), ")"
                                                )
                                            ))
                                        ) : null,
                                        operation.requestBody ? h("div", { class: "doc-section" },
                                            h("strong", null, "Request body"),
                                            h("code", null, schemaLabel(operation.requestBody.content?.["application/json"]?.schema))
                                        ) : null,
                                        h("div", { class: "doc-section" },
                                            h("strong", null, "Responses"),
                                            h("div", { class: "response-chips" }, Object.entries(operation.responses || {}).map(([code, response]) =>
                                                h("span", { key: code }, h("b", null, code), " ", response.description)
                                            ))
                                        )
                                    )
                                )
                            )
                        )
                    )
            )
        );
    }
}

class NowPlayingCard extends Component {
    state = { clock: Date.now(), seekPreview: null };
    ticker = null;

    componentDidMount() {
        this.ticker = setInterval(() => this.setState({ clock: Date.now() }), 250);
    }

    componentWillUnmount() {
        if (this.ticker) clearInterval(this.ticker);
    }

    render() {
        const {
            playback = {},
            ensemble = {},
            player = {},
            controls = {},
            currentPlaylist,
            busy
        } = this.props;
        const nowPlaying = playback.nowPlaying;
        const position = this.state.seekPreview ?? estimatedPlaybackPosition(
            playback,
            this.props.statusReceivedAt,
            this.state.clock);

        const state = playback.state || "idle";
        const durationMs = nowPlaying?.durationMs || 0;
        const progress = durationMs > 0 ? Math.min(100, (position / durationMs) * 100) : 0;
        const title = nowPlaying?.songName || nowPlaying?.fileName || "Nothing loaded";

        return h("section", { class: "card now-playing hero-card" },
            h("div", { class: "now-playing-head" },
                h("div", { class: "equalizer" + (state === "playing" ? " active" : ""), "aria-hidden": "true" },
                    h("i", null), h("i", null), h("i", null), h("i", null)),
                h("div", { class: "now-playing-text" },
                    h("p", { class: "eyebrow" }, "NOW PLAYING"),
                    h("h1", { title }, title),
                    h("p", { class: "muted" },
                        nowPlaying
                            ? (nowPlaying.artist || nowPlaying.fileName)
                            : "Load a song from the library below.")
                ),
                h("span", { class: "state state-" + state }, state)
            ),
            h("input", {
                class: "seek-slider",
                type: "range",
                min: 0,
                max: Math.max(0, durationMs),
                step: 100,
                value: Math.round(position),
                style: { "--progress": progress + "%" },
                disabled: !nowPlaying || !controls.canSeek || busy,
                "aria-label": "Playback position",
                onInput: event => this.setState({
                    seekPreview: Number(event.currentTarget.value)
                }),
                onChange: event => {
                    const positionMs = Number(event.currentTarget.value);
                    this.setState({ seekPreview: null });
                    this.props.onSeek(positionMs);
                }
            }),
            h("div", { class: "time-row" },
                h("span", null, formatTime(position)),
                h("span", null, formatTime(durationMs))
            ),
            h("div", { class: "controls" },
                h("button", {
                    title: "Previous",
                    disabled: !controls.canPrevious || busy,
                    onClick: this.props.onPrevious
                }, "⏮ Previous"),
                h("button", {
                    class: "primary",
                    disabled: !controls.canPlay || busy,
                    onClick: this.props.onPlay
                }, "▶ Play (Solo)"),
                h("button", {
                    disabled: !controls.canPause || busy,
                    onClick: this.props.onPause
                }, "❚❚ Pause"),
                h("button", {
                    disabled: !controls.canStop || busy,
                    onClick: this.props.onStop
                }, "■ Stop"),
                h("button", {
                    title: "Next (song requests play first)",
                    disabled: !controls.canNext || busy,
                    onClick: this.props.onNext
                }, "Next ⏭"),
                h("button", {
                    class: "ensemble-button",
                    disabled: !controls.canStartEnsemble || busy,
                    onClick: this.props.onEnsemble
                }, "▶ Play (Ensemble) ♪")
            ),
            h("div", { class: "sequence-panel" },
                h("div", { class: "sequence-heading" },
                    h("span", { class: "eyebrow" }, "SEQUENCE"),
                    h("span", { class: "sequence-playlist" },
                        "Active playlist: ",
                        h("strong", null, currentPlaylist?.name || "-")
                    )
                ),
                h("div", { class: "sequence-controls" },
                    h("label", { class: "sequence-mode" },
                        h("span", null, "After song"),
                        h("select", {
                            value: playback.playMode || "single",
                            disabled: busy,
                            onChange: event => this.props.onPlayMode(
                                event.currentTarget.value)
                        }, PLAY_MODES.map(([value, label]) =>
                            h("option", { value, key: value }, label)
                        ))
                    ),
                    h("div", { class: "sequence-description" },
                        PLAY_MODE_DESCRIPTIONS[playback.playMode] ||
                        PLAY_MODE_DESCRIPTIONS.single
                    )
                )
            ),
            h("div", { class: "status-chips" },
                h("span", { class: "chip" + (player.canPerform ? " on" : "") }, "Job ", h("b", null, player.classJobAbbreviation || "-")),
                h("span", { class: "chip" + (ensemble.inParty ? " on" : "") }, ensemble.inParty ? "In party" : "Solo"),
                h("span", { class: "chip" + (ensemble.isPartyLeader ? " on" : "") }, ensemble.isPartyLeader ? "Party leader" : "Not leader"),
                h("span", { class: "chip" + (ensemble.monitoringEnabled ? " on" : "") }, "Monitoring ", ensemble.monitoringEnabled ? "on" : "off"),
                h("span", { class: "chip" + (ensemble.syncClientsEnabled ? " on" : "") }, "Sync ", ensemble.syncClientsEnabled ? "on" : "off")
            )
        );
    }
}

const PREFS_KEY = "midibard.remote.layout";

function loadPrefs() {
    const defaults = { tab: "library" };
    try {
        const saved = JSON.parse(localStorage.getItem(PREFS_KEY) || "{}");
        return { ...defaults, tab: saved.tab === "requests" ? "requests" : "library" };
    } catch {
        return defaults;
    }
}

function savePrefs(prefs) {
    try {
        localStorage.setItem(PREFS_KEY, JSON.stringify(prefs));
    } catch {
        // Private mode: preferences last for this page view only.
    }
}

/** `#tab=requests` (used by the in-game link) opens a tab; removed from the URL after reading. */
function consumeUrlTab() {
    const hash = new URLSearchParams(window.location.hash.replace(/^#/, ""));
    const tab = hash.get("tab");
    if (!tab) return null;
    hash.delete("tab");
    const hashString = hash.toString();
    window.history.replaceState({}, document.title,
        window.location.pathname + window.location.search + (hashString ? "#" + hashString : ""));
    return tab === "requests" ? "requests" : "library";
}

function EnsemblePanel({ playback = {}, visualization }) {
    const nowPlaying = playback.nowPlaying;
    if (!nowPlaying ||
        !visualization ||
        visualization.playbackId !== nowPlaying.playbackId) {
        return null;
    }

    const instruments = (visualization.instruments || []).filter(i => i.performerName);
    return h("section", { class: "card ensemble-card" },
        h("div", { class: "section-heading ensemble-heading" },
            h("div", null,
                h("p", { class: "eyebrow" }, "ENSEMBLE"),
                h("h2", null, "Instruments")
            ),
            h("span", { class: "muted small" },
                instruments.length + (instruments.length === 1 ? " part" : " parts"))
        ),
        instruments.length
            ? h("div", { class: "ensemble-instrument-grid" },
                instruments.map((instrument, index) =>
                    h("div", {
                        class: "ensemble-instrument",
                        key:
                            (instrument.performerName || "unassigned") +
                            ":" + instrument.instrumentId + ":" + index
                    },
                        h("span", {
                            class: "ensemble-instrument-icon-shell",
                            "aria-hidden": "true"
                        },
                            h("span", {
                                class: "ensemble-instrument-icon-fallback"
                            }, "♪"),
                            instrument.iconId > 0
                                ? h("img", {
                                    class: "ensemble-instrument-icon",
                                    src: "/instrument-icons/" + instrument.iconId + ".png",
                                    alt: "",
                                    loading: "lazy",
                                    onError: event => event.currentTarget.remove()
                                })
                                : null
                        ),
                        h("span", { class: "ensemble-instrument-text" },
                            h("strong", {
                                title: instrument.instrumentName || "Unknown instrument"
                            }, instrument.instrumentName || "Unknown instrument"),
                            h("small", {
                                title: instrument.performerName || "Unassigned"
                            }, instrument.performerName || "Unassigned")
                        )
                    )
                )
            )
            : h("p", { class: "empty ensemble-empty" },
                "No enabled ensemble parts for this playback.")
    );
}

function loadedIdentity(nowPlaying) {
    return [
        nowPlaying?.playlistId ?? null,
        nowPlaying?.songId ?? null,
        nowPlaying?.fileName ?? null
    ].join(":");
}

class PlaylistBrowser extends Component {
    columns = [
        {
            id: "position",
            label: "#",
            className: "number-column",
            sortValue: song => song.position || 0,
            render: song => song.position
        },
        {
            id: "name",
            label: "Name",
            className: "name-column",
            sortValue: song => (song.name || song.fileName || "").toLowerCase(),
            filter: { type: "text", quickSearch: true, value: song => (song.name || "") + " " + (song.fileName || "") },
            render: song => [
                h("strong", { key: "n" }, song.name || song.fileName),
                song.name && song.fileName !== song.name + ".mid"
                    ? h("small", { key: "f" }, song.fileName)
                    : null
            ]
        },
        {
            id: "artist",
            label: "Artist",
            className: "artist-column",
            sortValue: song => (song.artist || "").toLowerCase(),
            filter: { type: "text", quickSearch: true, value: song => song.artist },
            render: (song, tools) => song.artist
                ? h("button", {
                    type: "button",
                    class: "cell-link",
                    title: "Only show " + song.artist,
                    onClick: () => tools.setFilter("artist", song.artist)
                }, song.artist)
                : "-"
        },
        {
            id: "year",
            label: "Year",
            className: "year-column",
            sortValue: song => song.releaseYear || 0,
            filter: { type: "number", value: song => song.releaseYear || null },
            render: song => song.releaseYear > 0 ? String(song.releaseYear) : "-"
        },
        {
            id: "tags",
            label: "Tags",
            className: "tags-column",
            sortValue: song => (song.tags || []).join(", ").toLowerCase(),
            filter: { type: "tags", quickSearch: true, value: song => song.tags || [] },
            render: (song, tools) => h(TagChips, {
                tags: song.tags,
                onPick: tag => tools.setFilter("tags", appendTagFilter(tools.filters.tags, tag))
            })
        },
        {
            id: "durationMs",
            label: "Duration",
            sortValue: song => song.durationMs || 0,
            filter: { type: "duration", value: song => (song.durationMs || 0) / 1000 },
            render: song => formatTime(song.durationMs)
        },
        {
            id: "playCount",
            label: "Plays",
            sortValue: song => song.playCount || 0,
            filter: { type: "number", value: song => song.playCount || 0, placeholder: "0 · >5" },
            render: song => song.playCount ?? 0
        },
        {
            id: "lastPlayedAt",
            label: "Last Played",
            className: "date-cell",
            sortValue: song => song.lastPlayedAt ? Date.parse(song.lastPlayedAt) || 0 : 0,
            render: song => formatDate(song.lastPlayedAt)
        },
        {
            id: "isPlayed",
            label: "Played",
            className: "center-cell",
            sortValue: song => song.isPlayed ? 1 : 0,
            filter: { type: "bool", value: song => song.isPlayed },
            render: song => song.isPlayed ? "✓" : "-"
        },
        {
            id: "rating",
            label: "Rating",
            className: "rating-cell",
            sortValue: song => song.rating || 0,
            filter: { type: "number", value: song => song.rating || 0, placeholder: ">=4" },
            render: song => song.rating > 0 ? "★".repeat(Math.min(5, song.rating)) : "-"
        },
        {
            id: "fileModifiedAt",
            label: "File Modified",
            className: "date-cell",
            sortValue: song => song.fileModifiedAt ? Date.parse(song.fileModifiedAt) || 0 : 0,
            render: song => formatDate(song.fileModifiedAt)
        },
        {
            id: "action",
            label: "Action",
            className: "action-column",
            render: song => this.renderLoadButton(song)
        }
    ];

    isLoaded(song) {
        const { playlist, nowPlaying } = this.props;
        const exactLoaded =
            nowPlaying?.playlistId === playlist.id &&
            nowPlaying?.songId === song.songId;
        const legacyLoaded =
            nowPlaying?.songId == null &&
            playlist.isCurrent &&
            nowPlaying?.fileName === song.fileName;
        return exactLoaded || legacyLoaded;
    }

    renderLoadButton(song) {
        const loaded = this.isLoaded(song);
        const playing = loaded && this.props.playbackState === "playing";
        const rowCanLoad = !!this.props.canLoad && song.isValid && !this.props.busy;

        if (loaded) {
            return h("span", {
                class: "load-state " + (playing ? "load-state-playing" : "load-state-loaded"),
                title: playing ? "This song is playing." : "This song is loaded."
            }, playing ? "♪ Playing" : "✓ Loaded");
        }

        const invalidHint = !song.isValid ? "MidiBard reports this song file as invalid." : null;
        return h("div", { class: "row-actions" },
            h("button", {
                type: "button",
                class: "load-button",
                disabled: !rowCanLoad,
                title: invalidHint || "Load this song (then use Play or Ensemble).",
                onClick: () => this.props.onLoadSong(song, false)
            }, "Load"),
            h("button", {
                type: "button",
                class: "play-button",
                disabled: !rowCanLoad,
                title: invalidHint || "Load and start now: ensemble ready check when you lead the party, otherwise solo.",
                onClick: () => this.props.onLoadSong(song, true)
            }, "▶ Play"));
    }

    render() {
        const {
            playlist,
            playlists = [],
            selectedPlaylistId,
            currentPlaylist,
            canLoad,
            busy,
            nowPlaying,
        } = this.props;

        return h("section", { class: "card library-card" },
            h("div", { class: "panel-header" },
                h("div", { class: "panel-title" },
                    h("p", { class: "eyebrow" }, playlist?.isCurrent ? "LIBRARY · ACTIVE PLAYLIST" : "LIBRARY"),
                    h("h2", null, playlist?.name || "Select a playlist"),
                    playlist
                        ? h("p", { class: "muted small" },
                            playlist.songCount + " songs · " + formatTime(playlist.durationMs))
                        : null
                ),
                h("div", { class: "panel-tools" },
                    h("select", {
                        class: "playlist-select",
                        "aria-label": "Playlist",
                        value: selectedPlaylistId ?? "",
                        disabled: busy || !playlists.length,
                        onChange: event => this.props.onSelectPlaylist(Number(event.currentTarget.value))
                    }, playlists.length
                        ? playlists.map(item => h("option", { key: item.id, value: item.id },
                            (item.isCurrent ? "● " : "") + item.name + " (" + item.songCount + ")"))
                        : h("option", { value: "" }, "No playlists")),
                    h("button", {
                        type: "button",
                        class: "icon-button",
                        title: "Refresh playlists",
                        disabled: busy,
                        onClick: this.props.onRefresh
                    }, "↻"))
            ),

            [
                currentPlaylist?.isTemporary
                    ? h("div", { class: "temporary-playlist-note", key: "temporary" },
                        h("strong", null, "Active: "),
                        currentPlaylist.name)
                    : null,
                !playlist
                    ? h("p", { class: "empty", key: "empty" }, "Choose a playlist above.")
                    : h(SongTable, {
                        key: "table",
                        songs: playlist.songs,
                        columns: this.columns,
                        viewKey: playlist.id,
                        renderKey: loadedIdentity(nowPlaying) + ":" + this.props.playbackState + ":" + !!canLoad + ":" + !!busy,
                        rowKey: song => song.songId,
                        rowClass: song => (this.isLoaded(song)
                            ? (this.props.playbackState === "playing" ? "loaded playing " : "loaded ")
                            : "") + (!song.isValid ? "invalid" : ""),
                        filters: this.props.filters,
                        quickSearch: this.props.quickSearch,
                        sortColumn: this.props.sortColumn,
                        sortAscending: this.props.sortAscending,
                        tableClass: "controller-table",
                        searchPlaceholder: "Search name, artist, tag, or filename…",
                        emptyText: "This playlist is empty.",
                        onSort: this.props.onSort,
                        onFilterChange: this.props.onFilterChange,
                        onQuickSearchChange: this.props.onQuickSearchChange,
                        onClearFilters: this.props.onClearFilters
                    })
            ]
        );
    }
}

class RemoteController extends Component {
    state = {
        connected: false,
        connectionState: "offline",
        tokenInput: "",
        status: null,
        statusReceivedAt: 0,
        playlists: [],
        selectedPlaylistId: null,
        selectedPlaylist: null,
        ensembleVisualization: null,
        filters: {},
        quickSearch: "",
        sortColumn: null,
        sortAscending: true,
        error: null,
        busy: null,
        requests: null,
        toasts: [],
        prefs: loadPrefs()
    };

    apiToken = "";
    pollGeneration = 0;
    playlistRequestGeneration = 0;
    statusTimer = null;
    statusRefreshInFlight = false;

    componentDidMount() {
        document.addEventListener("visibilitychange", this.handleVisibilityChange);
        window.addEventListener("focus", this.handleWindowFocus);

        const urlTab = consumeUrlTab();
        if (urlTab) this.updatePrefs({ tab: urlTab });

        const urlToken = consumeUrlToken();
        if (urlToken) {
            this.connect(urlToken);
            return;
        }

        const savedToken = sessionStorage.getItem(TOKEN_KEY);
        if (savedToken) this.connect(savedToken);
    }

    componentWillUnmount() {
        this.pollGeneration++;
        this.playlistRequestGeneration++;
        if (this.statusTimer) clearInterval(this.statusTimer);
        document.removeEventListener("visibilitychange", this.handleVisibilityChange);
        window.removeEventListener("focus", this.handleWindowFocus);
    }

    handleVisibilityChange = () => {
        if (document.visibilityState === "visible") this.periodicRefreshStatus();
    };

    handleWindowFocus = () => {
        this.periodicRefreshStatus();
    };

    async rawRequest(token, path, options = {}) {
        const headers = new Headers(options.headers || {});
        headers.set("Authorization", "Bearer " + token);
        if (options.body && !headers.has("Content-Type")) headers.set("Content-Type", "application/json");

        let response;
        try {
            response = await fetch(path, { ...options, headers, cache: "no-store" });
        } catch {
            const error = new Error(
                "Unable to reach the MidiBard remote-control server. Check that MidiBard is running and Remote Control is enabled.");
            error.code = "network_unreachable";
            throw error;
        }

        if (response.status === 204) return null;

        const contentType = response.headers.get("content-type") || "";
        if (!contentType.includes("application/json")) {
            const error = new Error(
                response.ok
                    ? "Remote-control server returned an unexpected response."
                    : response.status >= 500
                        ? "Remote-control server unavailable (HTTP " + response.status + ")."
                        : "Remote-control request failed (HTTP " + response.status + ").");
            error.status = response.status;
            throw error;
        }

        let body = null;
        try {
            body = await response.json();
        } catch {
            const error = new Error("Remote-control server returned invalid JSON.");
            error.status = response.status;
            throw error;
        }

        if (!response.ok) {
            const error = new Error(
                body?.message ||
                (response.status >= 500
                    ? "Remote-control server unavailable (HTTP " + response.status + ")."
                    : "Remote-control request failed (HTTP " + response.status + ")."));
            error.status = response.status;
            error.code = body?.code;
            throw error;
        }
        return body;
    }

    request(path, options) {
        return this.rawRequest(this.apiToken, path, options);
    }

    async fetchEnsembleVisualization(token, status) {
        const playbackId = status?.playback?.nowPlaying?.playbackId;
        if (!playbackId) return null;

        try {
            const visualization = await this.rawRequest(
                token,
                API + "/ensemble/visualization");
            return visualization?.playbackId === playbackId
                ? visualization
                : null;
        } catch (error) {
            if (error.status === 409) return null;
            if (error.status === 401) throw error;
            this.setState({
                error:
                    "Ensemble visualization unavailable: " +
                    (error.message || String(error))
            });
            return null;
        }
    }

    async connect(tokenOverride) {
        const token = (tokenOverride || this.state.tokenInput).trim();
        if (!token) {
            this.setState({ error: "Enter the remote-control token shown in MidiBard settings." });
            return;
        }

        this.setState({ busy: "connect", error: null });
        try {
            const [status, playlistsResponse] = await Promise.all([
                this.rawRequest(token, API + "/status"),
                this.rawRequest(token, API + "/playlists")
            ]);
            const playlists = playlistsResponse.playlists || [];
            const currentId = status.currentPlaylist?.isTemporary ? null : status.currentPlaylist?.id;
            const selectedPlaylistId =
                playlists.some(playlist => playlist.id === currentId)
                    ? currentId
                    : (playlists[0]?.id ?? null);
            const selectedPlaylist = selectedPlaylistId == null
                ? null
                : await this.rawRequest(
                    token,
                    API + "/playlist?playlistId=" + encodeURIComponent(selectedPlaylistId));
            const ensembleVisualization =
                await this.fetchEnsembleVisualization(token, status);

            this.apiToken = token;
            sessionStorage.setItem(TOKEN_KEY, token);
            this.setState({
                connected: true,
                connectionState: "online",
                tokenInput: "",
                status,
                statusReceivedAt: Date.now(),
                playlists,
                selectedPlaylistId,
                selectedPlaylist,
                ensembleVisualization,
                busy: null
            });

            this.startTimers();
            const generation = ++this.pollGeneration;
            this.pollEvents(generation, status.latestEventSequence || 0);
            this.pollRequests(generation);
        } catch (error) {
            this.apiToken = "";
            sessionStorage.removeItem(TOKEN_KEY);
            this.setState({
                connected: false,
                connectionState: "offline",
                busy: null,
                error: error.message || String(error)
            });
        }
    }

    disconnect(message = null) {
        this.apiToken = "";
        sessionStorage.removeItem(TOKEN_KEY);
        this.pollGeneration++;
        this.playlistRequestGeneration++;
        if (this.statusTimer) clearInterval(this.statusTimer);
        this.statusTimer = null;
        this.setState({
            connected: false,
            connectionState: "offline",
            status: null,
            playlists: [],
            selectedPlaylistId: null,
            selectedPlaylist: null,
            ensembleVisualization: null,
            requests: null,
            busy: null,
            error: message
        });
    }

    /** Long-polls the song-request queue for the summary card. */
    async pollRequests(generation) {
        let since = null;
        let failures = 0;
        while (generation === this.pollGeneration) {
            try {
                const query = since == null ? "" : "?since=" + since + "&timeoutMs=25000";
                const requests = await this.request(API + "/requests" + query);
                if (generation !== this.pollGeneration) return;
                failures = 0;
                since = requests.version;
                this.setState({ requests });
            } catch (error) {
                if (generation !== this.pollGeneration) return;
                // 401 is handled by the event poll; 404 means a plugin without requests.
                if (error.status === 401 || error.status === 404) return;
                failures++;
                since = null;
                await new Promise(resolve => setTimeout(resolve, Math.min(15000, 1000 * failures)));
            }
        }
    }

    startTimers() {
        if (this.statusTimer) clearInterval(this.statusTimer);
        this.statusTimer = setInterval(() => this.periodicRefreshStatus(), 30000);
    }

    handleRequestError(error) {
        if (error.status === 401) {
            this.disconnect("The remote-control token is no longer valid.");
            return true;
        }
        this.setState({
            error: error.message || String(error),
            connectionState:
                error?.code === "network_unreachable" ||
                    (typeof error?.status === "number" && error.status >= 500)
                    ? "reconnecting"
                    : this.state.connectionState
        });
        return false;
    }

    async refreshStatus() {
        const previousCurrentId = this.state.status?.currentPlaylist?.id ?? null;
        const previousPlaybackId =
            this.state.status?.playback?.nowPlaying?.playbackId ?? null;
        const status = await this.request(API + "/status");
        const nextCurrentId = status.currentPlaylist?.id ?? null;
        const nextPlaybackId = status.playback?.nowPlaying?.playbackId ?? null;
        const ensembleVisualization =
            previousPlaybackId === nextPlaybackId
                ? this.state.ensembleVisualization
                : await this.fetchEnsembleVisualization(this.apiToken, status);
        this.setState({
            status,
            statusReceivedAt: Date.now(),
            ensembleVisualization,
            connectionState: "online"
        });

        if (previousCurrentId !== nextCurrentId) {
            await this.refreshPlaylists();
            const selectedId = this.state.selectedPlaylistId;
            if (selectedId != null &&
                (selectedId === previousCurrentId || selectedId === nextCurrentId)) {
                await this.refreshSelectedPlaylist(selectedId);
            }
        }

        return status;
    }

    async periodicRefreshStatus() {
        if (!this.state.connected || this.statusRefreshInFlight) return;
        this.statusRefreshInFlight = true;
        try {
            await this.refreshStatus();
        } catch (error) {
            this.handleRequestError(error);
        } finally {
            this.statusRefreshInFlight = false;
        }
    }

    async refreshPlaylists() {
        const response = await this.request(API + "/playlists");
        const playlists = response.playlists || [];
        this.setState({ playlists });

        const selectedId = this.state.selectedPlaylistId;
        if (selectedId != null && !playlists.some(playlist => playlist.id === selectedId)) {
            const currentId = this.state.status?.currentPlaylist?.isTemporary
                ? null
                : this.state.status?.currentPlaylist?.id;
            const replacementId = playlists.some(playlist => playlist.id === currentId)
                ? currentId
                : (playlists[0]?.id ?? null);

            if (replacementId == null) {
                this.setState({ selectedPlaylistId: null, selectedPlaylist: null });
            } else {
                await this.selectPlaylist(replacementId);
            }
        }
    }

    async refreshSelectedPlaylist(playlistId = this.state.selectedPlaylistId) {
        if (playlistId == null) {
            this.setState({ selectedPlaylist: null });
            return null;
        }
        const playlist = await this.request(
            API + "/playlist?playlistId=" + encodeURIComponent(playlistId));
        if (playlistId === this.state.selectedPlaylistId) {
            this.setState({ selectedPlaylist: playlist });
        }
        return playlist;
    }

    async selectPlaylist(playlistId) {
        if (playlistId === this.state.selectedPlaylistId && this.state.selectedPlaylist) return;

        const previousPlaylistId = this.state.selectedPlaylistId;
        const generation = ++this.playlistRequestGeneration;
        this.setState({ selectedPlaylistId: playlistId, error: null });

        try {
            const playlist = await this.request(
                API + "/playlist?playlistId=" + encodeURIComponent(playlistId));
            if (generation !== this.playlistRequestGeneration) return;

            this.setState({ selectedPlaylist: playlist });
        } catch (error) {
            if (generation !== this.playlistRequestGeneration) return;
            this.setState({ selectedPlaylistId: previousPlaylistId });
            this.handleRequestError(error);
        }
    }

    async pollEvents(generation, after) {
        let sequence = after;
        while (generation === this.pollGeneration) {
            try {
                const result = await this.request(API + "/events?after=" + sequence + "&timeoutMs=30000");
                sequence = result.latestSequence;
                if (this.state.connectionState !== "online") {
                    this.setState({ connectionState: "online" });
                }
                if (result.events?.length) {
                    const types = new Set(result.events.map(event => event.type));
                    const status = await this.refreshStatus();
                    if (types.has("playback_completed") || types.has("playback_stopped")) {
                        await this.refreshPlaylists();
                        if (this.state.selectedPlaylistId != null &&
                            this.state.selectedPlaylistId === status.currentPlaylist?.id) {
                            await this.refreshSelectedPlaylist();
                        }
                    }
                }
            } catch (error) {
                if (generation !== this.pollGeneration) return;
                if (error.status === 401) {
                    this.disconnect("The remote-control token is no longer valid.");
                    return;
                }
                if (error.status === 410) {
                    const status = await this.refreshStatus();
                    sequence = status.latestEventSequence || 0;
                    continue;
                }
                this.setState({
                    error: error.message || String(error),
                    connectionState:
                        error?.code === "network_unreachable" ||
                            (typeof error?.status === "number" && error.status >= 500)
                            ? "reconnecting"
                            : this.state.connectionState
                });
                await new Promise(resolve => setTimeout(resolve, 1000));
            }
        }
    }

    async perform(name, action, options = {}) {
        this.setState({ busy: name, error: null });
        try {
            const result = await action();
            await this.refreshStatus();
            if (options.refreshPlaylists) await this.refreshPlaylists();
            if (options.refreshSelected) await this.refreshSelectedPlaylist();
            this.setState({ busy: null });
            // A toast may be a function of the action's result (e.g. how a song was started).
            const toast = typeof options.toast === "function" ? options.toast(result) : options.toast;
            if (toast) pushToast(this, toast, "success");
        } catch (error) {
            if (!this.handleRequestError(error)) this.setState({ busy: null });
        }
    }

    playbackRequest(path) {
        const playbackId = this.state.status?.playback?.nowPlaying?.playbackId;
        if (!playbackId) return Promise.reject(new Error("No playback is loaded."));
        return this.request(path, { method: "POST", body: JSON.stringify({ playbackId }) });
    }

    seekPlayback(positionMs) {
        const playbackId = this.state.status?.playback?.nowPlaying?.playbackId;
        if (!playbackId) return Promise.reject(new Error("No playback is loaded."));
        return this.request(API + "/playback/seek", {
            method: "POST",
            body: JSON.stringify({ playbackId, positionMs: Math.round(positionMs) })
        });
    }

    setPlayMode(playMode) {
        return this.request(API + "/playback/play-mode", {
            method: "POST",
            body: JSON.stringify({ playMode })
        });
    }

    /** Loads a library song; with play=true also starts it (ensemble when leading the party, otherwise solo). */
    loadSong(song, play = false) {
        const playlistId = this.state.selectedPlaylist?.id;
        if (playlistId == null) return;
        const name = song.name || song.fileName;
        return this.perform(
            play ? "play-song" : "load",
            () => this.request(API + "/playback/load-song", {
                method: "POST",
                body: JSON.stringify({ playlistId, songId: song.songId, play })
            }),
            {
                refreshPlaylists: true,
                refreshSelected: true,
                toast: play ? result => startedToast(result, name) : "Loaded “" + name + "”."
            });
    }

    refreshLibrary() {
        return this.perform(
            "refresh",
            () => Promise.resolve(),
            { refreshPlaylists: true, refreshSelected: true });
    }

    // ── Tabs ──

    updatePrefs(change) {
        const prefs = { ...this.state.prefs, ...change };
        savePrefs(prefs);
        this.setState({ prefs });
    }

    // ── Song requests ──

    async refreshRequests() {
        try {
            this.setState({ requests: await this.request(API + "/requests") });
        } catch {
            // The long-poll keeps the tab up to date.
        }
    }

    /** Runs one request-management call with the controller's token, busy state and toasts. */
    requestAction(name, path, payload, options = {}) {
        const loadsSong = path === "/requests/load";
        return this.perform(
            name,
            async () => {
                const result = await this.request(API + path, { method: "POST", body: JSON.stringify(payload) });
                await this.refreshRequests();
                return result;
            },
            {
                ...options,
                refreshPlaylists: loadsSong,
                refreshSelected: loadsSong
            });
    }

    renderLibrary() {
        const { status, selectedPlaylist } = this.state;
        const playback = status?.playback || {};

        return h(PlaylistBrowser, {
            key: selectedPlaylist?.id ?? "no-playlist",
            playlist: selectedPlaylist,
            playlists: this.state.playlists,
            selectedPlaylistId: this.state.selectedPlaylistId,
            currentPlaylist: status?.currentPlaylist,
            filters: this.state.filters,
            quickSearch: this.state.quickSearch,
            sortColumn: this.state.sortColumn,
            sortAscending: this.state.sortAscending,
            canLoad: status?.controls?.canLoad,
            busy: !!this.state.busy,
            nowPlaying: playback.nowPlaying,
            playbackState: playback.state,
            onSelectPlaylist: playlistId => this.selectPlaylist(playlistId),
            onRefresh: () => this.refreshLibrary(),
            onFilterChange: (columnId, value) => this.setState(state => {
                const filters = { ...state.filters, [columnId]: value };
                if (!value) delete filters[columnId];
                return { filters };
            }),
            onQuickSearchChange: value => this.setState({ quickSearch: value }),
            onClearFilters: () => this.setState({ filters: {}, quickSearch: "" }),
            onSort: column => this.setSort(column),
            onLoadSong: (song, play) => this.loadSong(song, play)
        });
    }

    renderWorkspace() {
        const tab = this.state.prefs.tab === "requests" ? "requests" : "library";
        const requests = this.state.requests;
        const queueCount = requests?.queue?.length || 0;
        const requestStatus = !requests || !requests.settings?.enabled
            ? null
            : requests.settings.acceptingRequests ? "open" : "paused";

        const tabButton = (value, label, extra) => h("button", {
            type: "button",
            role: "tab",
            key: value,
            class: "tab" + (tab === value ? " active" : ""),
            "aria-selected": tab === value ? "true" : "false",
            onClick: () => this.updatePrefs({ tab: value })
        }, label, extra);

        return h("div", { class: "workspace" },
            h("div", { class: "workspace-bar" },
                h("div", { class: "tabs", role: "tablist" },
                    tabButton("library", "Library"),
                    tabButton("requests", "Song requests", [
                        requestStatus ? h("i", { key: "dot", class: "tab-dot tab-dot-" + requestStatus, title: requestStatus === "open" ? "Open" : "Paused" }) : null,
                        queueCount ? h("span", { key: "badge", class: "tab-badge" }, queueCount) : null
                    ]))),
            tab === "requests"
                ? h(RequestsManager, {
                    requests,
                    busy: !!this.state.busy,
                    canLoad: this.state.status?.controls?.canLoad,
                    onAction: (name, path, payload, options) => this.requestAction(name, path, payload, options),
                    onToast: message => pushToast(this, message, "success")
                })
                : this.renderLibrary());
    }

    setSort(column) {
        if (this.state.sortColumn === column) {
            this.setState({ sortAscending: !this.state.sortAscending });
        } else {
            this.setState({ sortColumn: column, sortAscending: true });
        }
    }

    renderLogin() {
        return h("main", { class: "page login-page" },
            h("section", { class: "card login-card" },
                h("p", { class: "eyebrow" }, "LOOPBACK REMOTE"),
                h("h1", null, "Connect to MidiBard"),
                h("p", null, "Enter the token shown under MidiBard Settings → Stream Support → Remote Control."),
                h("form", { onSubmit: event => { event.preventDefault(); this.connect(); } },
                    h("label", null, "Remote-control token"),
                    h("input", {
                        type: "password",
                        value: this.state.tokenInput,
                        autocomplete: "off",
                        spellcheck: false,
                        autofocus: true,
                        onInput: event => this.setState({ tokenInput: event.currentTarget.value })
                    }),
                    h("button", { class: "primary", type: "submit", disabled: this.state.busy === "connect" },
                        this.state.busy === "connect" ? "Connecting…" : "Connect")
                ),
                h(ErrorBanner, { message: this.state.error, onDismiss: () => this.setState({ error: null }) }),
                h("p", { class: "muted small" }, "The token is kept only in this browser session. MidiBard accepts connections from localhost only.")
            )
        );
    }

    renderController() {
        const { status, selectedPlaylist } = this.state;
        const playback = status?.playback || {};
        const nowPlaying = playback.nowPlaying;
        const ensemble = status?.ensemble || {};
        const player = status?.player || {};
        const controls = status?.controls || {};
        const busy = !!this.state.busy;
        const currentPlaylist = status?.currentPlaylist;

        return h("main", { class: "page controller-page" },
            h(Toasts, { toasts: this.state.toasts }),
            h(ErrorBanner, { message: this.state.error, onDismiss: () => this.setState({ error: null }) }),
            player.canPerform === false
                ? h("div", { class: "info-banner" },
                    h("strong", null, "Performance unavailable."),
                    h("span", null, " Switch to Bard to load or play songs."))
                : null,

            h(NowPlayingCard, {
                playback,
                ensemble,
                player,
                controls,
                currentPlaylist,
                busy,
                statusReceivedAt: this.state.statusReceivedAt,
                onPrevious: () => this.perform(
                    "previous",
                    () => this.playbackRequest(API + "/playback/previous")),
                onPlay: () => this.perform("play", () => this.playbackRequest(API + "/playback/play")),
                onPause: () => this.perform("pause", () => this.playbackRequest(API + "/playback/pause")),
                onStop: () => this.perform(
                    "stop",
                    () => this.playbackRequest(API + "/playback/stop"),
                    { refreshSelected: true }),
                onNext: () => this.perform(
                    "next",
                    () => this.playbackRequest(API + "/playback/next")),
                onSeek: positionMs => this.perform(
                    "seek",
                    () => this.seekPlayback(positionMs)),
                onPlayMode: playMode => this.perform(
                    "play-mode",
                    () => this.setPlayMode(playMode),
                    { toast: "After song: " + (PLAY_MODES.find(([value]) => value === playMode)?.[1] || playMode) }),
                onEnsemble: () => this.perform(
                    "ensemble",
                    () => this.playbackRequest(API + "/ensemble/ready-check"),
                    { toast: "Ensemble ready check sent." })
            }),

            h(EnsemblePanel, {
                playback,
                visualization: this.state.ensembleVisualization
            }),

            this.renderWorkspace(),

            h("footer", null,
                h("span", null, "Loopback-only remote control"),
                h("button", { class: "link-button", onClick: () => this.disconnect() }, "Disconnect")
            )
        );
    }

    render() {
        return h("div", null,
            h(Nav, {
                connectionState: this.state.connected
                    ? this.state.connectionState
                    : "offline"
            }),
            this.state.connected ? this.renderController() : this.renderLogin()
        );
    }
}

const root = document.getElementById("app");
render(location.pathname.startsWith("/docs") ? h(ApiDocs) : h(RemoteController), root);
