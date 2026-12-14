// The pure rules of the shell's tabs and command palette (no DOM), so node --test can check them.

/** Where an arrow, Home or End key moves the tab focus; null for any other key. Arrows swap sides in a right-to-left page. */
export const tabTarget = (key, at, count, rtl) => {
    const step = rtl ? -1 : 1;
    const to = key === "ArrowRight" ? at + step : key === "ArrowLeft" ? at - step
        : key === "Home" ? 0 : key === "End" ? count - 1 : null;
    return to === null ? null : (to + count) % count;
};

/** The tab named by the URL hash ("#notes"), or -1. */
export const tabFromHash = (tabNames, hash) => tabNames.findIndex((name) => `#${name}` === hash);

/** Palette entries whose search key contains the query (case-insensitive); an empty query lists everything. */
export const paletteMatches = (items, query) => {
    const q = (query || "").trim().toLowerCase();
    return items.filter((it) => !q || it.key.includes(q));
};

/**
 * The page's address with its own language named (?culture=ar or en), or null when the address already names one (any
 * letter case, as the server reads it) or the language is not one of the site's. The hash and the other keys stay.
 */
export const addressNamingLanguage = (href, lang) => {
    const url = new URL(href);
    if (!["ar", "en"].includes(lang) || [...url.searchParams.keys()].some((k) => k.toLowerCase() === "culture")) return null;
    url.searchParams.set("culture", lang);
    return url.href;
};

/** The active option after an arrow key, wrapping at both ends; 0 when the list is empty. */
export const wrapIndex = (index, count) => (count ? (index + count) % count : 0);
