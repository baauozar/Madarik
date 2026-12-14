// Pure numbers for the home desk story (motion/desk.js), so node tests can check them without a browser.
// Source: the approved hero demo.
// Geometry is in fractions of the 2000 x 1125 desk photo; times are timeline units.

export const COVER = { w: 0.2267, h: 0.6253 };
export const BOOK_TOP = 0.1877;
export const SPINE_X = 0.6087;
export const NOTEBOOK_X = 0.4954;

// The demo's timeline: the last tween ends at 10.55, then at least 0.6 of hold. 380vh of scroll for 11.15 units.
// The Courses block holds still for HOLD after the cards land; only then does a tail scroll it up (short screens), so the
// heading is read before it moves under the header.
export const LAST_TWEEN_END = 10.55;
export const MIN_TAIL = 0.6;
export const HOLD = 0.3;
export const TAIL_START = LAST_TWEEN_END + HOLD;
export const SCROLL_SCREENS = 3.8;
export const DEMO_UNITS = LAST_TWEEN_END + MIN_TAIL;
export const INK = { start: 4.4, duration: 2.2 };
export const LANDED_AT = 10.5;
// The title and its actions fade over the first 0.7 (power1.in: half gone at 0.5) and ignore the pointer from there.
export const INTRO = { fade: 0.7, pastAt: 0.5 };
// The world scales until 2.3 + 2 = 4.3; past it nothing in the world moves, so its layer is dropped and the ink re-rasters sharp.
export const SCALE_ENDS = 4.3;

// stage: { w, h } of the sticky stage (not the window: the header stays above it). world: { w, h } of the photo box at scale 1.
export function bookSize(world) {
    return { w: world.w * COVER.w, h: world.h * COVER.h };
}

// First zoom: the closed notebook fills 86% of the stage height, never below 1.
export function zoomIn(stage, world) {
    return Math.max(1, (stage.h * 0.86) / bookSize(world).h);
}

// Open spread: both pages fit 94% of the width and 84% of the height (the demo's 92% left the page bottoms and the board under
// them at the window's edge on a laptop: owner feedback 2026-12-13). Clamped at 1: on a portrait-ish desktop window the value
// drops below 1 and the photo would no longer cover the stage (bands at the sides); with the clamp only the outer edge of each
// page is cropped.
export const SPREAD_FIT = { w: 0.94, h: 0.84 };
// On a wide stage the photo is barely wider than the stage, and once the spine is moved to the centre a small zoom leaves a
// band of page background at the right. So the zoom goes up (to coverZoom, at most the demo's 92% height) until the photo
// covers the stage; on a very short wide stage (1366 x 680) what is still missing is taken off the shift (spreadDx), so
// the spine sits a little right of the centre instead of a band showing.
const SPREAD_MAX_H = 0.92;
export function zoomSpread(stage, world) {
    const book = bookSize(world);
    const fitW = (stage.w * SPREAD_FIT.w) / (2 * book.w);
    const fit = Math.min(fitW, (stage.h * SPREAD_FIT.h) / book.h);
    const most = Math.min(fitW, (stage.h * SPREAD_MAX_H) / book.h);
    return Math.max(1, fit, Math.min(coverZoom(stage, world), most));
}

const boxX = (stage, world) => world.x ?? (stage.w - world.w) / 2;

// The least spread zoom at which the photo still covers the stage's right edge with the spine on the zoom origin.
// world.x defaults to a centred box.
export function coverZoom(stage, world) {
    const ox = boxX(stage, world) + NOTEBOOK_X * world.w;
    return (stage.w - ox) / ((1 - SPINE_X) * world.w);
}

// The spread's horizontal move: spreadShift, less whatever would uncover the stage's right edge.
export function spreadDx(stage, world, scale) {
    const x = boxX(stage, world);
    const ox = x + NOTEBOOK_X * world.w;
    const right = ox + (x + world.w - ox) * scale; // the photo's right edge before the move
    return Math.max(spreadShift(world, scale), stage.w - right);
}

// A page of the open spread, in the stage's coordinates, once the world has its spread zoom. world: { x, y, w, h } of the
// photo box at scale 1 in the stage; it scales about NOTEBOOK_X / 50%, moves by dx (spreadDx) and back up by the frame-0 shift.
// side "right": the cover's inside (spine to 2 x the cover width); "left": the page under the cover.
export function spreadPage(world, scale, dx, shift, side = "right") {
    const ox = world.x + NOTEBOOK_X * world.w, oy = world.y + world.h / 2;
    const book = bookSize(world);
    const left = world.x + (side === "right" ? SPINE_X : SPINE_X - COVER.w) * world.w;
    const top = world.y + BOOK_TOP * world.h;
    const x = (px) => ox + (px - ox) * scale + dx;
    const y = (py) => oy + (py - oy) * scale - shift;
    return { x: x(left), y: y(top), w: book.w * scale, h: book.h * scale };
}

