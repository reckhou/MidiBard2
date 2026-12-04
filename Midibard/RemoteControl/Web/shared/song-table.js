import { Component, h } from "/vendor/preact/index.js";

import {
    FILTER_PLACEHOLDERS,
    activeFilterCount,
    filterSongs,
    sortSongs
} from "/shared/song-filters.js";

/**
 * Virtualised, sortable song table with a quick search and combinable per-column filters.
 *
 * Column shape:
 *   {
 *     id, label,
 *     className?,            // applied to th and td
 *     hideOnMobile?,         // hidden below 760px
 *     sortValue?(song),      // enables sorting
 *     filter?: { type: "text"|"number"|"duration"|"tags"|"bool", value?(song), quickSearch? },
 *     render?(song, tools)   // tools.setFilter(columnId, value), tools.filters
 *   }
 *
 * Filtering state is controlled by the parent (filters, quickSearch, sort) so pages can
 * persist it in the URL. Keep `columns` stable between renders; pass `renderKey` for any
 * outside state that changes how rows look (loaded song, queued songs...).
 */
export class SongTable extends Component {
    state = { scrollTop: 0, showFilters: false };

    tableWrap = null;
    searchInput = null;
    scrollFrame = null;
    pendingScrollTop = 0;
    viewCache = null;

    componentDidMount() {
        if (activeFilterCount(this.props.filters) > 0) this.setState({ showFilters: true });
    }

    componentWillUnmount() {
        if (this.scrollFrame != null) cancelAnimationFrame(this.scrollFrame);
    }

    shouldComponentUpdate(nextProps, nextState) {
        if (nextState !== this.state) return true;
        for (const key of Object.keys(nextProps)) {
            if (typeof nextProps[key] === "function") continue;
            if (nextProps[key] !== this.props[key]) return true;
        }
        return false;
    }

    componentDidUpdate(previousProps) {
        const viewChanged =
            previousProps.viewKey !== this.props.viewKey ||
            previousProps.filters !== this.props.filters ||
            previousProps.quickSearch !== this.props.quickSearch ||
            previousProps.sortColumn !== this.props.sortColumn ||
            previousProps.sortAscending !== this.props.sortAscending;

        if (viewChanged && this.tableWrap && this.tableWrap.scrollTop !== 0) {
            this.pendingScrollTop = 0;
            this.tableWrap.scrollTop = 0;
            this.setState({ scrollTop: 0 });
        }
    }

    handleScroll(event) {
        this.pendingScrollTop = event.currentTarget.scrollTop;
        if (this.scrollFrame != null) return;

        this.scrollFrame = requestAnimationFrame(() => {
            this.scrollFrame = null;
            if (this.pendingScrollTop !== this.state.scrollTop) {
                this.setState({ scrollTop: this.pendingScrollTop });
            }
        });
    }

    visibleSongs() {
        const { songs, columns, filters, quickSearch, sortColumn, sortAscending } = this.props;
        const cache = this.viewCache;
        if (cache &&
            cache.songs === songs &&
            cache.filters === filters &&
            cache.quickSearch === quickSearch &&
            cache.sortColumn === sortColumn &&
            cache.sortAscending === sortAscending) {
            return cache.visible;
        }

        const filtered = filterSongs(songs || [], columns, filters, quickSearch);
        const sortBy = columns.find(column => column.id === sortColumn);
        const visible = sortBy ? sortSongs(filtered, sortBy, sortAscending) : filtered;

        this.viewCache = { songs, filters, quickSearch, sortColumn, sortAscending, visible };
        return visible;
    }

    setFilter = (columnId, value) => {
        this.props.onFilterChange?.(columnId, value);
        if (value) this.setState({ showFilters: true });
    };

    columnClass(column) {
        return (column.className || "") + (column.hideOnMobile ? " hide-sm" : "");
    }

