// Producer tool, not run in CI (and not a Playwright spec).
// Proof for the page turn (Scripts/page-turn/): records the real switch (it mixes CSS, a 2D canvas and WebGL, so it cannot
// be frozen and stepped) and tiles 16-18 video frames, 200ms apart from just before the click, into one strip per run: light to dark, dark to
// light, Arabic to English and English to Arabic at 1440x900 and on a 390px phone (isMobile + hasTouch); then the same
// switches with WebGL off (--disable-3d-apis) and under reduced motion. Each run also reports the language and theme the
// page ends on, frame gaps, long tasks, console errors and overflow, and one theme turn runs at 4x CPU throttle to show the
// slow-device path (and one at 20x, recorded 8s after the press, to show the sheet is never cut and the page lands).
// Both language switches and a phone theme turn also run at 4x; a language run prints the new page's arrival timeline.
// Last, full-resolution crops of the curl's edge: a DPR 3 phone and a 1080p screen at DPR 1 (edge-*.png).
// Every frame carries its time from the press. Output: artifacts/screenshots/motion/page-turn/ (git-ignored).
//   node tools/page-turn-proof.mjs [filter]   (from tests/e2e; BASE_URL)
import { chromium, devices } from '@playwright/test';
import { execFileSync } from 'node:child_process';
import { mkdirSync, rmSync, readdirSync, renameSync } from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const base = process.env.BASE_URL ?? 'https://localhost:7150';
const out = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '../../../artifacts/screenshots/motion/page-turn');
const CHUNK = /\/js\/page-turn-[^/]*\.js/;
// Run from the Windows fonts folder, so drawtext names its font without a drive colon (which the filter parser splits on).
const ffmpeg = (...args) => execFileSync('ffmpeg', ['-loglevel', 'error', '-y', ...args], { cwd: 'C:/Windows/Fonts' });

const desktop = { name: '1440', options: { viewport: { width: 1440, height: 900 } } };
const phone = { name: '390', options: { ...devices['iPhone 13'], viewport: { width: 390, height: 844 } } };

const control = (page, action) => page.locator(`header [data-action='${action}']`).filter({ visible: true }).first();

// Long tasks and frame gaps from the click until 2.6s later (the turn is about 2.1s).
const startMeasure = (page) => page.evaluate(() => {
  const m = { long: [], gaps: [], turning: false, layer: false };
  window.__m = m;
  let last = performance.now();
  const t0 = last;
  // [ms after the click, duration]
  new PerformanceObserver((l) => l.getEntries().forEach((e) => m.long.push([Math.round(e.startTime - t0), Math.round(e.duration)]))).observe({ type: 'longtask' });
  const f = (now) => {
    m.gaps.push(now - last); last = now;
    if (document.querySelector('.turn')) m.layer = true;
    if (document.querySelector('.turn .is-turning, .turn.is-turning')) m.turning = true;
    if (now - t0 < 2600) requestAnimationFrame(f);
  };
  requestAnimationFrame(f);
});
const readMeasure = (page) => page.evaluate(() => {
  const m = window.__m;
  if (!m) return null;
  const g = m.gaps.slice(1);
  return { frames: g.length, over20ms: g.filter((x) => x > 20).length, longestFrame: Math.round(Math.max(0, ...g)), longTasks: m.long, layer: m.layer, slowPath: m.turning };
}).catch(() => null);

// The arrival page of a language switch: when its CSS cover started (the turn-wipe animation), when the font set settled,
// each font loadingdone, when the curl's box or the fade fallback (turn-out) appeared, and the font files it fetched.
// Times are ms after the wipe started.
const arrivalProbe = () => {
  const a = { wipe: null, firstFrame: null, fontsReady: null, loadingdone: [], built: null, curl: null, out: null, long: [] };
  window.__arr = a;
  const t = () => Math.round(performance.now() - (a.wipe ?? 0));
  document.fonts.addEventListener('loadingdone', () => a.loadingdone.push(t()));
  // Long tasks on this page from its start: [start, duration], ms after the wipe started.
  new PerformanceObserver((l) => l.getEntries().forEach((e) => a.long.push([e.startTime, Math.round(e.duration)]))).observe({ type: 'longtask', buffered: true });
  const tick = () => {
    const d = document.documentElement;
    if (a.wipe === null) a.wipe = document.getAnimations().find((x) => x.animationName?.startsWith('turn-wipe'))?.startTime ?? null;
    if (a.firstFrame === null) a.firstFrame = t();
    // The layer is added right after the curl is built (turnAwayOnArrival); the box joins it when the curl starts.
    if (a.built === null && document.querySelector('.turn')) a.built = t();
    if (a.curl === null && document.querySelector('.turn__curl')) a.curl = t();
    if (a.out === null && d.classList.contains('turn-out')) a.out = t();
    if (performance.now() < 6000) requestAnimationFrame(tick);
  };
  requestAnimationFrame(tick);
  document.fonts.ready.then(() => { a.fontsReady = t(); });
};
const readArrival = (page) => page.evaluate(() => {
  const a = window.__arr;
  if (!a) return null;
  const w = a.wipe ?? 0;
  const res = performance.getEntriesByType('resource');
  const fonts = res.filter((r) => r.name.includes('/fonts/')).map((r) => `${r.name.split('/').pop().split('?')[0]}@${Math.round(r.startTime - w)}`);
  const chunk = res.filter((r) => /page-turn-|main\.js/.test(r.name)).map((r) => `${r.name.split('/').pop().split('?')[0]}@${Math.round(r.startTime - w)}-${Math.round(r.responseEnd - w)}`);
  const long = a.long.map(([s, d]) => [Math.round(s - w), d]);
  return { ...a, wipe: a.wipe && Math.round(a.wipe), long, fonts, chunk };
}).catch(() => null);

