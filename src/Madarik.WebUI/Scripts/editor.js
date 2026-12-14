// A light text editor for dashboards: any <textarea data-editor="markdown|html"> gets a toolbar,
// keyboard shortcuts (Ctrl+B / Ctrl+I / Ctrl+K), a preview, and a character counter.
// - markdown: the same rules as Formatting/RichText.cs on the server (the preview = what the visitor will see).
// - html: for blog content (HTML); the server sanitizes it on save, and the preview here keeps only the server's allowed tags, attributes and links.
// It keeps the native undo history (Ctrl+Z) through insertText, and does not change the field name or its submitted value.
import { spriteUrl } from "./icon-sprite.js";
import { shortcutKey } from "./keys.js";
import { isolateInHtml } from "./bidi-text.js";

// Words come from resx via _UiStrings (data-editor on #uiStrings); shortcuts and markdown syntax are not translated.
let labels = null;
const L = (key) => {
    labels ??= JSON.parse(document.getElementById("uiStrings")?.dataset.editor || "{}");
    return labels[key] || key;
};
const SHORTCUTS = { bold: "Ctrl+B", italic: "Ctrl+I", link: "Ctrl+K" };
const toolLabel = (id) => (SHORTCUTS[id] ? `${L(id)} (${SHORTCUTS[id]})` : L(id));
// The link example is a left-to-right run (its URL would be drawn backwards on an Arabic page); the other examples are
// symmetric or lead with a marker, so they follow the field's own direction like the words around them.
const markdownHint = () => {
    const wrap = document.createElement("span");
    wrap.className = "editor__hint";
    const examples = [
        [`**${L("bold")}**`, false],
        [`*${L("italic")}*`, false],
        [`# ${L("h")}`, false],
        [`- ${L("list")}`, false],
        [`[${L("text")}](https://…)`, true]
    ];
    for (const [text, ltr] of examples) {
        const run = document.createElement(ltr ? "bdi" : "span");
        if (ltr) run.dir = "ltr";
        run.textContent = text;
        wrap.append(run);
    }
    return wrap;
};

// Lucide symbols from the icon sprite (no text glyphs, no emoji).
const TOOLS = [
    { id: "bold", icon: "bold" },
    { id: "italic", icon: "italic" },
    { id: "h", icon: "heading" },
    { sep: true },
    { id: "list", icon: "list" },
    { id: "ol", icon: "list-ordered" },
    { id: "quote", icon: "quote" },
    { id: "code", icon: "code" },
    { id: "link", icon: "link" }
];

const svgNs = "http://www.w3.org/2000/svg";
const iconEl = (id) => {
    const svg = document.createElementNS(svgNs, "svg");
    svg.setAttribute("class", "ic ic--sm");
    svg.setAttribute("aria-hidden", "true");
    svg.setAttribute("focusable", "false");
    const use = document.createElementNS(svgNs, "use");
    use.setAttribute("href", `${spriteUrl()}#${id}`);
    svg.appendChild(use);
    return svg;
};

// ───────── Preview: matches RichText.cs ─────────
const esc = (s) => s.replace(/&/g, "&amp;").replace(/</g, "&lt;").replace(/>/g, "&gt;").replace(/"/g, "&quot;").replace(/'/g, "&#39;");

function inline(text) {
    // Typed placeholder marks are dropped so text can never stand in for a code span or a link address.
    let s = esc(text.replace(/[\u0001\u0002]/g, ""));
    const codes = [];
    s = s.replace(/`([^`\n]+)`/g, (_, c) => { codes.push(c); return `\u0001${codes.length - 1}\u0001`; });
    // Same rule as RichText.cs: "/x" is internal, "//x" and "/\x" are other sites, and no backslash anywhere in the URL.
    // Addresses are set aside: "*" is legal in a URL, and bold/italic must not put <strong> inside href.
    const hrefs = [];
    s = s.replace(/\[([^\]\n]{1,200})\]\(((?:https?:\/\/|\/(?![\/\\]))[^\s)\\]{1,500})\)/g,
        (_, t, u) => { hrefs.push(u); return `<a href="\u0002${hrefs.length - 1}\u0002" rel="nofollow noopener" target="_blank">${t}</a>`; });
    s = s.replace(/\*\*(.+?)\*\*/g, "<strong>$1</strong>");
    // The class is .NET's \w (letters, marks, digits, connectors): JS \w is ASCII only, so «ال*كلمة*» would turn italic here alone.
    s = s.replace(/(?<![*\p{L}\p{Mn}\p{Nd}\p{Pc}])\*(?!\s)(.+?)(?<!\s)\*(?!\*)/gu, "<em>$1</em>");
    s = s.replace(/\u0001(\d+)\u0001/g, (_, i) => `<code>${codes[+i]}</code>`);
    // A code span inside an address goes back as the typed backticks, never as a tag.
    s = s.replace(/\u0002(\d+)\u0002/g, (_, i) => hrefs[+i].replace(/\u0001(\d+)\u0001/g, (_, c) => `\`${codes[+c]}\``));
    // Arabic pages: Latin names at the end of a sentence («... باستخدام .NET.») keep their own direction, as RichText does.
    return isolateInHtml(s);
}