    renderToolbar(resultCount) {
        const { columns, filters, quickSearch, songs } = this.props;
        const activeCount = activeFilterCount(filters);
        const filterable = columns.filter(column => column.filter);
        const total = songs?.length || 0;

        return h("div", { class: "table-toolbar" },
            h("div", { class: "table-toolbar-row" },
                h("div", { class: "quick-search" },
                    h("svg", { class: "quick-search-icon", viewBox: "0 0 16 16", "aria-hidden": "true" },
                        h("circle", { cx: "7", cy: "7", r: "4.5" }),
                        h("path", { d: "M10.5 10.5 14 14" })),
                    h("input", {
                        type: "search",
                        ref: element => { this.searchInput = element; },
                        placeholder: this.props.searchPlaceholder || "Search songs...",
                        "aria-label": this.props.searchPlaceholder || "Search songs",
                        value: quickSearch || "",
                        onInput: event => this.props.onQuickSearchChange?.(event.currentTarget.value)
                    }),
                    quickSearch
                        ? h("button", {
                            type: "button",
                            class: "quick-search-clear",
                            title: "Clear search",
                            "aria-label": "Clear search",
                            // Keep the focus (and caret) in the input while clicking.
                            onMouseDown: event => event.preventDefault(),
                            onClick: () => {
                                this.props.onQuickSearchChange?.("");
                                this.searchInput?.focus();
                            }
                        }, h("svg", { viewBox: "0 0 16 16", "aria-hidden": "true" },
                            h("path", { d: "M4 4l8 8M12 4l-8 8" })))
                        : null),
                h("button", {
                    type: "button",
                    class: "filter-toggle" + (this.state.showFilters ? " open" : "") + (activeCount ? " has-active" : ""),
                    "aria-expanded": this.state.showFilters ? "true" : "false",
                    onClick: () => this.setState({ showFilters: !this.state.showFilters })
                },
                    h("svg", { class: "filter-icon", viewBox: "0 0 16 16", "aria-hidden": "true" },
                        h("path", { d: "M1.5 2.5h13l-5 6v4.5l-3 1.5v-6z" })),
                    "Filters",
                    h("span", { class: "filter-caret", "aria-hidden": "true" }, this.state.showFilters ? "▴" : "▾"),
                    activeCount ? h("span", { class: "filter-count" }, activeCount) : null
                ),
                h("span", { class: "result-count" },
                    resultCount === total
                        ? total + " songs"
                        : resultCount + " of " + total)
            ),

            this.state.showFilters
                ? h("div", { class: "filter-panel" },
                    filterable.map(column => {
                        const type = column.filter.type;
                        const value = filters?.[column.id] || "";
                        return h("label", { class: "filter-field", key: column.id },
                            h("span", null, column.filterLabel || column.label),
                            type === "bool"
                                ? h("select", {
                                    value,
                                    onChange: event => this.setFilter(column.id, event.currentTarget.value)
                                },
                                    h("option", { value: "" }, "Any"),
                                    h("option", { value: "yes" }, "Yes"),
                                    h("option", { value: "no" }, "No"))
                                : h("input", {
                                    type: "search",
                                    class: value ? "active" : "",
                                    placeholder: column.filter.placeholder || FILTER_PLACEHOLDERS[type] || FILTER_PLACEHOLDERS.text,
                                    value,
                                    onInput: event => this.setFilter(column.id, event.currentTarget.value)
                                })
                        );
                    }),
                    h("div", { class: "filter-actions" },
                        h("button", {
                            type: "button",
                            class: "clear-filters-button",
                            disabled: !activeCount && !quickSearch,
                            title: "Clear the search and every filter",
                            onClick: () => this.props.onClearFilters?.()
                        },
                            h("svg", { viewBox: "0 0 16 16", "aria-hidden": "true" },
                                h("path", { d: "M4 4l8 8M12 4l-8 8" })),
                            "Clear all",
                            activeCount ? h("span", { class: "filter-count" }, activeCount) : null)
                    )
                )
                : null,

            !this.state.showFilters && activeCount
                ? h("div", { class: "filter-chips" },
                    filterable
                        .filter(column => String(filters?.[column.id] || "").trim())
                        .map(column => h("button", {
                            type: "button",
                            key: column.id,
                            class: "filter-chip",
                            title: "Remove filter",
                            onClick: () => this.setFilter(column.id, "")
                        }, h("b", null, (column.filterLabel || column.label) + ":"), " ", filters[column.id], " ×")))
                : null
        );
    }

