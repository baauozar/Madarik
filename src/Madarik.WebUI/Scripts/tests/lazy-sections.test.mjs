import test from "node:test";
import assert from "node:assert/strict";
import { movesWith } from "../motion/lazy-sections.js";

// A tiny document: story, s1 (with a heading h), s2, and body holding them all, in that order.
function tree() {
    const order = ["body", "story", "s1", "h", "s2"];
    const parent = { story: "body", s1: "body", h: "s1", s2: "body" };
    const nodes = {};
    for (const id of order) {
        nodes[id] = {
            id,
            contains(o) { for (let n = o?.id; n; n = parent[n]) if (n === id) return true; return false; },
            compareDocumentPosition(o) { return order.indexOf(o.id) > order.indexOf(id) ? 4 : 2; }
        };
    }
    return nodes;
}

test("only the triggers at or below the resized section are measured again", () => {
    const n = tree();
    assert.equal(movesWith(n.story, n.s1), false, "the desk story above stays as it is");
    assert.equal(movesWith(n.s1, n.s1), true);
    assert.equal(movesWith(n.h, n.s1), true, "a heading inside it");
    assert.equal(movesWith(n.s2, n.s1), true, "a later section");
    assert.equal(movesWith(n.body, n.s1), true, "the page-end trigger on body");
    assert.equal(movesWith(null, n.s1), true, "a trigger without an element");
});
