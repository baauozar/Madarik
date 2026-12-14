import test from "node:test";
import assert from "node:assert/strict";
import {
    zoomIn, zoomSpread, spreadShift, spreadDx, spreadPage, storyLength, pxPerUnit, strokeWindows, coverShades, coverFootprint, leafOnPage, frameShift, riseTimes,
    focusWindow, isLanded, isScaling, cardTimes, doodleWindows, HEAD as HEADING, INTRO, DEMO_UNITS, INK, MIN_TAIL, HOLD, TAIL_START, LAST_TWEEN_END, LANDED_AT, RISE, CAST_PEAK, CAST_REACH
} from "../motion/desk-logic.js";

const HEAD = 65;
// The world is max(100cqw, 177.78cqh) wide at 16:9 inside the stage (home.css).
const world = (stage) => { const w = Math.max(stage.w, stage.h * 1.7778); return { w, h: w * 0.5625 }; };
const stageOf = (w, h) => ({ w, h: h - HEAD });
const near = (a, b, eps = 0.01) => assert.ok(Math.abs(a - b) < eps, `${a} is not close to ${b}`);

test("the demo's timeline is 11.15 units over 380vh", () => {
    near(DEMO_UNITS, 11.15, 1e-9);
    near(pxPerUnit(900), 3.8 * 900 / 11.15, 1e-9);
});

for (const [w, h] of [[1920, 1080], [1440, 900], [1366, 680], [900, 1200], [390, 844]]) {
    test(`zooms at ${w}x${h} are at least 1 and the spread fits`, () => {
        const stage = stageOf(w, h);
        const wd = world(stage);
        const s1 = zoomIn(stage, wd), s2 = zoomSpread(stage, wd);
        assert.ok(s1 >= 1 && s2 >= 1);
        // Unless clamped, the open spread (two cover widths) is no wider than 94% of the stage.
        if (s2 > 1) assert.ok(2 * wd.w * 0.2267 * s2 <= stage.w * 0.94 + 0.01);
    });
}

test("1440x900: the closed notebook fills 86% of the stage height", () => {
    const stage = stageOf(1440, 900), wd = world(stage);
    near(zoomIn(stage, wd) * wd.h * 0.6253, stage.h * 0.86, 0.5);
});

test("a portrait-ish desktop window keeps the spread zoom at 1 (the demo's .87 would leave bands)", () => {
    const stage = stageOf(900, 1200), wd = world(stage);
    const raw = Math.min(stage.w * 0.94 / (2 * wd.w * 0.2267), stage.h * 0.92 / (wd.h * 0.6253));
    assert.ok(raw < 1);
    assert.equal(zoomSpread(stage, wd), 1);
});

test("the spread shift moves the spine onto the zoom origin, never mirrored", () => {
    near(spreadShift({ w: 2000 }, 1.5), -(0.6087 - 0.4954) * 2000 * 1.5, 1e-9);
    assert.ok(spreadShift({ w: 2000 }, 1) < 0);
});

test("no overflow: the hold and the tail make the demo's 0.6 and the scroll is 380vh", () => {
    const r = storyLength({ viewportH: 900, stageH: 835, contentH: 700 });
    assert.equal(r.overflow, 0);
    near(HOLD + r.tail, MIN_TAIL, 1e-9);
    near(r.units, DEMO_UNITS, 1e-9);
    near(r.scroll, 3.8 * 900, 1);
});

test("a short laptop holds the landed cards for 0.3, then scrolls the Courses block by its overflow, 1:1 with the wheel", () => {
    const r = storyLength({ viewportH: 680, stageH: 615, contentH: 1000 });
    assert.equal(r.overflow, 385);
    near(TAIL_START, LAST_TWEEN_END + 0.3, 1e-9);
    near(r.tail * r.unit, 385, 0.01);
    near(r.units, LAST_TWEEN_END + 0.3 + r.tail, 1e-9);
    assert.ok(r.scroll > 3.8 * 680);
});

// The photo box placed in the stage: centred, then dropped by `shift` (home.css .world).
const placed = (stage, shift = 0) => { const wd = world(stage); return { x: (stage.w - wd.w) / 2, y: (stage.h - wd.h) / 2 + shift, w: wd.w, h: wd.h }; };

test("the frame-0 shift is read back from where the photo box is", () => {
    const stage = { w: 1351, h: 703 };
    near(frameShift(stage.h, placed(stage, 28.5)), 28.5, 1e-9);
    assert.equal(frameShift(stage.h, placed(stage)), 0);
});

