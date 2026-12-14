// The page turn (Scripts/page-turn/): its timings, the ink, the language switch's flag, the frame gate, the canvas caps and
// the curl's geometry.
import test from "node:test";
import assert from "node:assert/strict";
import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";
import {
    SWING_MS, INK_DELAY_MS, INK_MS, WORD_MS, HOLD_MS, CURL_MS, CSS_TURN_MS, FADE_MS, DECIDE_MS, GATE_FROM_MS, GATE_TO_MS, SLOW_FRAME_MS, FLAG_TTL_MS,
    inOut, quadInOut, swingAngle, makeBlobs, coverRadius, drawInk, median, isSlow, makeFlag, readFlag, canvasSize, meshSize, meshGrid, curlGeometry, curlFrame, curlStartAt, hexRgb
} from "../page-turn/page-turn-logic.js";

const here = path.dirname(fileURLToPath(import.meta.url));
const read = (...parts) => fs.readFileSync(path.join(here, "..", "..", ...parts), "utf8");

test("the page is covered at about 680ms and the whole theme turn takes about 2.1s", () => {
    assert.equal(INK_DELAY_MS + INK_MS, 680);
    assert.ok(INK_DELAY_MS + INK_MS >= SWING_MS, "the ink finishes after the sheet has landed");
    const total = INK_DELAY_MS + INK_MS + 33 + WORD_MS + HOLD_MS + CURL_MS;
    assert.ok(total > 2000 && total < 2200, `total ${total}`);
    assert.equal(DECIDE_MS, 120);
});

test("the CSS parts of the turn run the same lengths as the script waits for", () => {
    const css = read("Styles", "motion.css");
    assert.match(css, new RegExp(`turn-swing ${SWING_MS}ms cubic-bezier\\(0\\.5, 0, 0\\.2, 1\\)`));
    assert.match(css, new RegExp(`turn-wipe ${WORD_MS}ms cubic-bezier\\(0\\.3, 0, 0\\.2, 1\\)`));
    assert.match(css, new RegExp(`turn-away ${CSS_TURN_MS}ms`));
    assert.match(css, new RegExp(`turn-gone ${FADE_MS}ms ease-out forwards`));
    assert.match(css, /perspective: max\(1800px, 125vw\)/);
});

test("the easings start at 0, end at 1 and pass the middle at one half", () => {
    for (const f of [inOut, quadInOut]) {
        assert.equal(f(0), 0);
        assert.equal(f(1), 1);
        assert.equal(f(0.5), 0.5);
        assert.ok(f(0.25) < 0.25 && f(0.75) > 0.75);
    }
});

