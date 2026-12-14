// The page turn of the public theme and language switches, one lazy chunk that shell.js
// fetches on the first hover, focus or touch of a switch and main.js on a page boot.js covered. A ruled sheet swings in
// from the spine, ink spreads over it from the pressed button, the change happens under it, the brand word is written and
// the sheet curls away (page-turn-gl.js). The language switch navigates once covered; the new page finishes the turn.
// The fixed-length parts (swing, word, CSS turn, fades) are CSS animations in Styles/motion.css, started by classes; this
// file draws the ink and drives the curl. Every colour comes from the site's variables at run time. Content is never
// left covered: each wait gives way when the tab is hidden, and every path ends by removing the layer.
import {
    SWING_MS, INK_DELAY_MS, INK_MS, WORD_MS, HOLD_MS, CURL_MS, CSS_TURN_MS, FADE_MS, GIVE_UP_MS, FLAG_KEY, GATE_FROM_MS, GATE_TO_MS,
    inOut, quadInOut, makeBlobs, coverRadius, drawInk, isSlow, makeFlag, canvasSize, curlStartAt, curlFrame, hexRgb
} from "./page-turn-logic.js";
import { probe, createCurl } from "./page-turn-gl.js";

const doc = document;
const root = doc.documentElement;
const rootClass = root.classList;
const FONT = '600 100px "Madarik Sans"';
const now = () => performance.now();
// Short names for strings and calls used several times (the chunk has an 8 KB budget).
const raf = requestAnimationFrame;
const VIS = "visibilitychange";
const rtlPage = () => root.dir === "rtl";
const frame = () => new Promise((r) => raf(r));
const make = (cls, tag = "div") => {
    const el = doc.createElement(tag);
    el.className = cls;
    return el;
};
// The site's colour tokens as they are now (each is a "#rrggbb" value, Styles/tokens.css).
const tokens = () => {
    const style = getComputedStyle(root);
    return (name) => style.getPropertyValue(`--${name}`).trim();
};

let usable;
/**
 * Resolves whether the turn can run here at all: Web Animations, a WebGL context and the curl's program linked (probed
 * once, when the chunk loads on the first hover, focus or touch, before any sheet is shown).
 */
export const ready = () => (usable ??= root.animate ? probe() : Promise.resolve(false));

/** Loads the font of the word the coming switch writes; a word still loading at the cover is left out, never faked. */
export const preloadWord = (word) => word && doc.fonts.load(FONT, word).catch(() => { /* no word then */ });
const shownWord = (word) => (word && doc.fonts.check(FONT, word) ? word : "");

// One run: its waits resolve at once when the tab is hidden (a hidden tab draws no frames, so the turn just finishes).
function startRun() {
    let cutNow;
    const cut = new Promise((r) => { cutNow = r; });
    const run = { cut: false };
    const onHidden = () => { if (doc.hidden) { run.cut = true; cutNow(); } };
    doc.addEventListener(VIS, onHidden);
    const race = (p) => Promise.race([p, cut]);
    run.end = () => doc.removeEventListener(VIS, onHidden);
    run.wait = (ms) => race(new Promise((r) => setTimeout(r, ms)));
    // A frame's time stamp can be earlier than t0 (it is the frame's start), hence the clamp at 0. A draw that throws
    // ends the tween, so the run still reaches its finally and removes the layer.
    run.tween = (ms, draw, ease, tick) => race(new Promise((done, fail) => {
        const t0 = now();
        const step = (t) => {
            const p = run.cut ? 1 : Math.min(1, Math.max(0, t - t0) / ms);
            try {
                draw(ease(p));
                tick?.(t);
            } catch (e) {
                fail(e);
                return;
            }
            if (p < 1) raf(step); else done();
        };
        raf(step);
    }));
    return run;
}
/** Fades a part of the turn out (CSS, 240ms). */
const gone = (run, el) => {
    el?.classList.add("is-gone");
    return run.wait(FADE_MS);
};

// The fixed layer over the page. Wheel and touch scrolling stop at it, so nothing scrolls under the sheet (Lenis listens
// on the window and never hears them).
function layerFor(rtl, lang) {
    const layer = make(lang ? "turn turn--lang" : "turn");
    layer.dir = rtl ? "rtl" : "ltr";
    layer.setAttribute("aria-hidden", "true");
    const stop = (e) => { e.preventDefault(); e.stopPropagation(); };
    for (const type of ["wheel", "touchmove"]) layer.addEventListener(type, stop, { passive: false });
    doc.body.append(layer);
    return layer;
}

// The ruled sheet: the paper, rules and margin line are frozen at the old theme's values (the theme changes under it).
function sheetOn(layer, v) {
    const sheet = make("turn__sheet");
    for (const name of ["surface", "rule", "accent"]) sheet.style.setProperty(`--turn-${name}`, v(name));
    const [k, w, h] = canvasSize(innerWidth, innerHeight, 0.5); // the ink: half resolution at most
    const ink = make("", "canvas");
    ink.width = w;
    ink.height = h;
    sheet.append(ink, make("turn__shade"));
    layer.append(sheet);
    return { layer, sheet, ctx: ink.getContext("2d"), k, w, h };
}