export function renderRichText(text) {
    if (!text || !text.trim()) return "";
    const out = [];
    let para = [], list = null, inCode = false, code = [];
    const flush = () => { if (para.length) { out.push(`<p>${para.join("<br>")}</p>`); para = []; } };
    const closeList = () => { if (list) { out.push(`</${list}>`); list = null; } };
    const openList = (t) => { if (list !== t) { closeList(); out.push(`<${t}>`); list = t; } };

    for (const raw of text.replace(/\r\n?/g, "\n").split("\n")) {
        const line = raw.replace(/\s+$/, "");
        const t = line.trimStart();
        if (t.startsWith("```")) {
            if (inCode) { out.push(`<pre><code>${esc(code.join("\n"))}</code></pre>`); code = []; inCode = false; }
            else { flush(); closeList(); inCode = true; }
            continue;
        }
        if (inCode) { code.push(raw); continue; }
        if (!t) { flush(); closeList(); continue; }
        if (t.startsWith("## ")) { flush(); closeList(); out.push(`<h4>${inline(t.slice(3))}</h4>`); continue; }
        if (t.startsWith("# ")) { flush(); closeList(); out.push(`<h3>${inline(t.slice(2))}</h3>`); continue; }
        if (t === ">" || t.startsWith("> ")) { flush(); closeList(); out.push(`<blockquote>${inline(t.replace(/^>\s?/, ""))}</blockquote>`); continue; }
        if (t.startsWith("- ") || t.startsWith("• ")) { flush(); openList("ul"); out.push(`<li>${inline(t.slice(2))}</li>`); continue; }
        const m = t.match(/^\d{1,3}\.\s+/);
        if (m) { flush(); openList("ol"); out.push(`<li>${inline(t.slice(m[0].length))}</li>`); continue; }
        closeList();
        para.push(inline(line.trim()));
    }
    if (inCode) out.push(`<pre><code>${esc(code.join("\n"))}</code></pre>`);
    flush(); closeList();
    return out.join("");
}

// The same allowlist as Infrastructure/Security/HtmlSanitizerService.cs, so the preview shows what the post will publish.
const PREVIEW_TAGS = new Set(["P", "BR", "STRONG", "B", "EM", "I", "H2", "H3", "H4", "UL", "OL", "LI", "BLOCKQUOTE", "CODE", "PRE", "A", "HR"]);
const PREVIEW_ATTRS = new Set(["href", "rel", "target", "title"]);

// https, mailto, or an address on this site. URL parses as a browser does, so tabs and control characters cannot hide a scheme.
export function isSafePreviewHref(value, base = globalThis.location?.href ?? "https://madarik.invalid/") {
    let url;
    try { url = new URL(value, base); } catch { return false; }
    if (url.protocol === "https:" || url.protocol === "mailto:") return true;
    // An opaque base (file:, a sandboxed frame) has origin "null", as do javascript: and data: addresses: same-site
    // therefore also needs a web scheme.
    return url.protocol === "http:" && url.origin === new URL(base).origin;
}

const ELEMENT_NODE = 1, COMMENT_NODE = 8;

// HtmlSanitizerService.SafeNewTabRel: a link opening another tab never gets window.opener. Author tokens first, lower-cased,
// no opener, no repeats, then noopener and noreferrer.
const safeNewTabRel = (rel) =>
    [...new Set([...(rel ?? "").split(/[ \t\n\f\r]+/).filter(Boolean).map((t) => t.toLowerCase()).filter((t) => t !== "opener"), "noopener", "noreferrer"])].join(" ");

