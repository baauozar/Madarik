// A convention, like the C# ones: a script over MAX_UNTESTED_LINES lines must have a test that imports it (or its pure
// "-logic" module, where the DOM wiring stays in the big file). Grow a file past the limit and this fails until you test it.
import test from "node:test";
import assert from "node:assert/strict";
import { readdirSync, readFileSync } from "node:fs";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";

const MAX_UNTESTED_LINES = 200;

const here = dirname(fileURLToPath(import.meta.url));
const scripts = join(here, "..");
const testSources = readdirSync(here).filter((f) => /\.test\.mjs$/.test(f)).map((f) => readFileSync(join(here, f), "utf8"));

const lines = (file) => readFileSync(join(scripts, file), "utf8").split("\n").length;
const isTested = (file) => {
    const base = file.replace(/\.js$/, "");
    return testSources.some((src) => src.includes(`"../${base}.js"`) || src.includes(`"../${base}-logic.js"`));
};

test(`every script over ${MAX_UNTESTED_LINES} lines has a test`, () => {
    const missing = readdirSync(scripts)
        .filter((f) => f.endsWith(".js") && lines(f) > MAX_UNTESTED_LINES && !isTested(f))
        .map((f) => `${f} (${lines(f)} lines)`);
    assert.deepEqual(missing, [], `Add Scripts/tests/<name>.test.mjs for: ${missing.join(", ")}`);
});