const centre = (el) => {
    const r = el.getBoundingClientRect();
    return r.width ? [r.left + r.width / 2, r.top + r.height / 2] : [rtlPage() ? 0 : innerWidth, 0];
};

// Steps 1-2: the sheet swings in (CSS) while the ink spreads from the button. Resolves at the cover with the frame gate's
// verdict (slow: the ink becomes one plain disc and the sheet later leaves with the CSS turn instead of the curl).
async function cover(run, s, [ox, oy], ink) {
    const swung = run.wait(SWING_MS);
    const { ctx, w, h, k } = s;
    const x = ox * k;
    const y = oy * k;
    const maxR = coverRadius(x, y, w, h);
    const blobs = makeBlobs(80, Math.random);
    const t0 = now();
    const frames = [];
    let last = 0;
    let slow = null;
    ctx.fillStyle = ink;
    await run.wait(INK_DELAY_MS);
    // The gate: every frame gap that ends from 120ms on, up to and including the first frame past 300ms (so a device whose
    // frames are further apart than the window still gives one gap).
    await run.tween(INK_MS, (p) => { ctx.clearRect(0, 0, w, h); drawInk(ctx, x, y, maxR, p, blobs, slow); }, inOut, (t) => {
        const since = t - t0;
        if (slow === null) {
            if (last && since >= GATE_FROM_MS) frames.push(t - last);
            if (since > GATE_TO_MS && frames.length) slow = isSlow(frames);
        }
        last = t;
    });
    await swung;
    ctx.fillRect(0, 0, w, h);
    return run.cut ? false : slow ?? isSlow(frames);
}

function wordOn(layer, word, writing) {
    if (!word) return null;
    const el = make(writing ? "turn__word is-writing" : "turn__word");
    el.append(make("", "span"));
    el.firstChild.textContent = word;
    layer.append(el);
    return el;
}

// The curl, built while the page is fully covered and still (a WebGL context costs a long task; built in the press it
// delayed the swing and stalled the ink), inside a box that also holds the shadow it casts; the box is mirrored in RTL,
// where the spine is on the right. It draws its first frame at once, off screen, so the GPU prepares the draw then and
// not on the curl's first frame. Null when it cannot be built.
function buildCurl(face, back) {
    try {
        const curl = createCurl(innerWidth, innerHeight, matchMedia("(pointer: coarse)").matches, hexRgb(face), hexRgb(back));
        if (curl) {
            curl.render(0);
            curl.box = make("turn__curl");
            curl.box.append(curl.fold = make("turn__fold"), curl.canvas);
        }
        return curl;
    } catch {
        return null;
    }
}

// The curl itself: render(0) and the swap from the cover it replaces happen in one task, so no frame shows neither.
// The fold's shadow follows the cylinder: its left edge on the line u = c + R, as wide as 4R, fading over the last 30%.
// It is a compositor animation sampled from the same curve (25 keyframes), so no frame restyles the page while the
// script draws the curl; its tilt (the fold's direction, constant) is the CSS rotate of .turn__fold.
async function curlAway(run, curl, replaced, layer, word) {
    curl.fold.animate(Array.from({ length: 25 }, (_, i) => {
        const f = curlFrame(quadInOut(i / 24), curl.g);
        return { transform: `translate(${f.c + f.R}px,-50%) scaleX(${f.R / 100})`, opacity: f.shadow };
    }), { duration: CURL_MS, fill: "both" });
    curl.render(0);
    layer.append(curl.box);
    replaced();
    gone(run, word);
    await run.tween(CURL_MS, curl.render, quadInOut);
    if (curl.lost) await gone(run, curl.box);
    curl.dispose();
}

/**
 * The theme switch. Returns false (nothing shown) when the turn cannot run here; the caller then uses the circle reveal.
 * apply() writes the new theme; warm(next) decodes its hero photos (theme-transition.js, the 400ms rule).
 */
