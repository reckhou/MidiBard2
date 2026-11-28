/**
 * JSON request helper shared by the request pages. Errors carry `status` and `code`
 * from the server's { code, message } error body; non-JSON proxy pages are never shown.
 */
export async function requestJson(path, options = {}) {
    const headers = new Headers(options.headers || {});
    if (options.token) headers.set("Authorization", "Bearer " + options.token);
    if (options.requesterId) headers.set("X-Requester-Id", options.requesterId);
    if (options.body && !headers.has("Content-Type")) headers.set("Content-Type", "application/json");

    let response;
    try {
        response = await fetch(path, {
            method: options.method || "GET",
            body: options.body,
            headers,
            cache: "no-store",
            signal: options.signal
        });
    } catch (cause) {
        if (cause?.name === "AbortError") throw cause;
        const error = new Error("Unable to reach MidiBard. The performer may be offline.");
        error.code = "network_unreachable";
        throw error;
    }

    if (response.status === 204) return null;

    const contentType = response.headers.get("content-type") || "";
    let body = null;
    if (contentType.includes("application/json")) {
        try {
            body = await response.json();
        } catch {
            body = null;
        }
    }

    if (!response.ok || body == null) {
        const error = new Error(
            body?.message ||
            (response.status >= 500
                ? "MidiBard is unavailable right now (HTTP " + response.status + ")."
                : "Request failed (HTTP " + response.status + ")."));
        error.status = response.status;
        error.code = body?.code;
        throw error;
    }

    return body;
}

export function postJson(path, payload, options = {}) {
    return requestJson(path, { ...options, method: "POST", body: JSON.stringify(payload ?? {}) });
}

/** True for failures worth retrying silently (network, proxy, server restart). */
export function isTransient(error) {
    return error?.code === "network_unreachable" ||
        (typeof error?.status === "number" && error.status >= 500);
}

export const sleep = milliseconds => new Promise(resolve => setTimeout(resolve, milliseconds));
