// Producer tool, not run in CI (and not a Playwright spec).
// Proof for the theme switch (Scripts/theme-transition.js): presses the real toggle, freezes the reveal and steps it in 60ms
// frames, light to dark and back, Arabic and English, on the home page (top and mid-story), an auth page and a dashboard,
// at 1440x900 and on a 390px phone. Also reports, per run: the scroll position before and after, layout shifts, console
// errors and the frame pacing of a real-time switch. Output: artifacts/screenshots/motion/theme-transition/ (git-ignored frames).
//   E2E_STUDENT_EMAIL=... E2E_STUDENT_PASSWORD=... node tools/theme-transition-proof.mjs   (from tests/e2e; BASE_URL)
import { chromium, devices } from '@playwright/test';
import { execFileSync } from 'node:child_process';
import { mkdirSync, rmSync } from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const base = process.env.BASE_URL ?? 'https://localhost:7150';
const out = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '../../../artifacts/screenshots/motion/theme-transition');
const STEP = 60;
const END = 600;
const ffmpeg = (...args) => execFileSync('ffmpeg', ['-loglevel', 'error', '-y', ...args]);

const desktop = { name: '1440', options: { viewport: { width: 1440, height: 900 } } };
const phone = { name: '390', options: { ...devices['iPhone 13'], viewport: { width: 390, height: 844 } } };

// Presses the toggle the visitor can see (opening the menu first on a phone when it lives there), then freezes the reveal.
async function pressAndFreeze(page) {
  return page.evaluate(() => new Promise((resolve) => {
    const visible = (el) => el.getClientRects().length > 0 && getComputedStyle(el).visibility !== 'hidden';
    const btn = [...document.querySelectorAll("[data-action='theme']")].find(visible);
    if (!btn) { resolve({ error: 'no visible toggle' }); return; }
    const before = new Set(document.getAnimations());
    const t0 = performance.now();
    btn.click();
    const poll = () => {
      const fresh = document.getAnimations().filter((a) => !before.has(a));
      if (fresh.some((a) => a.effect?.getKeyframes().some((k) => '--theme-reveal' in k))) {
        fresh.forEach((a) => a.pause());
        window.__themeAnims = fresh;
        resolve({ startedAfter: Math.round(performance.now() - t0), animations: fresh.length });
      } else if (performance.now() - t0 > 3000) resolve({ error: 'no reveal started' });
      else requestAnimationFrame(poll);
    };
    requestAnimationFrame(poll);
  }));
}

const seek = (page, t) => page.evaluate((t) => {
  window.__themeAnims.forEach((a) => { a.currentTime = t; });
  return new Promise((r) => requestAnimationFrame(() => requestAnimationFrame(r)));
}, t);

const finish = (page) => page.evaluate(() => { window.__themeAnims.forEach((a) => a.finish()); return new Promise((r) => setTimeout(r, 150)); });

// One real-time switch: frame gaps on the main thread while the reveal runs, scroll before and after, layout shifts.
const realTime = (page) => page.evaluate(() => new Promise((resolve) => {
  const btn = [...document.querySelectorAll("[data-action='theme']")].find((el) => el.getClientRects().length > 0);
  const y0 = scrollY;
  let shift = 0;
  const po = new PerformanceObserver((l) => l.getEntries().forEach((e) => { if (!e.hadRecentInput) shift += e.value; }));
  po.observe({ type: 'layout-shift' });
  const gaps = [];
  let last = performance.now();
  const t0 = last;
  btn.click();
  const f = (now) => {
    gaps.push(now - last); last = now;
    if (now - t0 < 1100) requestAnimationFrame(f);
    else { po.disconnect(); resolve({ scrollBefore: Math.round(y0), scrollAfter: Math.round(scrollY), cls: +shift.toFixed(4), frames: gaps.length, over20ms: gaps.filter((g) => g > 20).length, longest: Math.round(Math.max(...gaps)), themeClassLeft: document.documentElement.classList.contains('theme-reveal') }); }
  };
  requestAnimationFrame(f);
}));

