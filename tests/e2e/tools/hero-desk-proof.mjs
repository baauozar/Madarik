// Producer tool, not run in CI (and not a Playwright spec).
// Proof for the home desk story (not a test): screenshots at the plan's 12 scroll positions and scroll videos with frame
// strips, in real Chrome. Output: artifacts/screenshots/motion/ (git-ignored). Needs a running site and ffmpeg on PATH.
//   node tools/hero-desk-proof.mjs            (from tests/e2e; BASE_URL defaults to https://localhost:7150)
import { chromium, devices } from '@playwright/test';
import { execFileSync } from 'node:child_process';
import { mkdirSync, readdirSync, renameSync, rmSync } from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const base = process.env.BASE_URL ?? 'https://localhost:7150';
const out = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '../../../artifacts/screenshots/motion');
const positions = [0, 34, 75, 110, 147, 190, 225, 270, 286, 320, 356, 380];
const sizes = [{ width: 1440, height: 900 }, { width: 1366, height: 680 }];
const only = process.argv[2]; // "shots", "reduced" or "video" to run one part

const ffmpeg = (...args) => execFileSync('ffmpeg', ['-loglevel', 'error', '-y', ...args]);

// Waits until the scrubbed timeline has caught up: the transforms and opacities in the story stop changing.
const settle = (page) => page.evaluate(async () => {
  const sig = () => [...document.querySelectorAll('[data-world], [data-cover], [data-intro], [data-paper], #courses, #courses li, #courses .course-card')]
    .map((e) => { const s = getComputedStyle(e); return s.transform + s.opacity; }).join('|');
  let last = sig(), still = 0;
  for (let i = 0; i < 40 && still < 3; i++) {
    await new Promise((r) => setTimeout(r, 100));
    const now = sig();
    still = now === last ? still + 1 : 0;
    last = now;
  }
});

async function shots(browser) {
  for (const size of sizes) for (const theme of ['light', 'dark']) for (const culture of ['ar', 'en']) {
    const name = `hero-desk-${culture}-${theme}-${size.width}x${size.height}`;
    const dir = path.join(out, name);
    rmSync(dir, { recursive: true, force: true });
    mkdirSync(dir, { recursive: true });
    const context = await browser.newContext({ viewport: size, colorScheme: theme, ignoreHTTPSErrors: true });
    const page = await context.newPage();
    const errors = [];
    page.on('pageerror', (e) => errors.push(e.message));
    page.on('console', (m) => { if (m.type() === 'error') errors.push(m.text()); });
    await page.goto(`${base}/?culture=${culture}`);
    await page.waitForSelector('[data-desk-story].is-live');
    await page.evaluate(() => document.fonts.ready);
    for (const [i, vh] of positions.entries()) {
      await page.evaluate((y) => window.scrollTo(0, y), Math.round((vh * size.height) / 100));
      await settle(page);
      await page.screenshot({ path: path.join(dir, `${String(i).padStart(2, '0')}.png`) });
    }
    // The end of the story with the tail (taller than 380vh on a short screen).
    const end = await page.evaluate(() => { const s = document.querySelector('[data-desk-story]'); return s.offsetHeight - s.querySelector('.desk-stage').offsetHeight; });
    await page.evaluate((y) => window.scrollTo(0, y), end);
    await settle(page);
    await page.screenshot({ path: path.join(dir, '12.png') });
    const overflow = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
    ffmpeg('-i', path.join(dir, '%02d.png'), '-vf', 'scale=480:-1,tile=4x4:padding=4:color=white', '-frames:v', '1', path.join(out, `${name}-positions.png`));
    console.log(`${name}: end ${end}px, overflow ${overflow}, errors ${errors.length}${errors.length ? ': ' + errors.join(' | ') : ''}`);
    await context.close();
  }
}

