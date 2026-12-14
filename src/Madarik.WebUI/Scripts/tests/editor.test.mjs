// The editor's preview (editor.js) follows the same rules as RichText.cs on the server.
import test from "node:test";
import assert from "node:assert/strict";
import { cleanPreviewTree, isSafePreviewHref, renderRichText } from "../editor.js";

test("an empty text renders nothing", () => {
    assert.equal(renderRichText(""), "");
    assert.equal(renderRichText("  \n "), "");
});

test("paragraphs, headings, quotes and lists", () => {
    assert.equal(renderRichText("one\ntwo"), "<p>one<br>two</p>");
    assert.equal(renderRichText("# Title"), "<h3>Title</h3>");
    assert.equal(renderRichText("## Sub"), "<h4>Sub</h4>");
    assert.equal(renderRichText("> quoted"), "<blockquote>quoted</blockquote>");
    assert.equal(renderRichText("- a\n- b"), "<ul><li>a</li><li>b</li></ul>");
    assert.equal(renderRichText("1. a\n2. b"), "<ol><li>a</li><li>b</li></ol>");
});

test("bold, italic and code inside a line", () => {
    assert.equal(renderRichText("**b** and *i* and `c`"), "<p><strong>b</strong> and <em>i</em> and <code>c</code></p>");
});

test("HTML typed in the text is escaped, never rendered", () => {
    assert.equal(renderRichText("<script>x</script>"), "<p>&lt;script&gt;x&lt;/script&gt;</p>");
    assert.equal(renderRichText("`<b>`"), "<p><code>&lt;b&gt;</code></p>");
});

test("only http(s) and site-relative links become links", () => {
    assert.match(renderRichText("[a](https://example.com/x)"), /<a href="https:\/\/example.com\/x" rel="nofollow noopener" target="_blank">a<\/a>/);
    assert.match(renderRichText("[a](/courses)"), /<a href="\/courses"/);
    assert.doesNotMatch(renderRichText("[a](javascript:alert(1))"), /<a /);
    assert.doesNotMatch(renderRichText("[a](//evil.example)"), /<a /);
});

// Mirrors RichTextTests.FormattingMarksInsideALinkAddress_NeverChangeTheTag.
test("formatting marks inside a link address never change the tag", () => {
    for (const [input, href] of [
        ["[x](/a**b**)", "/a**b**"],
        ["[x](/a/*b*)", "/a/*b*"],
        ["[x](https://madarik.example/**z**)", "https://madarik.example/**z**"]
    ]) {
        const html = renderRichText(input);
        assert.equal(html, `<p><a href="${href}" rel="nofollow noopener" target="_blank">x</a></p>`);
    }
    assert.equal(renderRichText("[x](/a`b`)"), '<p><a href="/a`b`" rel="nofollow noopener" target="_blank">x</a></p>');
});

// Mirrors RichTextTests.TypedPlaceholderMarks_CannotForgeACodeSpanOrALink.
test("typed placeholder marks cannot forge a code span or a link", () => {
    for (const input of ["`y` \u00010\u0001", "[x](/safe) \u00020\u0002", "[x](/a\u00010\u0001) `y`", "`y` [x](/safe) \u0002\u00010\u0001\u0002"]) {
        const html = renderRichText(input);
        assert.equal(html, renderRichText(input.replace(/[\u0001\u0002]/g, "")));
        assert.doesNotMatch(html, /[\u0001\u0002]/);
        assert.ok((html.match(/<code>/g) || []).length <= 1 && (html.match(/\/safe/g) || []).length <= 1, html);
    }
});

// .NET \w in RichText's lookbehind counts Arabic letters as word characters; JS \w alone would not.
test("a star after a letter (Latin or Arabic) does not start italic", () => {
    assert.equal(renderRichText("ال*كلمة*"), "<p>ال*كلمة*</p>");
    assert.equal(renderRichText("x*y*"), "<p>x*y*</p>");
    assert.equal(renderRichText("كلمة *مائلة*"), "<p>كلمة <em>مائلة</em></p>");
    assert.equal(renderRichText("*a* *b*"), "<p><em>a</em> <em>b</em></p>");
    assert.equal(renderRichText("*a*b*c*"), "<p><em>a</em>b*c*</p>");
});

// Mirrors BidiText.IsolateInHtml, which RichText runs last on Arabic pages.
test("on a right-to-left page Latin runs are isolated, attributes untouched", () => {
    globalThis.document = { documentElement: { dir: "rtl" } };
    try {
        assert.equal(renderRichText("باستخدام .NET."), '<p>باستخدام <bdi dir="ltr" class="latin">.NET</bdi>.</p>');
        assert.equal(renderRichText("راجع [ASP.NET Core](https://madarik.example/a-b) الآن"),
            '<p>راجع <a href="https://madarik.example/a-b" rel="nofollow noopener" target="_blank"><bdi dir="ltr" class="latin">ASP.NET Core</bdi></a> الآن</p>');
        assert.equal(renderRichText("Tom & C#"), '<p><bdi dir="ltr" class="latin">Tom</bdi> &amp; <bdi dir="ltr" class="latin">C#</bdi></p>');
        assert.match(renderRichText("قال: This sentence is longer than the limit."), /<bdi dir="ltr" class="latin latin--long">This sentence is longer than the limit<\/bdi>\./);
    } finally {
        delete globalThis.document;
    }
    assert.equal(renderRichText("using .NET."), "<p>using .NET.</p>");
});

