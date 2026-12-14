// The browser twin of BidiText.IsolateInHtml: on a right-to-left page the Latin runs of typed text ("C++", ".NET", "ASP.NET Core")
// go into <bdi dir="ltr"> so Arabic text around them cannot reorder them. Used where text is built in the browser (the lounge,
// the editor preview).
const LATIN_RUN = /\.?[A-Za-z0-9](?:[A-Za-z0-9 .+#/_%:-]*[A-Za-z0-9+#%])?/g;
export const LONG_RUN = 28; // the same limit as BidiText.LongRunLength: a longer run may wrap
const TAG_OR_ENTITY = /(<[^>]*>|&#?\w+;)/;
const classFor = (run) => (run.length > LONG_RUN ? "latin latin--long" : "latin");

/** BidiText.IsolateInHtml for already-encoded HTML: only text between tags and entities is wrapped, so attributes never change. */
export function isolateInHtml(html) {
    if (globalThis.document?.documentElement?.dir !== "rtl" || !html) return html;
    // split with a capture group puts the tags and entities at the odd positions
    return html.split(TAG_OR_ENTITY)
        .map((p, i) => (i % 2 ? p : p.replace(LATIN_RUN, (m) => `<bdi dir="ltr" class="${classFor(m)}">${m}</bdi>`)))
        .join("");
}

/** Splits text into plain and Latin parts: [{ text, latin }]. */
export function splitLatin(text) {
    const parts = [];
    let last = 0;
    for (const m of String(text ?? "").matchAll(LATIN_RUN)) {
        if (m.index > last) parts.push({ text: text.slice(last, m.index), latin: false });
        parts.push({ text: m[0], latin: true });
        last = m.index + m[0].length;
    }
    if (last < String(text ?? "").length) parts.push({ text: text.slice(last), latin: false });
    return parts;
}

/** Puts text into node (textContent only, never HTML), isolating the Latin runs when the page is right to left. */
export function setBidiText(node, text, rtl = document.documentElement.dir === "rtl") {
    if (!rtl) { node.textContent = text ?? ""; return node; }
    node.replaceChildren(...splitLatin(text).map((p) => {
        if (!p.latin) return document.createTextNode(p.text);
        const bdi = document.createElement("bdi");
        bdi.dir = "ltr";
        bdi.className = classFor(p.text);
        bdi.textContent = p.text;
        return bdi;
    }));
    return node;
}