export async function runThemeTurn(button, word, next, apply, warm) {
    if (!(await ready())) return false;
    const v = tokens();
    const face = v(`turn-${next}-bg`);
    const back = v("surface");
    const run = startRun();
    const s = sheetOn(layerFor(rtlPage()), v);
    let curl = null;
    let applied = false;
    // The theme changes under the cover with the page's colour transitions off (:root.turn-still, Styles/motion.css):
    // otherwise some forty links and buttons fade their colours frame by frame under the sheet, repainting the page while
    // the word is written. The style is computed once with them off, then they are put back with nothing left to animate.
    const change = () => {
        if (applied) return;
        applied = true;
        rootClass.add("turn-still");
        apply();
        root.offsetTop;
        rootClass.remove("turn-still");
    };
    try {
        // The next theme's photos are decoded while the page is covered (at most 400ms from the press, usually done on hover).
        const warmed = Promise.race([warm(next), run.wait(400)]);
        const slow = await cover(run, s, centre(button), face);
        await warmed;
        change();
        await frame();
        // Built now, while nothing on screen moves (see buildCurl).
        if (!slow) curl = buildCurl(face, back);
        await frame();
        // Steps 4-5: the word is written (a compositor animation), then the sheet leaves.
        const el = wordOn(s.layer, shownWord(word), true);
        await run.wait(WORD_MS + HOLD_MS);
        if (curl && !slow && !run.cut && !curl.lost) await curlAway(run, curl, () => s.sheet.remove(), s.layer, el);
        else {
            gone(run, el);
            if (slow) s.layer.classList.add("is-turning");
            await (slow ? run.wait(CSS_TURN_MS) : gone(run, s.sheet));
        }
    } finally {
        curl?.dispose();
        change();
        s.layer.remove();
        run.end();
    }
    return true;
}

/**
 * The language switch, steps 1-2 on the old page: covers it, leaves the flag for the new page and calls go() (which
 * navigates). Returns false (nothing shown) when the turn cannot run; the caller then simply navigates. done() runs if
 * the page is still here 4s later (once shown again, if the tab is hidden then), or comes back from the back-forward
 * cache: the page is uncovered.
 */
export async function coverForLanguage(control, word, to, keyboard, go, done) {
    if (!(await ready())) return false;
    const v = tokens();
    const run = startRun();
    const s = sheetOn(layerFor(to === "ar", true), v);
    let open = true;
    const uncover = () => {
        if (!open) return;
        open = false;
        removeEventListener("pageshow", restored);
        run.end();
        s.layer.remove();
        done();
    };
    // A hidden tab keeps its cover until it is shown again, then uncovers (a navigation that stalled or failed while
    // the tab was hidden must not leave the page blocked and the switches locked). Once uncovered it does nothing.
    const giveUp = async () => {
        if (doc.hidden) {
            doc.addEventListener(VIS, giveUp, { once: true });
            return;
        }
        await gone(run, s.layer);
        uncover();
    };
    const restored = (e) => { if (e.persisted) uncover(); };
    addEventListener("pageshow", restored);
    try {
        await cover(run, s, centre(control), v("ink"));
    } catch (e) {
        uncover(); // the caller then simply navigates
        throw e;
    }
    const shown = shownWord(word);
    s.ctx.font = FONT;
    try {
        sessionStorage.setItem(FLAG_KEY, makeFlag(to, shown, Date.now(), s.ctx.measureText(shown).width / 100, keyboard));
    } catch { /* storage refused: the new page simply opens uncovered */ }
    go();
    setTimeout(giveUp, GIVE_UP_MS);
    return true;
}

/**
 * The new page of a language switch (boot.js covered it before the first paint with :root.turn-cover): the GL sheet
 * takes the CSS cover's place in one frame once the word is written, then curls away. Focus goes to the language control.
 */
export async function turnAwayOnArrival() {
    const data = root.dataset;
    const word = data.turnWord;
    const keyboard = data.turnKb === "1";
    const started = doc.getAnimations().find((a) => a.animationName?.startsWith("turn-wipe"))?.startTime ?? now();
    const uncover = () => {
        rootClass.remove("turn-cover", "turn-out");
        delete data.turnWord;
    };
    // Focus moves once the page is fully shown: focusing the switch loads and probes this page's copy of the turn, which
    // must not happen while the curl is drawing.
    const focusSwitch = () => [...doc.querySelectorAll("[data-action='lang']")].find((c) => c.getClientRects().length)
        ?.focus({ preventScroll: true, focusVisible: keyboard });
    const v = tokens();
    // The CSS cover fades on its own at 1.8s: a script this late leaves it to that. No probe here: the page that set the
    // flag ran the turn, so this browser linked the program a moment ago (and a probe now would wait on the GPU, which is
    // drawing this page under the cover).
    // buildCurl never throws (it returns null instead); everything after it runs inside the try, so its context is
    // always released.
    const curl = rootClass.contains("turn-cover") && now() < started + 1600 && root.animate && buildCurl(v("ink"), v("surface"));
    if (!curl) {
        rootClass.add("turn-out");
        setTimeout(() => {
            if (!rootClass.contains("turn-cover")) return;
            uncover();
            focusSwitch();
        }, FADE_MS);
        return;
    }
    let layer, run;
    try {
        layer = layerFor(rtlPage(), true);
        run = startRun();
        await run.wait(curlStartAt(started + WORD_MS, now()) - now());
        await frame();
        await curlAway(run, curl, uncover, layer, wordOn(layer, word, false));
    } finally {
        curl.dispose();
        layer?.remove();
        run?.end();
        uncover();
        focusSwitch();
    }
}
