// The only player addresses an iframe may load: the forms Domain/Common/VideoEmbedAllowlist.cs stores (same id and hash
// rules), plus the query the classroom view (_Player.cshtml) adds to a YouTube link for its player API.
const lang = /^[a-z]{2,3}$/;
// A bare http(s) origin exactly as the browser writes it (so no path, query, fragment or user info), covering IPv6
// brackets, underscores and ports. The character list also keeps URLSearchParams' encoding of it identical to the
// server's Uri.EscapeDataString (both escape : / [ ] and leave letters, digits, . _ - alone).
const origin = {
    test(value) {
        if (!/^https?:\/\/(\[[0-9a-f:.]+\]|[a-z0-9._-]+)(:[0-9]{1,5})?$/.test(value)) return false;
        try { return new URL(value).origin === value; } catch { return false; }
    }
};
const PLAYERS = [
    {
        prefix: "https://www.youtube-nocookie.com/embed/", id: /^[A-Za-z0-9_-]{6,20}$/,
        query: { enablejsapi: /^1$/, playsinline: /^1$/, hl: lang, cc_lang_pref: lang, origin }
    },
    { prefix: "https://player.vimeo.com/video/", id: /^[0-9]{3,12}$/, query: { h: /^[0-9a-f]{6,32}$/ } }
];

// The address rebuilt from its constant player prefix and the validated id and query values, or null. Nothing read from
// the page reaches an iframe unchecked: no other scheme, host, path segment (../), fragment or query key.
export function embedUrl(url) {
    if (typeof url !== "string") return null;
    const player = PLAYERS.find((p) => url.startsWith(p.prefix));
    if (!player) return null;
    let parsed;
    try { parsed = new URL(url); } catch { return null; }
    const id = parsed.pathname.slice(new URL(player.prefix).pathname.length);
    // The host is already fixed by the raw prefix check; this one refuses dot segments that leave the player path
    // (/embed/../embex/<id> would otherwise slice to a valid-looking id).
    if (!parsed.href.startsWith(player.prefix) || !player.id.test(id) || parsed.hash) return null;
    const query = new URLSearchParams();
    for (const [key, value] of parsed.searchParams) {
        if (!Object.hasOwn(player.query, key) || query.has(key) || !player.query[key].test(value)) return null;
        query.append(key, value);
    }
    const tail = query.toString();
    return player.prefix + id + (tail ? "?" + tail : "");
}
