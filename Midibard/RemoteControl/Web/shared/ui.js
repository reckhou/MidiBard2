import { h } from "/vendor/preact/index.js";

/**
 * Shared page header. `links` are [{ href, label, active }]; `connectionState` is
 * "online" | "reconnecting" | "offline" | null (hidden). `title` defaults to "MidiBard 2";
 * `subtitle` is optional.
 */
export function Topbar({ title = "MidiBard 2", subtitle = null, links = [], connectionState = null, right = null }) {
    return h("header", { class: "topbar" },
        h("a", { class: "brand", href: links[0]?.href || "/" },
            h("img", {
                class: "brand-mark",
                src: "/plugin-icon.png",
                alt: ""
            }),
            h("div", null,
                h("strong", null, title),
                subtitle ? h("span", null, subtitle) : null
            )
        ),
        h("nav", null,
            links.map(link => h("a", {
                key: link.href,
                href: link.href,
                class: link.active ? "active" : ""
            }, link.label)),
            right,
            connectionState == null ? null : h("span", { class: "connection " + connectionState },
                h("i", null),
                connectionState === "online"
                    ? "Connected"
                    : connectionState === "reconnecting"
                        ? "Reconnecting"
                        : "Disconnected")
        )
    );
}

export function ErrorBanner({ message, onDismiss }) {
    if (!message) return null;
    return h("div", { class: "error-banner", role: "alert" },
        h("span", null, message),
        h("button", { type: "button", onClick: onDismiss, "aria-label": "Dismiss error" }, "×")
    );
}

/** Short-lived confirmation messages ("Request added"). */
export function Toasts({ toasts }) {
    if (!toasts?.length) return null;
    return h("div", { class: "toasts", "aria-live": "polite" },
        toasts.map(toast => h("div", { key: toast.id, class: "toast toast-" + (toast.kind || "info") }, toast.message)));
}

let toastSequence = 0;

/** Adds a toast to `component.state.toasts` and removes it after a few seconds. */
export function pushToast(component, message, kind = "info", durationMs = 3500) {
    const id = ++toastSequence;
    component.setState(state => ({ toasts: [...(state.toasts || []), { id, message, kind }] }));
    setTimeout(() => {
        component.setState(state => ({ toasts: (state.toasts || []).filter(toast => toast.id !== id) }));
    }, durationMs);
}

export function ProgressBar({ value, max }) {
    const percent = max > 0 ? Math.min(100, Math.max(0, (value / max) * 100)) : 0;
    return h("div", { class: "progress", role: "progressbar", "aria-valuemin": 0, "aria-valuemax": 100, "aria-valuenow": Math.round(percent) },
        h("div", { class: "progress-fill", style: { width: percent + "%" } }));
}