// The shift that puts the spine on the zoom origin's x (physical px, never mirrored: the photo is the same in both languages).
export function spreadShift(world, scale) {
    return -(SPINE_X - NOTEBOOK_X) * world.w * scale;
}

// Scroll length per timeline unit: the demo's 380vh over 11.15 units, kept constant so a longer tail means a longer scroll.
export function pxPerUnit(viewportH) {
    return (SCROLL_SCREENS * viewportH) / DEMO_UNITS;
}

// The Courses block is taller than the stage on short screens: after the HOLD the tail scrolls it up by the overflow, 1:1
// with the wheel. Without overflow the story is the demo's 11.15 units (the hold and the rest of the 0.6). Returns the tail
// length in units (it starts at TAIL_START) and the whole story's scroll length in px (the wrapper is the stage plus this).
export function storyLength({ viewportH, stageH, contentH }) {
    const unit = pxPerUnit(viewportH);
    const overflow = Math.max(0, Math.ceil(contentH - stageH));
    const tail = Math.max(MIN_TAIL - HOLD, overflow / unit);
    const units = TAIL_START + tail;
    return { overflow, tail, units, scroll: Math.round(units * unit), unit };
}

// How far home.css moved the photo down in frame 0 (.world --shift, which depends on the title's real size): the photo box's
// top less the top it would have centred in the stage. desk.js takes it back during the first zoom.
export function frameShift(stageH, world) {
    return Math.max(0, world.y - (stageH - world.h) / 2);
}

// The pages rise (owner feedback 2026-12-13): each leaf appears on the open right page, lifts with its shadow, then flies to
// its card; the notebook gives way to the site's background only once the last one has lifted off, and quickly (0.4: over
// the first build's 0.7 the half-faded notebook hung behind the landing leaves as a grey ghost). Timeline units.
export const RISE = {
    start: 7.3, stagger: 0.2, appear: 0.12, lift: 0.3, fly: 1.3, settle: 0.3,
    liftY: 0.03, liftScale: 1.04, tilt: 1.5, paperAt: 8.6, paperFor: 0.4
};
// Leaf i: when it appears and lifts, when it flies, when its shadow fades (it lands at fly + RISE.fly).
export function riseTimes(i, r = RISE) {
    const at = r.start + i * r.stagger;
    const fly = at + r.lift;
    return { at, fly, shadowOff: fly + r.fly - r.settle, lands: fly + r.fly };
}
// The hand-off, leaf by leaf: the real card fades in on its own leaf as that leaf comes to rest (the flight is power3.out, so
// over its last 0.15 the leaf is within 0.2% of its place and size), then the leaf's ruled paper fades under the card. The
// last card is in by 10.2 and the last leaf gone by 10.4, before LANDED_AT.
export const CARD = { lead: 0.15, fade: 0.45, leafAfter: 0.15, leafFade: 0.35 };
export function cardTimes(i, r = RISE, c = CARD) {
    const lands = riseTimes(i, r).lands;
    return { at: lands - c.lead, duration: c.fade, leafOff: lands + c.leafAfter, leafFade: c.leafFade };
}
// The Courses heading rises by line once the notebook has given way (RISE.paperAt + RISE.paperFor: a heading over the
// half-faded photo read as a ghost), then its lead and its link fade in.
export const HEAD = { at: 9, duration: 0.6, stagger: 0.08, restAt: 9.2, restFor: 0.5 };

// The doodles wait for the pen. Right page (the open cover's inside): one after another from 5.4, all drawn by 7.2, before
// the first leaf appears on that page at RISE.start. Left page: the underline is struck once the name is written (the ink
// ends at 6.6), then the two note lines under it, done by RISE.start.
// counts: { right, left } doodles in document order, the underline first on the left. Returns { right: [], left: [] } of
// { at, duration }.
export const DOODLES = { rightAt: 5.4, rightEnd: 7.2, rightFor: 0.9, underlineFor: 0.4, noteAt: 0.25, noteStep: 0.15, noteFor: 0.3 };
export function doodleWindows({ right, left }, d = DOODLES, ink = INK) {
    const step = right > 1 ? (d.rightEnd - d.rightAt - d.rightFor) / (right - 1) : 0;
    const written = ink.start + ink.duration;
    return {
        right: Array.from({ length: right }, (_, i) => ({ at: d.rightAt + i * step, duration: d.rightFor })),
        left: Array.from({ length: left }, (_, i) => (i === 0
            ? { at: written, duration: d.underlineFor }
            : { at: written + d.noteAt + (i - 1) * d.noteStep, duration: d.noteFor }))
    };
}