test("a fenced block keeps its lines and ends the paragraph", () => {
    assert.equal(renderRichText("text\n```\nx < y\n```"), "<p>text</p><pre><code>x &lt; y</code></pre>");
});

// The HTML preview keeps the links HtmlSanitizerService keeps: https, mailto and this site.
test("isSafePreviewHref_AllowsOnlyHttpsMailtoAndSameSite", () => {
    for (const href of ["javascript:alert(1)", "java\tscript:alert(1)", "\u0001javascript:alert(1)", "data:text/html,<script>alert(1)</script>", "vbscript:msgbox(1)", "http://x"]) {
        assert.equal(isSafePreviewHref(href), false, JSON.stringify(href));
    }
    for (const href of ["https://x", "mailto:a@b", "/blog/x"]) {
        assert.equal(isSafePreviewHref(href), true, href);
    }
    assert.equal(isSafePreviewHref("/blog/x", "http://localhost:5000/admin"), true);
});

// file: pages and sandboxed frames have the opaque origin "null", which javascript: and data: addresses share.
test("isSafePreviewHref_OnAPageWithAnOpaqueOrigin_RefusesScriptAndDataAddresses", () => {
    for (const base of ["file:///C:/site/editor.html", "about:srcdoc"]) {
        for (const href of ["javascript:alert(1)", "data:text/html,<script>alert(1)</script>"]) {
            assert.equal(isSafePreviewHref(href, base), false, `${href} on ${base}`);
        }
    }
});

// A minimal stand-in for the parsed DOM (node has no DOMParser): only what cleanPreviewTree touches.
function node(nodeType, tagName, attrs = {}, kids = []) {
    const n = { nodeType, tagName, attributes: Object.entries(attrs).map(([name, value]) => ({ name, value })), childNodes: [] };
    n.remove = () => n.parent.childNodes.splice(n.parent.childNodes.indexOf(n), 1);
    n.removeAttribute = (name) => { n.attributes = n.attributes.filter((a) => a.name !== name); };
    n.hasAttribute = (name) => n.attributes.some((a) => a.name === name);
    n.getAttribute = (name) => n.attributes.find((a) => a.name === name)?.value ?? null;
    n.setAttribute = (name, value) => { n.removeAttribute(name); n.attributes.push({ name, value }); };
    for (const k of kids) { k.parent = n; n.childNodes.push(k); }
    return n;
}
const shape = (n) => n.nodeType === 1 ? [n.tagName, Object.fromEntries(n.attributes.map((a) => [a.name, a.value])), n.childNodes.map(shape)] : n.nodeType;

test("cleanPreviewTree_DropsCommentsRefusedTagsAndUnsafeAttributes_AsTheServerDoes", () => {
    const body = node(1, "BODY", {}, [
        node(8),
        node(1, "P", { class: "x", title: "t" }, [node(3), node(8), node(1, "A", { href: "javascript:alert(1)", rel: "nofollow" })]),
        node(1, "SCRIPT", {}, [node(3)])
    ]);
    assert.deepEqual(shape(cleanPreviewTree(body)), ["BODY", {}, [["P", { title: "t" }, [3, ["A", { rel: "nofollow" }, []]]]]]);
});

// Mirrors the new-tab rel tests of HtmlSanitizerService: a link with a target always ends with noopener noreferrer.
test("cleanPreviewTree_ALinkOpeningANewTab_GetsTheServersRebuiltRel", () => {
    for (const [attrs, rel] of [
        [{ rel: "opener", target: "_blank" }, "noopener noreferrer"],
        [{ target: "_blank" }, "noopener noreferrer"],
        [{ rel: "nofollow noopener", target: "_blank" }, "nofollow noopener noreferrer"],
        [{ rel: "OPENER nofollow", target: "x" }, "nofollow noopener noreferrer"],
        [{ rel: "\tNoFollow\n\f nofollow\r", target: "_blank" }, "nofollow noopener noreferrer"]
    ]) {
        const body = node(1, "BODY", {}, [node(1, "A", { href: "https://x", ...attrs })]);
        assert.equal(shape(cleanPreviewTree(body))[2][0][1].rel, rel, JSON.stringify(attrs));
    }
});

test("cleanPreviewTree_ASameTabLink_KeepsItsRelAsTyped", () => {
    const body = node(1, "BODY", {}, [node(1, "A", { href: "/blog/x", rel: "OPENER Nofollow" })]);
    assert.deepEqual(shape(cleanPreviewTree(body)), ["BODY", {}, [["A", { href: "/blog/x", rel: "OPENER Nofollow" }, []]]]);
});