    renderSpacer(height, key, colspan) {
        if (height <= 0) return null;
        return h("tr", { key, class: "virtual-spacer", "aria-hidden": "true" },
            h("td", { colspan, style: { height: height + "px" } }));
    }

    renderHeader(column) {
        const { sortColumn, sortAscending } = this.props;
        if (!column.sortValue) {
            return h("th", { key: column.id, class: this.columnClass(column) }, column.label);
        }

        const active = sortColumn === column.id;
        const marker = active ? (sortAscending ? " ↑" : " ↓") : " ↕";
        return h("th", { key: column.id, class: this.columnClass(column) },
            h("button", {
                type: "button",
                class: "sort-header" + (active ? " active" : ""),
                onClick: () => this.props.onSort?.(column.id)
            }, column.label + marker));
    }

    render() {
        const { columns, rowKey, rowClass, emptyText, tableClass } = this.props;
        const songs = this.visibleSongs();
        const rowHeight = this.props.rowHeight || 50;
        const overscan = 8;
        const viewportHeight = this.tableWrap?.clientHeight || 620;
        const startIndex = Math.max(0, Math.floor(this.state.scrollTop / rowHeight) - overscan);
        const endIndex = Math.min(songs.length, Math.ceil((this.state.scrollTop + viewportHeight) / rowHeight) + overscan);
        const tools = { setFilter: this.setFilter, filters: this.props.filters || {} };
        const hasQuery = !!(this.props.quickSearch?.trim() || activeFilterCount(this.props.filters));

        return h("div", { class: "song-table-shell" },
            this.renderToolbar(songs.length),
            h("div", {
                class: "song-table-wrap",
                ref: element => { this.tableWrap = element; },
                onScroll: event => this.handleScroll(event)
            },
                h("table", { class: "song-table " + (tableClass || "") },
                    h("thead", null, h("tr", null, columns.map(column => this.renderHeader(column)))),
                    h("tbody", null,
                        songs.length
                            ? [
                                this.renderSpacer(startIndex * rowHeight, "top-spacer", columns.length),
                                ...songs.slice(startIndex, endIndex).map(song =>
                                    h("tr", {
                                        key: rowKey(song),
                                        class: "song-row " + (rowClass?.(song) || ""),
                                        style: { height: rowHeight + "px" }
                                    }, columns.map(column =>
                                        h("td", { key: column.id, class: this.columnClass(column) },
                                            column.render
                                                ? column.render(song, tools)
                                                : String(column.sortValue?.(song) ?? "-"))))),
                                this.renderSpacer((songs.length - endIndex) * rowHeight, "bottom-spacer", columns.length)
                            ]
                            : h("tr", null,
                                h("td", { colspan: columns.length, class: "empty table-empty" },
                                    hasQuery ? "No songs match these filters." : (emptyText || "No songs.")))
                    )
                )
            )
        );
    }
}

/** Clickable tag chips; clicking one adds it to the column's tag filter. */
export function TagChips({ tags, onPick, max = 3 }) {
    if (!tags?.length) return h("span", { class: "muted" }, "-");
    const shown = tags.slice(0, max);
    return h("span", { class: "tag-chips", title: tags.join(", ") },
        shown.map(tag => h("button", {
            type: "button",
            key: tag,
            class: "tag-chip",
            onClick: event => { event.stopPropagation(); onPick?.(tag); }
        }, tag)),
        tags.length > max ? h("span", { class: "tag-more" }, "+" + (tags.length - max)) : null);
}

/** Adds `tag` to a comma-separated tag filter unless it is already there. */
export function appendTagFilter(current, tag) {
    const terms = String(current || "").split(",").map(term => term.trim()).filter(Boolean);
    if (terms.some(term => term.toLowerCase() === tag.toLowerCase())) return terms.join(", ");
    return [...terms, tag].join(", ");
}