// A full-resolution crop of the curl's edge (device pixels, not downscaled), taken mid-curl, enlarged 3x with nearest
// neighbour so each device pixel shows as a block. The theme switch is pressed; the shot is taken `at` ms after the curl's
// box appears.
async function edge(browser, { label, size, at = 330 }) {
  const context = await browser.newContext({ ...size.options, colorScheme: 'light', ignoreHTTPSErrors: true });
  const page = await context.newPage();
  await page.goto(`${base}/courses`);
  await page.evaluate(() => document.fonts.ready);
  await page.waitForTimeout(900);
  const target = control(page, 'theme');
  await target.focus();
  await page.waitForTimeout(700);
  await (size.options.hasTouch ? target.tap() : target.click());
  await page.waitForSelector('.turn__curl', { state: 'attached', timeout: 5000 });
  await page.waitForTimeout(at);
  const raw = path.join(out, `_edge-${label}.png`);
  await page.screenshot({ path: raw, scale: 'device' });
  const dpr = await page.evaluate(() => devicePixelRatio);
  const { width, height } = size.options.viewport;
  await context.close();
  // The fold runs diagonally through the middle half way through the curl: a 240 x 240 device-pixel window there.
  const w = 240;
  ffmpeg('-i', raw, '-vf', `crop=${w}:${w}:${Math.round((width * dpr) / 2 - w / 2)}:${Math.round((height * dpr) / 2 - w / 2)},scale=iw*3:ih*3:flags=neighbor`, path.join(out, `edge-${label}.png`));
  console.log(`edge-${label}: dpr ${dpr}, full shot ${raw}`);
}

async function run(browser, { label, size, scheme, lang, action, reduced, throttle, long }) {
  const name = `${label}-${size.name}`;
  const vdir = path.join(out, '_video', name);
  rmSync(vdir, { recursive: true, force: true });
  mkdirSync(vdir, { recursive: true });
  const context = await browser.newContext({
    ...size.options, colorScheme: scheme, reducedMotion: reduced ? 'reduce' : 'no-preference', ignoreHTTPSErrors: true,
    recordVideo: { dir: vdir, size: size.options.viewport },
  });
  const page = await context.newPage();
  const born = Date.now();
  const errors = [];
  const chunks = [];
  page.on('pageerror', (e) => errors.push(e.message));
  page.on('console', (m) => { if (m.type() === 'error') errors.push(m.text()); });
  page.on('request', (r) => { if (CHUNK.test(r.url())) chunks.push(r.url().split('/').pop()); });
  if (action === 'lang') await page.addInitScript(arrivalProbe);
  if (throttle) {
    const cdp = await context.newCDPSession(page);
    await cdp.send('Emulation.setCPUThrottlingRate', { rate: throttle });
  }
  await page.goto(`${base}/courses${lang === 'en' ? '?culture=en' : ''}`);
  await page.evaluate(() => document.fonts.ready);
  await page.waitForTimeout(900);
  const target = control(page, action);
  await target.focus(); // focusin preloads the chunk, as a visitor's pointer or tab does
  await page.waitForTimeout(700);
  await startMeasure(page);
  const clickAt = Date.now();
  await (size === phone ? target.tap() : target.click());
  if (action === 'lang') {
    await page.waitForURL(lang === 'ar' ? /culture=en/ : (u) => !u.search.includes('culture=en'), { timeout: 8000 }).catch(() => {});
    await startMeasure(page).catch(() => {});
  }
  await page.waitForTimeout(long ? 8000 : 3000);
  const m = await readMeasure(page);
  const arrival = action === 'lang' ? await readArrival(page) : null;
  const state = await page.evaluate(() => ({
    lang: document.documentElement.lang, theme: document.documentElement.dataset.themeEffective,
    cover: document.documentElement.classList.contains('turn-cover'), layers: document.querySelectorAll('.turn').length,
    overflow: document.documentElement.scrollWidth - document.documentElement.clientWidth,
    focus: document.activeElement?.dataset?.action ?? document.activeElement?.tagName,
  }));
  const closeAt = Date.now();
  await context.close();
  const video = readdirSync(vdir).find((f) => f.endsWith('.webm'));
  const webm = path.join(out, '_video', `${name}.webm`);
  renameSync(path.join(vdir, video), webm);
  rmSync(vdir, { recursive: true, force: true });
  // The video ends when the context closes; counting back from there is steadier than counting from its first frame.
  const length = Number(execFileSync('ffprobe', ['-v', 'error', '-show_entries', 'format=duration', '-of', 'csv=p=0', webm]).toString().trim());
  const from = Math.max(0, (Number.isFinite(length) ? length - (closeAt - clickAt) / 1000 : (clickAt - born) / 1000) - 0.1);
  const cols = size === phone || long ? 6 : 4;
  // 16 frames (18 on a phone, 42 on a long run) at 200ms from just before the press, so the swing and the ink are in the
  // strip too. Each frame is stamped with its time from the press in ms (from the video's clock, so about ±50ms).
  const count = long ? 42 : size === phone ? 18 : 16;
  const start = Math.max(0, from - 0.5);
  const offset = Math.round((start - from - 0.1) * 1000);
  const stamp = `drawtext=fontfile=consola.ttf:fontsize=${size === phone ? 40 : 30}:fontcolor=white:box=1:boxcolor=black@0.7:boxborderw=6:x=8:y=8:text='%{eif\\:t*1000+(${offset})\\:d} ms'`;
  ffmpeg('-ss', start.toFixed(2), '-i', webm, '-t', (count / 5).toFixed(1), '-vf', `fps=5,${stamp},scale=${size === phone ? 200 : 440}:-1,tile=${cols}x${Math.ceil(count / cols)}:padding=4:color=white`, '-frames:v', '1', path.join(out, `${name}.png`));
  console.log(`${name}: ${JSON.stringify(state)} chunk ${chunks.length ? chunks[0] : 'none'} measure ${JSON.stringify(m)}${arrival ? ` arrival ${JSON.stringify(arrival)}` : ''} errors ${errors.length}${errors.length ? ': ' + errors.join(' | ') : ''}`);
}

