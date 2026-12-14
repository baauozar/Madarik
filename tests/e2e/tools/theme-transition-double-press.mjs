// Producer tool, not run in CI. Two proofs for the theme switch, on the home page (ar, 1440x900):
//  1. warm-up: after hover on the toggle, how long until the reveal's first frame (the earlier run without it: +314ms);
//  2. a second press about 200ms into the first reveal: records a video and tiles its frames into a strip.
//   node tools/theme-transition-double-press.mjs   (from tests/e2e; BASE_URL)
import { chromium } from '@playwright/test';
import { execFileSync } from 'node:child_process';
import { mkdirSync, rmSync, readdirSync, renameSync } from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const base = process.env.BASE_URL ?? 'https://localhost:7150';
const out = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '../../../artifacts/screenshots/motion/theme-transition');
const work = path.join(out, 'double-press-ar-1440');
rmSync(work, { recursive: true, force: true });
mkdirSync(work, { recursive: true });
const browser = await chromium.launch({ channel: 'chrome' }).catch(() => chromium.launch());

const startAfter = (page) => page.evaluate(() => new Promise((resolve) => {
  const btn = [...document.querySelectorAll("[data-action='theme']")].find((el) => el.getClientRects().length > 0);
  const before = new Set(document.getAnimations());
  const t0 = performance.now();
  btn.click();
  const poll = () => {
    const fresh = document.getAnimations().filter((a) => !before.has(a));
    if (fresh.some((a) => a.effect?.getKeyframes().some((k) => '--theme-reveal' in k))) resolve(Math.round(performance.now() - t0));
    else if (performance.now() - t0 > 3000) resolve(-1);
    else requestAnimationFrame(poll);
  };
  requestAnimationFrame(poll);
}));

// 1. warm-up, three fresh loads with hover first, three without.
for (const hover of [true, false]) {
  const times = [];
  for (let i = 0; i < 3; i++) {
    const ctx = await browser.newContext({ viewport: { width: 1440, height: 900 }, colorScheme: 'dark', ignoreHTTPSErrors: true });
    const page = await ctx.newPage();
    await page.goto(`${base}/?culture=ar`);
    await page.evaluate(() => document.fonts.ready);
    await page.waitForSelector('[data-desk-story].is-live');
    await page.waitForTimeout(1200);
    if (hover) { await page.locator("[data-action='theme']:visible").first().hover(); await page.waitForTimeout(600); }
    times.push(await startAfter(page));
    await ctx.close();
  }
  console.log(`${hover ? 'with hover warm-up' : 'no hover'}: first-frame start ms ${times.join(', ')}`);
}

// 2. press, press again at ~200ms, on video.
const ctx = await browser.newContext({ viewport: { width: 1440, height: 900 }, colorScheme: 'dark', ignoreHTTPSErrors: true, recordVideo: { dir: work, size: { width: 1440, height: 900 } } });
const page = await ctx.newPage();
await page.goto(`${base}/?culture=ar`);
await page.evaluate(() => document.fonts.ready);
await page.waitForSelector('[data-desk-story].is-live');
await page.waitForTimeout(1500);
await page.locator("[data-action='theme']:visible").first().hover();
await page.waitForTimeout(600);
const log = await page.evaluate(() => new Promise((resolve) => {
  const btn = [...document.querySelectorAll("[data-action='theme']")].find((el) => el.getClientRects().length > 0);
  const t0 = performance.now(); const ev = [];
  btn.click(); ev.push(['press1', 0]);
  setTimeout(() => { btn.click(); ev.push(['press2', Math.round(performance.now() - t0)]); }, 200);
  setTimeout(() => resolve({ ev, theme: document.documentElement.dataset.themeEffective, cls: document.documentElement.className }), 2200);
}));
console.log('double press:', JSON.stringify(log));
await page.waitForTimeout(500);
await ctx.close();
const webm = readdirSync(work).find((f) => f.endsWith('.webm'));
renameSync(path.join(work, webm), path.join(work, 'run.webm'));
execFileSync('ffmpeg', ['-loglevel', 'error', '-y', '-i', path.join(work, 'run.webm'), '-vf', 'fps=12.5,scale=360:-1', path.join(work, 'f%03d.png')]);
const frames = readdirSync(work).filter((f) => f.startsWith('f')).length;
console.log('frames', frames);
await browser.close();
