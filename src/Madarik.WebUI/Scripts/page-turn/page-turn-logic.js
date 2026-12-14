// Pure rules of the page turn: its timings, the ink's shape, the cross-page flag of the
// language switch, the frame gate, the canvas size caps and the curl's geometry. No DOM here, so the rules are tested in
// Scripts/tests/page-turn-logic.test.mjs; page-turn.js and page-turn-gl.js do the drawing. Named constants, not one
// object, so the minifier can shorten them (the chunk has an 8 KB budget).

export const SWING_MS = 560; // the sheet swings in from the spine (a CSS animation, Styles/motion.css)
export const INK_DELAY_MS = 120; // the ink starts while the sheet is still moving
export const INK_MS = 560; // and covers the page at INK_DELAY_MS + INK_MS (about 680ms)
export const WORD_MS = 420; // the brand word is written (CSS)
export const HOLD_MS = 100; // and read for a moment
export const CURL_MS = 860; // the sheet curls away (page-turn-gl.js)
export const CSS_TURN_MS = 680; // the slow-device turn (CSS rotateY), no curl
export const FADE_MS = 240; // the word, and a sheet whose curl failed, fade out (CSS)
export const DECIDE_MS = 120; // the most a press waits for the chunk before the fallback runs (shell.js)
export const GIVE_UP_MS = 4000; // an old page still shown this long after navigating uncovers itself
export const FLAG_KEY = "madarik:turn";
export const FLAG_TTL_MS = 8000;
/** The frame gate measures the ink's first 180ms (120-300ms after the press); a median frame over 32ms = slow. */
export const GATE_FROM_MS = 120;
export const GATE_TO_MS = 300;
export const SLOW_FRAME_MS = 32;

export const inOut = (p) => (p < 0.5 ? 4 * p * p * p : 1 - Math.pow(-2 * p + 2, 3) / 2);
export const quadInOut = (p) => (p < 0.5 ? 2 * p * p : 1 - Math.pow(-2 * p + 2, 2) / 2);

/**
 * The sheet hangs on the inline-start edge of the language shown after the switch (right for Arabic), and starts edge-on,
 * turned 90deg toward the reader (the keyframes turn-swing / turn-swing-rtl in Styles/motion.css).
 */
export const swingAngle = (rtl) => (rtl ? 90 : -90);

/** The ink's blots round its edge: [angle, distance (share of the radius), size, start delay]. rng is Math.random in use. */
export const makeBlobs = (n, rng) => Array.from({ length: n }, () => [rng() * 6.2832, 0.45 + rng() * 0.5, 0.1 + rng() * 0.2, rng() * 0.35]);

/** The radius that covers a w × h canvas from (x, y). */
export const coverRadius = (x, y, w, h) => Math.hypot(Math.max(x, w - x), Math.max(y, h - y));

/**
 * Draws the ink at progress p (0-1) on a 2D context: a disc that reaches 106% of the cover radius, plus blots that grow
 * on their own delay. plain = one disc only (the slow-device ink). Only arc/fill are used, so a fake context tests it.
 */
export function drawInk(ctx, x, y, maxR, p, blobs, plain) {
    const R = maxR * 1.12 * p;
    const dot = (cx, cy, r) => {
        ctx.beginPath();
        ctx.arc(cx, cy, Math.max(0, r), 0, 6.2832); // arc throws on a negative radius
        ctx.fill();
    };
    if (plain) return dot(x, y, maxR * 1.01 * p);
    dot(x, y, R * 0.95);
    for (const [a, d, r, delay] of blobs) {
        const q = Math.min(1, (p - delay) / (1 - delay));
        if (q > 0) dot(x + Math.cos(a) * R * d, y + Math.sin(a) * R * d, R * r * (1 - (1 - q) * (1 - q)));
    }
}

/** The median of a list of frame times (0 for none). */
export function median(list) {
    const s = [...list].sort((a, b) => a - b);
    const m = s.length >> 1;
    return !s.length ? 0 : s.length % 2 ? s[m] : (s[m - 1] + s[m]) / 2;
}

/**
 * True when the device is too slow for the curl: the median frame over the gate window is above 32ms. No frame at all
 * in the window means the frames are further apart than the window is long: slow.
 */