// Cleans a parsed tree in place. Comments go too: HtmlSanitizerService strips them, so the preview must not keep them.
export function cleanPreviewTree(parent) {
    for (const node of [...parent.childNodes]) {
        if (node.nodeType === COMMENT_NODE) { node.remove(); continue; }
        if (node.nodeType !== ELEMENT_NODE) continue;
        // A refused tag goes with its content, as on the server.
        if (!PREVIEW_TAGS.has(node.tagName)) { node.remove(); continue; }
        for (const a of [...node.attributes]) {
            if (!PREVIEW_ATTRS.has(a.name) || (a.name === "href" && !isSafePreviewHref(a.value))) node.removeAttribute(a.name);
        }
        if (node.tagName === "A" && node.hasAttribute("target")) node.setAttribute("rel", safeNewTabRel(node.getAttribute("rel")));
        cleanPreviewTree(node);
    }
    return parent;
}

// DOMParser gives an inert document: nothing in it loads or runs while it is cleaned. The cleaned nodes are moved into
// the page as they are, never serialized and parsed a second time.
const safeHtmlPreview = (html) => cleanPreviewTree(new DOMParser().parseFromString(html, "text/html").body).childNodes;

// ───────── Editing ─────────
function replaceSelection(ta, text, selectFrom, selectTo) {
    ta.focus();
    const start = ta.selectionStart;
    // insertText keeps Ctrl+Z; setRangeText is the fallback when it is unavailable
    const ok = document.execCommand && document.execCommand("insertText", false, text);
    if (!ok) ta.setRangeText(text, ta.selectionStart, ta.selectionEnd, "end");
    if (selectFrom !== undefined) ta.setSelectionRange(start + selectFrom, start + (selectTo ?? selectFrom));
    ta.dispatchEvent(new Event("input", { bubbles: true }));
}

function wrap(ta, before, after, placeholder) {
    const sel = ta.value.slice(ta.selectionStart, ta.selectionEnd) || placeholder;
    replaceSelection(ta, before + sel + after, before.length, before.length + sel.length);
}

function prefixLines(ta, makePrefix) {
    const v = ta.value;
    const start = v.lastIndexOf("\n", ta.selectionStart - 1) + 1;
    let end = v.indexOf("\n", ta.selectionEnd);
    if (end === -1) end = v.length;
    ta.setSelectionRange(start, end);
    const lines = v.slice(start, end).split("\n");
    const allPrefixed = lines.every((l, i) => l.startsWith(makePrefix(i)));
    const next = lines.map((l, i) => (allPrefixed ? l.slice(makePrefix(i).length) : makePrefix(i) + l)).join("\n");
    replaceSelection(ta, next);
}

function run(ta, cmd, mode) {
    const html = mode === "html";
    switch (cmd) {
        case "bold": return html ? wrap(ta, "<strong>", "</strong>", L("text")) : wrap(ta, "**", "**", L("text"));
        case "italic": return html ? wrap(ta, "<em>", "</em>", L("text")) : wrap(ta, "*", "*", L("text"));
        case "h": return html ? wrap(ta, "<h2>", "</h2>", L("h")) : prefixLines(ta, () => "## ");
        case "list": return html ? wrap(ta, "<ul>\n  <li>", "</li>\n</ul>", L("item")) : prefixLines(ta, () => "- ");
        case "ol": return html ? wrap(ta, "<ol>\n  <li>", "</li>\n</ol>", L("item")) : prefixLines(ta, (i) => `${i + 1}. `);
        case "quote": return html ? wrap(ta, "<blockquote>", "</blockquote>", L("quoteSample")) : prefixLines(ta, () => "> ");
        case "code": {
            const sel = ta.value.slice(ta.selectionStart, ta.selectionEnd);
            if (html) return wrap(ta, sel.includes("\n") ? "<pre><code>" : "<code>", sel.includes("\n") ? "</code></pre>" : "</code>", L("codeSample"));
            return sel.includes("\n") ? wrap(ta, "```\n", "\n```", "") : wrap(ta, "`", "`", L("codeSample"));
        }
        case "link": {
            const url = window.prompt(`${L("url")} (https://…)`, "https://");
            if (!url || !/^(https?:\/\/|\/(?![\/\\]))[^\s\\]+$/i.test(url.trim())) return;
            const sel = ta.value.slice(ta.selectionStart, ta.selectionEnd) || L("text");
            return replaceSelection(ta, html ? `<a href="${esc(url.trim())}">${sel}</a>` : `[${sel}](${url.trim()})`);
        }
    }
}

