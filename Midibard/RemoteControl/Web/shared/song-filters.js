import { foldText } from "/shared/format.js";

/**
 * Column filters that combine with AND (e.g. tag "rock" + year "2010" + artist "x").
 *
 * Filter syntax by type:
 *   text      words must all appear; "!word" excludes          e.g.  final fantasy !remix
 *   number    value, range, comparison; "," means OR          e.g.  2010   2005-2012   >=2015   1999,2004
 *   duration  like number, in m:ss (a bare number = minutes)  e.g.  <4:00   2-5
 *   tags      every term must match a tag; "!tag" excludes    e.g.  rock, anime   !meme
 *   bool      "yes" / "no"
 */
export const FILTER_PLACEHOLDERS = {
    text: "contains...",
    number: "2010 · 2005-2012 · >2010",
    duration: "<4:00 · 2-5 (min)",
    tags: "rock, anime · !meme",
};

function parseDurationSeconds(text) {
    const value = text.trim();
    if (!value) return NaN;
    if (value.includes(":")) {
        const parts = value.split(":").map(part => Number(part));
        if (parts.some(part => !Number.isFinite(part) || part < 0)) return NaN;
        return parts.reduce((total, part) => total * 60 + part, 0);
    }
    const minutes = Number(value);
    return Number.isFinite(minutes) ? minutes * 60 : NaN;
}

function parseScalar(text, type) {
    return type === "duration" ? parseDurationSeconds(text) : Number(text.trim());
}

function compileNumberTerm(term, type) {
    const comparison = /^(>=|<=|>|<|=)\s*(.+)$/.exec(term);
    if (comparison) {
        const target = parseScalar(comparison[2], type);
        if (!Number.isFinite(target)) return null;
        switch (comparison[1]) {
            case ">=": return value => value >= target;
            case "<=": return value => value <= target;
            case ">": return value => value > target;
            case "<": return value => value < target;
            default: return value => value === target;
        }
    }

    const range = /^(.+?)\s*-\s*(.+)$/.exec(term);
    if (range) {
        const low = parseScalar(range[1], type);
        const high = parseScalar(range[2], type);
        if (!Number.isFinite(low) || !Number.isFinite(high)) return null;
        const min = Math.min(low, high);
        const max = Math.max(low, high);
        return value => value >= min && value <= max;
    }

    const exact = parseScalar(term, type);
    if (!Number.isFinite(exact)) return null;
    return type === "duration"
        ? value => Math.abs(value - exact) < 60   // "4" ≈ songs around four minutes
        : value => value === exact;
}

/** Returns a predicate for one column's raw filter text, or null when it filters nothing. */
export function compileFilter(type, raw) {
    const text = String(raw ?? "").trim();
    if (!text) return null;

    switch (type) {
        case "number":
        case "duration": {
            const alternatives = text.split(",")
                .map(term => term.trim())
                .filter(Boolean)
                .map(term => compileNumberTerm(term, type))
                .filter(Boolean);
            if (!alternatives.length) return null;
            return value => {
                const number = Number(value);
                return Number.isFinite(number) && alternatives.some(test => test(number));
            };
        }

        case "tags": {
            const terms = text.split(",").map(term => term.trim()).filter(Boolean);
            const include = terms.filter(term => !term.startsWith("!")).map(foldText);
            const exclude = terms.filter(term => term.startsWith("!"))
                .map(term => foldText(term.slice(1).trim()))
                .filter(Boolean);
            if (!include.length && !exclude.length) return null;
            return value => {
                const tags = (Array.isArray(value) ? value : []).map(foldText);
                return include.every(term => tags.some(tag => tag.includes(term))) &&
                    !exclude.some(term => tags.some(tag => tag.includes(term)));
            };
        }

        case "bool": {
            const wanted = foldText(text);
            if (wanted !== "yes" && wanted !== "no") return null;
            return value => !!value === (wanted === "yes");
        }

        default: {
            const words = foldText(text).split(/\s+/).filter(Boolean);
            const include = words.filter(word => !word.startsWith("!"));
            const exclude = words.filter(word => word.startsWith("!")).map(word => word.slice(1)).filter(Boolean);
            return value => {
                const haystack = foldText(value);
                return include.every(word => haystack.includes(word)) &&
                    !exclude.some(word => haystack.includes(word));
            };
        }
    }
}

function columnFilterValue(column, song) {
    const filter = column.filter;
    return filter.value ? filter.value(song) : column.sortValue?.(song);
}

function columnSearchText(column, song) {
    const value = columnFilterValue(column, song);
    return Array.isArray(value) ? value.join(" ") : String(value ?? "");
}

/**
 * Applies the quick search (any searchable column) and every column filter.
 * `filters` maps column id → raw filter text.
 */
export function filterSongs(songs, columns, filters, quickSearch) {
    const compiled = columns
        .filter(column => column.filter && filters?.[column.id])
        .map(column => ({ column, test: compileFilter(column.filter.type, filters[column.id]) }))
        .filter(item => item.test);

    const searchable = columns.filter(column => column.filter?.quickSearch);
    const words = foldText(quickSearch || "").split(/\s+/).filter(Boolean);

    if (!compiled.length && !words.length) return songs;

    return songs.filter(song => {
        for (const { column, test } of compiled) {
            if (!test(columnFilterValue(column, song))) return false;
        }
        if (words.length) {
            const haystack = foldText(searchable.map(column => columnSearchText(column, song)).join(" "));
            if (!words.every(word => haystack.includes(word))) return false;
        }
        return true;
    });
}

export function sortSongs(songs, column, ascending) {
    if (!column?.sortValue) return songs;
    const direction = ascending ? 1 : -1;
    return [...songs].sort((a, b) => {
        const av = column.sortValue(a);
        const bv = column.sortValue(b);
        if (typeof av === "string" || typeof bv === "string") {
            return String(av ?? "").localeCompare(String(bv ?? ""), undefined, { numeric: true, sensitivity: "base" }) * direction;
        }
        return ((av ?? 0) - (bv ?? 0)) * direction;
    });
}

export function activeFilterCount(filters) {
    return Object.values(filters || {}).filter(value => String(value ?? "").trim()).length;
}

/** Reads `?name=..&year=..` style filters for the given columns from the page URL. */
export function readFiltersFromUrl(columns) {
    const query = new URLSearchParams(window.location.search);
    const filters = {};
    for (const column of columns) {
        if (!column.filter) continue;
        const value = query.get(column.id);
        if (value) filters[column.id] = value;
    }
    return { filters, quickSearch: query.get("q") || "" };
}

/** Mirrors filters into the URL (replaceState) so a filtered view can be shared. */
export function writeFiltersToUrl(columns, filters, quickSearch) {
    const query = new URLSearchParams(window.location.search);
    for (const column of columns) {
        if (!column.filter) continue;
        const value = String(filters?.[column.id] ?? "").trim();
        if (value) query.set(column.id, value);
        else query.delete(column.id);
    }
    if (quickSearch?.trim()) query.set("q", quickSearch.trim());
    else query.delete("q");

    const search = query.toString();
    window.history.replaceState(
        window.history.state,
        document.title,
        window.location.pathname + (search ? "?" + search : "") + window.location.hash);
}
