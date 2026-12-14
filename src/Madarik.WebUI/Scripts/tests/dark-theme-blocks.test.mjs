// Runs with `node --test` (part of npm run verify).
// The dark tokens are written twice in Styles/tokens.css: once for the saved choice (:root[data-theme="dark"]) and once for
// the system setting when nothing is saved. CSS cannot share one block between a selector and a media query, so this
// keeps the two copies identical: a token changed in one only would make the two dark themes differ.
import test from "node:test";
import assert from "node:assert/strict";
import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";

const css = fs.readFileSync(path.join(path.dirname(fileURLToPath(import.meta.url)), "..", "..", "Styles", "tokens.css"), "utf8");

const declarations = (body) =>
    body.split(";").map((d) => d.trim()).filter(Boolean).map((d) => d.replace(/\s+/g, " ")).sort();

test("the saved dark theme and the system dark theme declare the same tokens", () => {
    const saved = css.match(/:root\[data-theme="dark"\]\s*\{([^}]*)\}/);
    const system = css.match(/@media \(prefers-color-scheme: dark\)\s*\{\s*:root:not\(\[data-theme="light"\]\)\s*\{([^}]*)\}/);
    assert.ok(saved && system, "both dark blocks are present");
    assert.deepEqual(declarations(system[1]), declarations(saved[1]));
});