function enhance(ta) {
    if (ta.dataset.editorReady) return;
    ta.dataset.editorReady = "1";
    const mode = ta.dataset.editor === "html" ? "html" : "markdown";

    const shell = document.createElement("div");
    shell.className = "editor";
    const bar = document.createElement("div");
    bar.className = "editor__bar";
    bar.setAttribute("role", "toolbar");
    bar.setAttribute("aria-label", L("toolbar"));

    for (const tool of TOOLS) {
        if (tool.sep) { const s = document.createElement("span"); s.className = "editor__sep"; bar.append(s); continue; }
        const b = document.createElement("button");
        b.type = "button";
        b.className = "editor__btn";
        b.append(iconEl(tool.icon));
        b.title = toolLabel(tool.id);
        b.setAttribute("aria-label", toolLabel(tool.id));
        b.addEventListener("click", () => run(ta, tool.id, mode));
        bar.append(b);
    }

    const tabs = document.createElement("div");
    tabs.className = "editor__tabs";
    // Write/Preview is a two-state switch: aria-pressed says which one is on, not the colour alone.
    const writeBtn = Object.assign(document.createElement("button"), { type: "button", textContent: L("write"), className: "is-active" });
    const prevBtn = Object.assign(document.createElement("button"), { type: "button", textContent: L("preview") });
    writeBtn.setAttribute("aria-pressed", "true");
    prevBtn.setAttribute("aria-pressed", "false");
    tabs.append(writeBtn, prevBtn);
    bar.append(tabs);

    const preview = document.createElement("div");
    preview.className = "editor__preview rich";
    preview.hidden = true;
    preview.dir = ta.getAttribute("dir") || "";

    const foot = document.createElement("div");
    foot.className = "editor__foot";
    const hint = document.createElement("span");
    if (mode === "markdown") hint.append(markdownHint());
    else hint.textContent = "HTML";
    const counter = document.createElement("span");
    counter.dir = "ltr";
    foot.append(hint, counter);

    ta.parentNode.insertBefore(shell, ta);
    shell.append(bar, ta, preview, foot);
    ta.classList.add("editor__input");

    const max = Number(ta.getAttribute("maxlength")) || 0;
    const count = () => {
        const n = ta.value.length;
        counter.textContent = max ? `${n} / ${max}` : `${n}`;
        counter.classList.toggle("is-near", max > 0 && n > max * 0.9);
    };
    ta.addEventListener("input", count);
    count();

    const show = (p, focus = true) => {
        writeBtn.classList.toggle("is-active", !p);
        prevBtn.classList.toggle("is-active", p);
        writeBtn.setAttribute("aria-pressed", String(!p));
        prevBtn.setAttribute("aria-pressed", String(p));
        ta.hidden = p;
        preview.hidden = !p;
        bar.querySelectorAll(".editor__btn").forEach((b) => (b.disabled = p));
        if (p) {
            if (mode === "html") preview.replaceChildren(...safeHtmlPreview(ta.value));
            else preview.innerHTML = renderRichText(ta.value);
            if (!preview.hasChildNodes()) preview.innerHTML = `<p class="muted">${esc(L("empty"))}</p>`;
        } else if (focus) ta.focus();
    };
    writeBtn.addEventListener("click", () => show(false));
    prevBtn.addEventListener("click", () => show(true));

    ta.addEventListener("keydown", (e) => {
        if (!(e.ctrlKey || e.metaKey) || e.altKey) return;
        const k = shortcutKey(e);
        const cmd = k === "b" ? "bold" : k === "i" ? "italic" : k === "k" ? "link" : null;
        if (!cmd) return;
        e.preventDefault();
        e.stopPropagation(); // Ctrl+K here = link, not the command palette
        run(ta, cmd, mode);
    });

    // A required field that is empty while hidden by the preview: go back to writing mode so the message is visible. It must not
    // take focus: forms.js focuses the first invalid control in page order (a checkValidity() on every field fires this event).
    ta.addEventListener("invalid", () => show(false, false));
}

// Warn when leaving a page that has edited text that is not saved (articles and long descriptions)
let guardInstalled = false;
function installUnsavedGuard() {
    if (guardInstalled) return;
    guardInstalled = true;
    window.addEventListener("beforeunload", (e) => {
        if (document.querySelector("form[data-editor-dirty]")) {
            e.preventDefault();
            e.returnValue = "";
        }
    });
}

export function initRichEditors(root = document) {
    const areas = root.querySelectorAll('textarea[data-editor]:not([data-editor=""])');
    areas.forEach((ta) => {
        enhance(ta);
        const form = ta.form;
        if (!form || form.dataset.editorGuard) return;
        form.dataset.editorGuard = "1";
        form.addEventListener("input", () => form.setAttribute("data-editor-dirty", ""));
        form.addEventListener("submit", () => form.removeAttribute("data-editor-dirty"));
    });
    if (areas.length) installUnsavedGuard();
}