// Stages with the 15px scrollbar, as a desktop browser has them.
for (const [w, h, margin, centred] of [[1366, 768, 0.05, true], [1440, 900, 0.07, true], [1920, 1080, 0.07, true], [1366, 680, 0.03, false]]) {
    test(`${w}x${h}: the open spread keeps a margin above and below the pages, and the photo covers the stage`, () => {
        const stage = { w: w - 15, h: h - HEAD }, box = placed(stage, 20);
        const s = zoomSpread(stage, box), dx = spreadDx(stage, box, s);
        for (const side of ["left", "right"]) {
            const p = spreadPage(box, s, dx, 20, side);
            // The world scales about its own centre, so the drop is taken back and the spread sits centred on the stage.
            assert.ok(p.y >= stage.h * margin, `${side} top ${p.y}`);
            assert.ok(p.y + p.h <= stage.h * (1 - margin), `${side} bottom ${p.y + p.h}`);
        }
        // The photo's right edge never comes inside the stage.
        const ox = box.x + 0.4954 * box.w;
        assert.ok(ox + (box.x + box.w - ox) * s + dx >= stage.w - 0.01);
        // The spine lands on the zoom origin, the notebook's centre (a little right of it only on the shortest laptop).
        const spine = spreadPage(box, s, dx, 20, "right").x;
        if (centred) near(spine, ox, 0.01);
        else assert.ok(spine - ox >= 0 && spine - ox < stage.w * 0.05, `spine ${spine - ox}px right`);
    });
}

test("a leaf laid on a page: centres meet and it takes the page's size", () => {
    const t = leafOnPage({ x: 0, y: 0, w: 300, h: 400 }, { x: 600, y: 100, w: 450, h: 700 });
    assert.deepEqual(t, { x: 675, y: 250, scaleX: 1.5, scaleY: 1.75 });
});

test("the pages rise one after another, all have landed before the cards are clickable, and the notebook leaves after the last lift", () => {
    const last = riseTimes(5);
    assert.ok(last.lands <= LANDED_AT);
    assert.ok(RISE.paperAt >= last.fly - 1e-9,"the notebook is still there while the last page lifts off");
    for (let i = 0; i < 5; i++) assert.ok(riseTimes(i + 1).at > riseTimes(i).at);
    assert.ok(riseTimes(0).at > INK.start + INK.duration, "the name is written before the first page rises");
});

test("pen strokes fall inside the ink window in order", () => {
    const w = strokeWindows([{ t0: 0, t1: 0.1336 }, { t0: 0.1392, t1: 0.2311 }, { t0: 0.8786, t1: 1 }]);
    near(w[0].at, INK.start, 1e-9);
    near(w[2].at + w[2].duration, INK.start + INK.duration, 1e-9);
    assert.ok(w[1].at >= w[0].at + w[0].duration);
});

test("cover shades: nothing at rest, the cast lies on the desk side and holds its peak from 60 to 120 degrees", () => {
    const closed = coverShades(0), up = coverShades(90), open = coverShades(178);
    near(closed.castOpacity, 0, 1e-9);
    near(closed.pageOpacity, 0.35, 1e-9);
    near(up.backOpacity, 0.45, 1e-9);
    assert.equal(up.pageOpacity, 0);
    // Never on the page side, and the page side's own shade never passes 0.35.
    for (let d = 0; d <= 178; d += 2) {
        const s = coverShades(d);
        assert.ok(s.castScaleX <= 0, `cast on the page side at ${d}`);
        assert.ok(s.pageOpacity <= 0.35 + 1e-9);
    }
    // 60-120: the peak is held, and the strip beyond the cover's own footprint is CAST_REACH of the book wide.
    for (const d of [60, 75, 90, 105, 120]) {
        const s = coverShades(d);
        near(s.castOpacity, CAST_PEAK, 1e-9);
        near(-s.castScaleX * 0.98 - coverFootprint(d), CAST_REACH, 1e-9);
    }
    // The footprint as drawn: nothing while the cover is over the page; at 130 degrees 0.724 of the book (measured in Chrome).
    assert.equal(coverFootprint(60), 0);
    near(coverFootprint(130.2), 0.724, 0.005);
    near(CAST_REACH, 0.35, 1e-9);
    // Open: the cast stays as the open cover's contact shadow (a thin strip beyond the cover, offset 2% down).
    assert.ok(open.castScaleX < -1);
    near(open.castOpacity, 0.2, 1e-9);
});