// The transform that lays a card's cell over a page rect (both in the same coordinates, the cell untransformed): the li's
// centre goes to the page's centre and it scales (unevenly) to the page's size, so the leaf on it looks like that page.
export function leafOnPage(cell, page) {
    return {
        x: page.x + page.w / 2 - (cell.x + cell.w / 2),
        y: page.y + page.h / 2 - (cell.y + cell.h / 2),
        scaleX: page.w / cell.w,
        scaleY: page.h / cell.h
    };
}

// The pen strokes of the ink word: each stroke draws in its own window (fractions of the ink window, from
// design/source/hero-ink/ink-strokes.json, written on the paths as data-t0/data-t1), at constant speed.
export function strokeWindows(windows, ink = INK) {
    return windows.map(({ t0, t1 }) => ({ at: ink.start + t0 * ink.duration, duration: Math.max(0.001, (t1 - t0) * ink.duration) }));
}

// The cover's shadows from its angle (degrees, 0 closed, 178 open). Opacity and scale only.
//   cast: the standing cover's shadow on the desk, right of the spine (the photo's light comes from the top left), always a
//         negative scale about the spine. It grows in over 20-60, is CAST_REACH of the book wide beyond whatever the cover
//         itself covers and at CAST_PEAK opacity from 60 to 120, then shrinks to the open cover's contact strip (the cast is
//         offset 2% down) at 0.2 by 178, so the right page lies on the desk instead of looking pasted on.
//   page: the shade under the closed cover (the page side never gets more than 0.35), gone by 60 degrees.
//   back: the cover's inside, dark while edge-on.
// Strength while the cover stands up (0.5 in the first build; the owner found the opening flat).
export const CAST_PEAK = 0.6;
export const CAST_REACH = 0.35;
const CONTACT = 0.03;
const CAST_BOX = 0.98; // the cast's box is 98% of the book wide (home.css .cast)
const DEPTH = 12; // the book's perspective in book widths (home.css .book), its origin the book's centre (half a width from the spine)
const smooth = (x, a, b) => { const k = Math.min(1, Math.max(0, (x - a) / (b - a))); return k * k * (3 - 2 * k); };
export function coverFootprint(deg) {
    const t = (Math.min(180, Math.max(0, deg)) * Math.PI) / 180;
    const reach = -Math.cos(t);
    return reach <= 0 ? 0 : (0.5 + reach) / (1 - Math.sin(t) / DEPTH) - 0.5;
}
export function coverShades(deg) {
    const d = Math.min(180, Math.max(0, deg));
    const t = (d * Math.PI) / 180;
    const rise = smooth(d, 20, 60), fall = smooth(d, 120, 178);
    // What the cover covers on the desk side itself (its footprint past 90, as drawn: the raised free edge is enlarged by the
    // perspective away from the book's centre), then the strip of shadow beyond it.
    const footprint = coverFootprint(d);
    const strip = CAST_REACH * rise * (1 - fall) + CONTACT * fall;
    return {
        castScaleX: -(footprint + strip) / CAST_BOX,
        castOpacity: CAST_PEAK * rise * (1 - fall) + 0.2 * fall,
        pageOpacity: 0.35 * (1 - Math.min(1, d / 60)),
        backOpacity: 0.45 * Math.sin(t)
    };
}

// A keyboard focus inside the Courses block: the timeline window in which the focused thing is wholly on the stage.
// top / bottom: its place in the block (untransformed px). From TAIL_START the cards have landed and held; the tail then
// moves the block up by its overflow, linearly over its length. `to` is the latest such time (the story's end when the
// thing is still visible there), `from` the earliest; a thing taller than the stage keeps its top in view.
export function focusWindow({ top, bottom, stageH, overflow, tail, margin = 16 }) {
    if (overflow <= 0) return { from: TAIL_START, to: TAIL_START + tail };
    const hi = Math.min(overflow, Math.max(0, top - margin));
    const lo = Math.min(hi, Math.max(0, bottom - (stageH - margin)));
    const at = (shift) => TAIL_START + (tail * shift) / overflow;
    return { from: at(lo), to: at(hi) };
}

export const isLanded = (time) => time >= LANDED_AT;
export const isScaling = (time) => time < SCALE_ENDS;