// Reduced motion: no story, frame 0 and the page in flow. Viewport-sized steps from the top, tiled into one sheet per size
// and language.
async function reducedSheets(browser) {
  for (const size of sizes) for (const culture of ['ar', 'en']) {
    const name = `hero-desk-reduced-${culture}-${size.width}x${size.height}`;
    const dir = path.join(out, name);
    rmSync(dir, { recursive: true, force: true });
    mkdirSync(dir, { recursive: true });
    const context = await browser.newContext({ viewport: size, reducedMotion: 'reduce', ignoreHTTPSErrors: true });
    const page = await context.newPage();
    await page.goto(`${base}/?culture=${culture}`);
    await page.waitForLoadState('networkidle');
    await page.evaluate(() => document.fonts.ready);
    const live = await page.locator('.is-live').count();
    for (let i = 0; i < 4; i++) {
      await page.evaluate((y) => window.scrollTo(0, y), i * size.height);
      await page.waitForTimeout(200);
      await page.screenshot({ path: path.join(dir, `${String(i).padStart(2, '0')}.png`) });
    }
    ffmpeg('-i', path.join(dir, '%02d.png'), '-vf', 'scale=480:-1,tile=4x1:padding=4:color=white', '-frames:v', '1', path.join(out, `${name}.png`));
    console.log(`${name}: live ${live}`);
    await context.close();
  }
}

// A slow wheel scroll through the story (and a hover over the cards at the end), recorded, then tiled into a frame strip.
async function video(browser, label, contextOptions, scroll) {
  const tmp = path.join(out, `.video-${label}`);
  rmSync(tmp, { recursive: true, force: true });
  const context = await browser.newContext({ ...contextOptions, ignoreHTTPSErrors: true, recordVideo: { dir: tmp, size: contextOptions.viewport } });
  const page = await context.newPage();
  await page.goto(`${base}/?culture=${label.startsWith('en-') ? 'en' : 'ar'}`);
  await page.waitForLoadState('networkidle');
  await page.waitForTimeout(600);
  await scroll(page);
  await context.close();
  const file = readdirSync(tmp).find((f) => f.endsWith('.webm'));
  const target = path.join(out, `hero-desk-${label}.webm`);
  renameSync(path.join(tmp, file), target);
  rmSync(tmp, { recursive: true, force: true });
  ffmpeg('-i', target, '-vf', 'fps=4,scale=360:-1,tile=8x8:padding=4:color=white', '-frames:v', '1', path.join(out, `hero-desk-${label}-strip.png`));
  console.log(`video ${label}: ${target}`);
}

const desktopScroll = async (page) => {
  const end = await page.evaluate(() => { const s = document.querySelector('[data-desk-story]'); return s.offsetHeight - s.querySelector('.desk-stage').offsetHeight; });
  await page.mouse.move(700, 450);
  for (let y = 0; y < end + 200; y += 50) { await page.mouse.wheel(0, 50); await page.waitForTimeout(60); }
  await page.waitForTimeout(1500);
  for (const card of await page.$$('#courses .course-card')) { await card.hover(); await page.waitForTimeout(250); }
};
const phoneScroll = async (page) => {
  for (let i = 0; i < 40; i++) { await page.evaluate(() => window.scrollBy(0, 60)); await page.waitForTimeout(80); }
  await page.waitForTimeout(800);
};

mkdirSync(out, { recursive: true });
const browser = await chromium.launch({ channel: 'chrome' });
if (!only || only === 'shots') await shots(browser);
if (!only || only === 'reduced') await reducedSheets(browser);
if (!only || only === 'video') {
  await video(browser, 'ar-light-desktop', { viewport: { width: 1440, height: 900 }, colorScheme: 'light' }, desktopScroll);
  await video(browser, 'en-dark-laptop', { viewport: { width: 1366, height: 680 }, colorScheme: 'dark' }, desktopScroll);
  await video(browser, 'ar-light-phone', { ...devices['Pixel 7'], viewport: { width: 390, height: 844 }, colorScheme: 'light' }, phoneScroll);
}
await browser.close();