test("the sheet hangs on the right for Arabic and on the left for English, turned toward the reader", () => {
    assert.equal(swingAngle(true), 90);
    assert.equal(swingAngle(false), -90);
    const css = read("Styles", "motion.css");
    assert.match(css, /@keyframes turn-swing \{\s*from \{ transform: rotateY\(-90deg\); \}/);
    assert.match(css, /@keyframes turn-swing-rtl \{\s*from \{ transform: rotateY\(90deg\); \}/);
});

test("the ink covers the whole canvas from wherever the button is", () => {
    assert.equal(coverRadius(0, 0, 300, 400), 500);
    assert.equal(coverRadius(150, 200, 300, 400), Math.hypot(150, 200));
    const arcs = [];
    const ctx = { beginPath() {}, fill() {}, arc: (x, y, r) => arcs.push({ x, y, r }) };
    const blobs = makeBlobs(5, () => 0.5);
    drawInk(ctx, 10, 20, 100, 1, blobs, false);
    assert.equal(arcs.length, 6);
    assert.ok(arcs[0].r >= 100, "the main disc alone reaches the far corner at the end");
    arcs.length = 0;
    drawInk(ctx, 10, 20, 100, 1, blobs, true);
    assert.equal(arcs.length, 1, "the slow-device ink is one plain disc");
    assert.ok(arcs[0].r >= 100);
});

test("blots wait for their own delay before they grow", () => {
    const arcs = [];
    const ctx = { beginPath() {}, fill() {}, arc: (x, y, r) => arcs.push(r) };
    drawInk(ctx, 0, 0, 100, 0.1, [[0, 0.5, 0.2, 0.3]], false);
    assert.equal(arcs.length, 1, "a blot whose delay has not passed is not drawn");
});

test("the frame gate calls a device slow only when the median frame is over 32ms", () => {
    assert.equal(median([10, 50, 20]), 20);
    assert.equal(median([10, 20, 30, 40]), 25);
    assert.equal(isSlow([16, 17, 16, 90, 16]), false, "one long frame is not a slow device");
    assert.equal(isSlow([40, 35, 50, 16]), true);
    assert.equal(isSlow([]), true, "no frame inside the window: the frames are further apart than the window");
    assert.deepEqual([GATE_FROM_MS, GATE_TO_MS, SLOW_FRAME_MS], [120, 300, 32]);
});

test("the language flag is read back only on a page in its language, within 8 seconds", () => {
    const raw = makeFlag("en", "Madarik", 1000, 3.91, true);
    assert.deepEqual(readFlag(raw, 1500, "en"), { to: "en", word: "Madarik", at: 1000, w: 3.91, kb: true });
    assert.equal(readFlag(raw, 1500, "ar"), null, "another language (a back navigation) is never covered");
    assert.equal(readFlag(raw, 1000 + FLAG_TTL_MS, "en"), null, "too old");
    assert.equal(readFlag(raw, 900, "en"), null, "from the future");
    assert.equal(readFlag("{", 1500, "en"), null);
    assert.equal(readFlag("null", 1500, "en"), null);
    assert.equal(readFlag(makeFlag("en", "x".repeat(41), 1000, 1, false), 1500, "en"), null, "a long word is refused");
    const noWord = readFlag(makeFlag("ar", "", 1000, 0, false), 1500, "ar");
    assert.equal(noWord.word, "", "a word whose font was not ready leaves a cover without a word");
    assert.equal(noWord.w, 4.5);
});

test("the canvas stays within DPR 2 (1.5 on touch), 3 megapixels and 4096 pixels a side", () => {
    assert.deepEqual(canvasSize(1440, 900, 1, false), [1, 1440, 900]);
    const [k, w, h] = canvasSize(1440, 900, 3, false);
    assert.ok(k <= 2 && w * h <= 3e6 + w + h);
    assert.equal(canvasSize(390, 844, 3, true)[0], 1.5);
    assert.ok(canvasSize(5000, 400, 2, false)[1] <= 4096);
    assert.equal(canvasSize(1440, 900, 0.5)[0], 0.5);
});

test("the mesh is dense across the bend, with fewer columns on touch screens and as many rows (fewer rows step the curl edge)", () => {
    assert.deepEqual(meshSize(false), [220, 24]);
    assert.deepEqual(meshSize(true), [120, 24]);
    const [pos, idx] = meshGrid(2, 1, 100, 50);
    assert.deepEqual(Array.from(pos), [0, 0, 50, 0, 100, 0, 0, 50, 50, 50, 100, 50]);
    assert.deepEqual(Array.from(idx), [0, 3, 1, 1, 3, 4, 1, 4, 2, 2, 4, 5]);
    const big = meshGrid(220, 24, 1440, 900)[1];
    assert.ok(Math.max(...big) < 65536, "16-bit indices are enough");
});

test("the fold's shadow is tilted in CSS along the direction the curl travels", () => {
    const g = curlGeometry(1440, 900);
    const css = read("Styles", "motion.css").match(/\.turn__fold\s*\{[^}]*?rotate:\s*([\d.]+)rad/);
    assert.ok(css, ".turn__fold has a rotate in rad");
    assert.ok(Math.abs(Number(css[1]) - Math.atan2(g.dy, g.dx)) < 1e-4);
});

test("the curl starts past the free edge, ends past the spine, and its shadow fades over the last 30%", () => {
    const g = curlGeometry(1440, 900);
    const start = curlFrame(0, g);
    const end = curlFrame(1, g);
    assert.ok(start.c > g.u1, "at 0 the fold lies outside the sheet: the flat sheet");
    // A point s past the fold lands at c + R·sin(s/R) (still bending) or c + πR - s (turned over): both at most c + R.
    assert.ok(end.c + end.R < g.u0, "at 1 every point of the sheet has left the window");
    assert.equal(start.shadow, 1);
    assert.equal(curlFrame(0.7, g).shadow, 1);
    assert.ok(Math.abs(curlFrame(0.85, g).shadow - 0.5) < 1e-9);
    assert.equal(end.shadow, 0);
    assert.ok(curlFrame(0.5, g).R > start.R, "the cylinder grows in the middle of the turn");
});

test("on a new page the curl waits for the word and the hold, or for the chunk if it comes later", () => {
    assert.equal(curlStartAt(500, 200), 600);
    assert.equal(curlStartAt(500, 900), 900);
});

test("the colour tokens the curl reads are #rrggbb, the one form hexRgb parses", () => {
    assert.deepEqual(hexRgb("#ff8000"), [1, 128 / 255, 0]);
    const tokens = read("Styles", "tokens.css");
    for (const name of ["paper-50", "paper-100", "graphite-850", "graphite-900", "sand-100"]) {
        assert.match(tokens, new RegExp(`--${name}: #[0-9a-f]{6};`), name);
    }
    for (const name of ["surface", "ink"]) {
        for (const block of tokens.match(new RegExp(`--${name}: [^;]+;`, "g"))) assert.match(block, /var\(--(paper-50|graphite-850|graphite-900|sand-100)\)/, block);
    }
});