test("landed and scaling thresholds", () => {
    assert.equal(isLanded(10.49), false);
    assert.equal(isLanded(10.5), true);
    assert.equal(isScaling(4.29), true);
    assert.equal(isScaling(4.3), false);
});

test("a focus in the Courses block lands where the focused thing is wholly on the stage", () => {
    const len = storyLength({ viewportH: 680, stageH: 615, contentH: 900 });
    const end = TAIL_START + len.tail;
    const at = (shift) => TAIL_START + (len.tail * shift) / len.overflow;
    // The heading link near the top: the latest time keeps its top a margin under the stage's top, not the story's end.
    const head = focusWindow({ top: 60, bottom: 100, stageH: 615, overflow: len.overflow, tail: len.tail, margin: 16 });
    near(head.to, at(44), 1e-9);
    assert.ok(head.to < end);
    near(head.from, TAIL_START, 1e-9);
    // A card at the bottom: only near the end, and the end itself is in its window.
    const last = focusWindow({ top: 600, bottom: 880, stageH: 615, overflow: len.overflow, tail: len.tail, margin: 16 });
    near(last.to, end, 1e-9);
    near(last.from, at(880 - 599), 1e-9);
    // Taller than the stage: its top stays in view.
    const tall = focusWindow({ top: 100, bottom: 900, stageH: 615, overflow: len.overflow, tail: len.tail, margin: 16 });
    near(tall.from, tall.to, 1e-9);
    // No overflow: the whole hold and tail.
    const fits = focusWindow({ top: 60, bottom: 100, stageH: 900, overflow: 0, tail: MIN_TAIL - HOLD });
    near(fits.from, TAIL_START, 1e-9);
    near(fits.to, TAIL_START + MIN_TAIL - HOLD, 1e-9);
});

test("each card fades in on its own leaf as it lands, in the leaves' order, and everything is over before the cards are clickable", () => {
    for (let i = 0; i < 6; i++) {
        const leaf = riseTimes(i), card = cardTimes(i);
        // The flight is power3.out: at the card's first frame the leaf is within 0.5% of its place and size.
        const left = 1 - (card.at - leaf.fly) / RISE.fly;
        assert.ok(card.at < leaf.lands && left ** 3 < 0.005, `card ${i} starts on a leaf still ${left ** 3} away`);
        assert.ok(card.at + card.duration > leaf.lands, "the card is still arriving when the leaf lands");
        // The paper stays under the card until the card is nearly in, and its shadow is gone before it fades.
        assert.ok(card.leafOff >= leaf.lands);
        assert.ok(card.leafOff + card.leafFade <= LANDED_AT + 1e-9);
        assert.ok(card.at + card.duration <= LANDED_AT);
        if (i) near(card.at - cardTimes(i - 1).at, RISE.stagger, 1e-9);
    }
    assert.ok(cardTimes(5).leafOff + cardTimes(5).leafFade <= LAST_TWEEN_END);
});

test("the heading arrives once the notebook has given way, before the last card", () => {
    assert.ok(HEADING.at >= RISE.paperAt + RISE.paperFor - 1e-9);
    assert.ok(HEADING.restAt > HEADING.at);
    assert.ok(HEADING.restAt + HEADING.restFor <= LANDED_AT);
    assert.ok(HEADING.at < cardTimes(5).at);
});

test("the doodles wait for the pen: the underline after the last stroke, the right page done before the first leaf covers it", () => {
    const w = doodleWindows({ right: 6, left: 3 });
    const written = INK.start + INK.duration;
    near(w.left[0].at, written, 1e-9);
    near(w.left[0].duration, 0.4, 1e-9);
    for (const d of w.left) assert.ok(d.at >= written - 1e-9 && d.at + d.duration <= RISE.start + 1e-9);
    near(w.right[0].at, 5.4, 1e-9);
    near(w.right[5].at + w.right[5].duration, 7.2, 1e-9);
    for (let i = 1; i < 6; i++) assert.ok(w.right[i].at > w.right[i - 1].at);
    assert.ok(w.right.every((d) => d.at >= INK.start && d.at + d.duration <= RISE.start));
    // Any count: one doodle, or none, never divides by zero.
    assert.deepEqual(doodleWindows({ right: 1, left: 0 }), { right: [{ at: 5.4, duration: 0.9 }], left: [] });
});

test("the title is gone well before the first zoom ends and ignores the pointer once half faded", () => {
    assert.ok(INTRO.fade < 1);
    assert.ok(INTRO.pastAt <= INTRO.fade);
});
