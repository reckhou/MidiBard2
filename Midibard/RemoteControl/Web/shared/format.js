export function formatTime(milliseconds) {
    const totalSeconds = Math.max(0, Math.floor((milliseconds || 0) / 1000));
    const hours = Math.floor(totalSeconds / 3600);
    const minutes = Math.floor((totalSeconds % 3600) / 60);
    const seconds = String(totalSeconds % 60).padStart(2, "0");

    return hours > 0
        ? hours + ":" + String(minutes).padStart(2, "0") + ":" + seconds
        : minutes + ":" + seconds;
}

/** "now", "in 45s", "in 3 min", "in 1 h 05 min". */
export function formatStartsIn(milliseconds) {
    const seconds = Math.max(0, Math.round((milliseconds || 0) / 1000));
    if (seconds < 5) return "next up";
    if (seconds < 60) return "in " + seconds + "s";
    const minutes = Math.round(seconds / 60);
    if (minutes < 60) return "in " + minutes + " min";
    return "in " + Math.floor(minutes / 60) + " h " + String(minutes % 60).padStart(2, "0") + " min";
}

export function formatWait(seconds) {
    seconds = Math.max(0, Math.ceil(seconds || 0));
    if (seconds < 60) return seconds + "s";
    return Math.ceil(seconds / 60) + " min";
}

export function formatDate(value) {
    if (!value) return "-";
    const date = new Date(value);
    return Number.isNaN(date.getTime()) ? "-" : date.toLocaleString();
}

/** Lower-case and strip accents so "Pokémon" matches "pokemon". */
export function foldText(value) {
    return String(value ?? "")
        .normalize("NFD")
        .replace(/[̀-ͯ]/g, "")
        .toLowerCase();
}

/** "12s ago", "5 min ago", "2 h ago" relative to `now` (ms). */
export function formatAgo(isoDate, now = Date.now()) {
    const time = Date.parse(isoDate);
    if (!Number.isFinite(time)) return "-";
    const seconds = Math.max(0, Math.round((now - time) / 1000));
    if (seconds < 60) return seconds + "s ago";
    const minutes = Math.round(seconds / 60);
    if (minutes < 60) return minutes + " min ago";
    return Math.floor(minutes / 60) + " h ago";
}

/** Toast for a load-and-play response: says whether it started solo or as an ensemble ready check. */
export function startedToast(result, name) {
    const title = "“" + (name || result?.fileName || "song") + "”";
    if (result?.started === "ensemble") return "Loaded " + title + " — ensemble ready check sent.";
    if (result?.started === "solo") return "Playing " + title + " (solo).";
    return "Loaded " + title + ", but it could not be started.";
}