mkdirSync(out, { recursive: true });
const only = process.argv[2];
const runs = [];
for (const size of [desktop, phone]) {
  runs.push({ label: 'theme-light-to-dark-ar', size, scheme: 'light', lang: 'ar', action: 'theme' });
  runs.push({ label: 'theme-dark-to-light-en', size, scheme: 'dark', lang: 'en', action: 'theme' });
  runs.push({ label: 'lang-ar-to-en', size, scheme: 'light', lang: 'ar', action: 'lang' });
  runs.push({ label: 'lang-en-to-ar', size, scheme: 'dark', lang: 'en', action: 'lang' });
}
runs.push({ label: 'reduced-theme', size: desktop, scheme: 'light', lang: 'ar', action: 'theme', reduced: true });
runs.push({ label: 'reduced-lang', size: desktop, scheme: 'light', lang: 'ar', action: 'lang', reduced: true });
runs.push({ label: 'throttle4x-theme', size: desktop, scheme: 'light', lang: 'ar', action: 'theme', throttle: 4 });
runs.push({ label: 'throttle20x-theme', size: desktop, scheme: 'light', lang: 'ar', action: 'theme', throttle: 20, long: true });
runs.push({ label: 'throttle4x-lang-ar-to-en', size: desktop, scheme: 'light', lang: 'ar', action: 'lang', throttle: 4 });
runs.push({ label: 'throttle4x-lang-en-to-ar', size: desktop, scheme: 'dark', lang: 'en', action: 'lang', throttle: 4 });
runs.push({ label: 'throttle4x-theme', size: phone, scheme: 'light', lang: 'ar', action: 'theme', throttle: 4 });
const chosen = runs.filter((r) => !only || `${r.label}-${r.size.name}`.includes(only));

const browser = await chromium.launch({ channel: 'chrome' }).catch(() => chromium.launch());
for (const r of chosen) await run(browser, r);
// Edge crops: a phone at DPR 3 (touch, mobile) and a 1080p screen at DPR 1.
const edges = [
  { label: 'phone-dpr3', size: phone },
  { label: 'desktop-1080p-dpr1', size: { name: '1920', options: { viewport: { width: 1920, height: 1080 }, deviceScaleFactor: 1 } } },
];
for (const e of edges) if (!only || `edge-${e.label}`.includes(only)) await edge(browser, e);
await browser.close();

if (!only || 'nogl'.includes(only) || only.startsWith('nogl')) {
  const noGl = await chromium.launch({ channel: 'chrome', args: ['--disable-3d-apis'] }).catch(() => chromium.launch({ args: ['--disable-3d-apis'] }));
  await run(noGl, { label: 'nogl-theme', size: desktop, scheme: 'light', lang: 'ar', action: 'theme' });
  await run(noGl, { label: 'nogl-lang', size: desktop, scheme: 'light', lang: 'ar', action: 'lang' });
  await noGl.close();
}