async function run(browser, { label, url, size, scheme, scroll, signIn }) {
  const name = `${label}-${size.name}-${scheme === 'light' ? 'light-to-dark' : 'dark-to-light'}`;
  const dir = path.join(out, name);
  rmSync(dir, { recursive: true, force: true });
  mkdirSync(dir, { recursive: true });
  const context = await browser.newContext({ ...size.options, colorScheme: scheme, ignoreHTTPSErrors: true });
  const page = await context.newPage();
  const errors = [];
  page.on('pageerror', (e) => errors.push(e.message));
  page.on('console', (m) => { if (m.type() === 'error') errors.push(m.text()); });
  if (signIn) {
    await page.goto(`${base}/account/login`);
    await page.locator('input[name="Email"]').fill(process.env.E2E_STUDENT_EMAIL);
    await page.locator('input[name="Password"]').fill(process.env.E2E_STUDENT_PASSWORD);
    await page.locator('form:has(input[name="Password"]) button[type="submit"]').first().click();
    await page.waitForLoadState('domcontentloaded');
  }
  await page.goto(`${base}${url}`);
  await page.evaluate(() => document.fonts.ready);
  if (url.startsWith('/?') && size === desktop) await page.waitForSelector('[data-desk-story].is-live');
  if (scroll) { await page.evaluate((vh) => window.scrollTo(0, Math.round(innerHeight * vh)), scroll); }
  await page.waitForTimeout(1200);
  if (size === phone && !(await page.evaluate(() => [...document.querySelectorAll("[data-action='theme']")].some((el) => el.getClientRects().length > 0)))) {
    await page.locator('[data-drawer-open]').first().click();
    await page.waitForTimeout(400);
  }
  const started = await pressAndFreeze(page);
  if (started.error) { console.log(`${name}: ${started.error}`); await context.close(); return; }
  for (let i = 0, t = 0; t <= END; i++, t += STEP) {
    await seek(page, t);
    await page.screenshot({ path: path.join(dir, `${String(i).padStart(2, '0')}.png`) });
  }
  await finish(page);
  const theme = await page.evaluate(() => document.documentElement.dataset.themeEffective);
  // Back again in real time, measured.
  const rt = await realTime(page);
  const overflow = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
  const cols = size === phone ? 6 : 4;
  ffmpeg('-i', path.join(dir, '%02d.png'), '-vf', `scale=${size === phone ? 220 : 480}:-1,tile=${cols}x${Math.ceil(11 / cols)}:padding=4:color=white`, '-frames:v', '1', path.join(out, `${name}.png`));
  console.log(`${name}: start +${started.startedAfter}ms, then ${theme}; back in real time ${JSON.stringify(rt)}; overflow ${overflow}; errors ${errors.length}${errors.length ? ': ' + errors.join(' | ') : ''}`);
  await context.close();
}

const browser = await chromium.launch({ channel: 'chrome' }).catch(() => chromium.launch());
const only = process.argv[2];
const runs = [];
for (const scheme of ['light', 'dark']) for (const size of [desktop, phone]) {
  for (const c of ['ar', 'en']) runs.push({ label: `home-top-${c}`, url: `/?culture=${c}`, size, scheme });
  runs.push({ label: 'home-midhero-ar', url: '/?culture=ar', size, scheme, scroll: 1.5 });
  runs.push({ label: 'login-ar', url: '/account/login', size, scheme });
  runs.push({ label: 'login-en', url: '/account/login?culture=en', size, scheme });
  if (process.env.E2E_STUDENT_EMAIL) runs.push({ label: 'student-dashboard-ar', url: '/student', size, scheme, signIn: true });
}
for (const r of runs) if (!only || `${r.label}-${r.size.name}`.includes(only)) await run(browser, r);
await browser.close();