export const isSlow = (frames) => !frames.length || median(frames) > SLOW_FRAME_MS;

/**
 * The cross-page flag of the language switch, as stored in sessionStorage. w = the word's width in em (its overlay is
 * sized from it before any script runs); kb = the press came from the keyboard (focus is shown on the new page).
 */
export const makeFlag = (to, word, at, w, kb) => JSON.stringify({ to, word, at, w, kb });

/**
 * The flag as the new page may use it, or null: valid for 8s only, only when its language is the page's own (a back
 * navigation or another tab never gets a cover), and only with a short word (it is shown as text, never as markup; empty
 * when its font was not ready, then the cover has no word). wwwroot/js/boot.js applies the same rule in plain ES5 before
 * the first paint; keep the two in step.
 */
export function readFlag(raw, now, lang) {
    let f;
    try { f = JSON.parse(raw); } catch { return null; }
    if (!f || typeof f !== "object" || f.to !== lang || typeof f.at !== "number") return null;
    if (!(now - f.at >= 0 && now - f.at < FLAG_TTL_MS)) return null;
    if (typeof f.word !== "string" || f.word.length > 40) return null;
    const w = typeof f.w === "number" && f.w > 0 && f.w < 20 ? f.w : 4.5;
    return { to: f.to, word: f.word, at: f.at, w, kb: f.kb === true };
}

/**
 * The canvas backing store: device pixels up to DPR 2 (1.5 on coarse pointers), and never more than 3 megapixels or 4096
 * pixels a side, whichever bites first. Returns [scale, width, height].
 */
export function canvasSize(w, h, dpr, coarse) {
    const k = Math.min(dpr || 1, coarse ? 1.5 : 2, Math.sqrt(3e6 / (w * h)), 4096 / w, 4096 / h);
    return [k, Math.ceil(w * k), Math.ceil(h * k)];
}

/** The curl's mesh: dense across the bend (220 × 24 cells, 120 × 24 on coarse pointers). Returns [cols, rows]. */
export const meshSize = (coarse) => (coarse ? [120, 24] : [220, 24]);

/** The mesh's vertices (CSS pixels of a W × H sheet) and its triangles. */
export function meshGrid(cols, rows, W, H) {
    const pos = [];
    const idx = [];
    for (let j = 0; j <= rows; j++) for (let i = 0; i <= cols; i++) pos.push((i / cols) * W, (j / rows) * H);
    for (let j = 0; j < rows; j++) for (let i = 0; i < cols; i++) {
        const a = j * (cols + 1) + i;
        const d = a + cols + 1;
        idx.push(a, d, a + 1, a + 1, d, d + 1);
    }
    return [new Float32Array(pos), new Uint16Array(idx)];
}

/**
 * Where the curl runs: the fold travels along a direction tilted 0.2 down (dx, dy), so the page lifts at its lower free
 * corner. u0..u1 is the sheet's extent along it; R0 the cylinder's resting radius.
 */
export function curlGeometry(W, H) {
    const l = Math.hypot(1, 0.2);
    const dx = 1 / l;
    const dy = 0.2 / l;
    return { dx, dy, u0: 0, u1: W * dx + H * dy, R0: Math.max(26, Math.min(58, Math.min(W, H) * 0.085)) };
}

/**
 * One frame of the curl at eased progress e: the cylinder grows in the middle of the turn (R), its axis rolls from past
 * the free edge to past the spine (c), and the shadow under it fades over the last 30%.
 */
export function curlFrame(e, { u0, u1, R0 }) {
    const from = u1 + R0 * 0.6;
    const to = u0 - 2.325 * R0;
    return { R: R0 * (1 + 0.55 * Math.sin(Math.PI * e)), c: from + (to - from) * e, shadow: Math.min(1, (1 - e) / 0.3) };
}

/** On a new page the curl starts at the later of "word written + hold" and "chunk ready" (both in page milliseconds). */
export const curlStartAt = (wordEnd, ready) => Math.max(wordEnd + HOLD_MS, ready);

/** "#rrggbb" (the site's colour tokens are all written so) as [r, g, b] 0-1 for the curl's shaders. */
export const hexRgb = (hex) => [1, 3, 5].map((i) => parseInt(hex.slice(i, i + 2), 16) / 255);
