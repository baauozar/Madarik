// The desk story's live tier is one media query written in three places that cannot import each other: the gate that loads
// the motion (site.js), the blocking <head> script that makes the page tall before it (wwwroot/js/boot.js, not bundled) and
// the CSS that gives that height (home.css). If one of them drifted, a restored scroll would jump or the extra height
// would outlive the story.
import test from "node:test";
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { fileURLToPath } from "node:url";

const read = (rel) => readFileSync(fileURLToPath(new URL(rel, import.meta.url)), "utf8");
const QUERY = /\(min-width: 900px\)[^"{]*?\(prefers-reduced-motion: no-preference\)/;
const queryIn = (text, label) => {
    const m = text.match(QUERY);
    assert.ok(m, `no live-tier query in ${label}`);
    return m[0].replace(/\s+/g, " ");
};

test("site.js, boot.js and home.css use the same live-tier query", () => {
    const site = queryIn(read("../site.js"), "site.js");
    assert.equal(site, "(min-width: 900px) and (hover: hover) and (pointer: fine) and (prefers-reduced-motion: no-preference)");
    assert.equal(queryIn(read("../../wwwroot/js/boot.js"), "boot.js"), site);
    const css = read("../../Styles/pages/home.css");
    const rule = css.indexOf(":root.desk-tall .desk-story:not(.is-live)");
    assert.ok(rule > 0, "home.css lost the desk-tall rule");
    // The @media that wraps the rule: the last one before it.
    assert.equal(queryIn(css.slice(css.lastIndexOf("@media", rule), rule), "home.css"), site);
});
