// Producer tool, not run in CI (and not a Playwright spec).
// One picture per phase of the home desk story (intro, zoom, cover at 25/50/75/100 percent and at 60 and 120 degrees, ink,
// doodles, pages rising, cards) at the owner's three screens, tiled into one sheet per run. Each frame is labelled with the page's real language
// (document lang), theme and size, so a file name is never trusted alone.
//   node tools/hero-phases-proof.mjs <outDir> [sizes] [runs]
//   sizes: "1366x768,1440x900,1920x1080" (default); runs: "ar-light,ar-dark,en-light" (default)
// BASE_URL defaults to https://localhost:7150. Needs ffmpeg on PATH. Output is git-ignored.
import { chromium } from '@playwright/test';
import { execFileSync } from 'node:child_process';
import { copyFileSync, mkdirSync, rmSync } from 'node:fs';
import path from 'node:path';

const base = process.env.BASE_URL ?? 'https://localhost:7150';
const out = path.resolve(process.argv[2] ?? 'hero-phases');
const sizes = (process.argv[3] ?? '1366x768,1440x900,1920x1080').split(',').map((s) => { const [width, height] = s.split('x').map(Number); return { width, height }; });
const runs = (process.argv[4] ?? 'ar-light,ar-dark,en-light').split(',').map((r) => { const [culture, theme] = r.split('-'); return { culture, theme }; });

// Timeline units (desk-logic.js). The cover turns over 2.3-4.3 (power2.inOut): 25/50/75/100 percent of that window.
// "end" is the end of the story including the tail.
// A phase given as { deg } is found by the cover's measured angle (the cast's 60-120 degree window), not by time.
// item: the fix-round item the frame shows; such frames are also saved as item<N>-<label>.png, with a zoomed crop of the
// detail (crop: a function of the page that returns the clip rect in CSS px) where the detail is small.
const phases = [
  ['intro', 0], ['zoom', 1.1], ['zoomed', 2.2],
  ['cover-25', 2.8, { item: 4, crop: 'freeEdge' }], ['cast-60deg', { deg: 60 }, { item: 1 }], ['cover-50', 3.3, { item: 1 }],
  ['cast-120deg', { deg: 120 }, { item: 1 }], ['cover-75', 3.8], ['cover-100', 4.3],
  ['ink', 5.5], ['doodles', 6.4], ['written', 7.2, { item: [2, 3], crop: ['corners', 'gutter'] }],
  ['rise-1', 7.9, { item: 5 }], ['rise-2', 8.4, { item: 5 }], ['rise-3', 8.9], ['rise-4', 9.4],
  ['cards', 10.6], ['end', 'end']
];
// Clip rects (CSS px) around the details, read from the live elements.
const crops = {
  freeEdge: () => { const r = document.querySelector('[data-cover]').getBoundingClientRect(); return [{ x: r.left - 30, y: r.top + r.height / 2 - 40, width: 60, height: 80 }]; },
  corners: () => { const r = document.querySelector('.book__face--back').getBoundingClientRect(); return [{ x: r.right - 50, y: r.top - 10, width: 60, height: 60 }, { x: r.right - 50, y: r.bottom - 50, width: 60, height: 60 }]; },
  gutter: () => { const r = document.querySelector('.pg').getBoundingClientRect(); return [{ x: r.right - 40, y: r.top + r.height / 2 - 40, width: 80, height: 80 }]; }
};

const ffmpeg = (...args) => execFileSync('ffmpeg', ['-loglevel', 'error', '-y', ...args]);

const settle = (page) => page.evaluate(async () => {
  const sig = () => [...document.querySelectorAll('[data-world], [data-cover], [data-intro], [data-paper], [data-book], #courses, #courses li, #courses .course-card, .leaf')]
    .map((e) => { const s = getComputedStyle(e); return s.transform + s.opacity; }).join('|');
  let last = sig(), still = 0;
  for (let i = 0; i < 50 && still < 3; i++) {
    await new Promise((r) => setTimeout(r, 100));
    const now = sig();
    still = now === last ? still + 1 : 0;
    last = now;
  }
});

mkdirSync(out, { recursive: true });
const browser = await chromium.launch({ channel: 'chrome' });
for (const size of sizes) for (const { culture, theme } of runs) {
  const name = `${culture}-${theme}-${size.width}x${size.height}`;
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
  await page.waitForLoadState('networkidle');
  const lang = await page.evaluate(() => `${document.documentElement.lang} ${document.documentElement.dir} ${document.documentElement.dataset.themeEffective}`);
  const yAt = (time) => page.evaluate((time) => {
    const story = document.querySelector('[data-desk-story]');
    const stage = story.querySelector('.desk-stage');
    const top = parseFloat(getComputedStyle(stage).top) || 0;
    const start = story.getBoundingClientRect().top + scrollY - top;
    const end = start + story.offsetHeight - stage.offsetHeight;
    const unit = (3.8 * innerHeight) / 11.15;
    return time === 'end' ? end : Math.min(end, Math.round(start + time * unit));
  }, time);
  const angle = () => page.evaluate(() => {
    const m = new DOMMatrix(getComputedStyle(document.querySelector('[data-cover]')).transform);
    return (Math.atan2(-m.m13, m.m11) * 180) / Math.PI;
  });
  for (const [i, [label, t, info = {}]] of phases.entries()) {
    let y;
    if (typeof t === 'object') {
      // Bisect the scroll between the cover's start and end for the wanted angle.
      let lo = await yAt(2.3), hi = await yAt(4.3);
      for (let k = 0; k < 9; k++) {
        y = Math.round((lo + hi) / 2);
        await page.evaluate((v) => window.scrollTo(0, v), y);
        await settle(page);
        if ((await angle()) < t.deg) lo = y; else hi = y;
      }
    } else {
      y = await yAt(t);
    }
    await page.evaluate((v) => window.scrollTo(0, v), y);
    await settle(page);
    const deg = (await angle()).toFixed(0);
    await page.evaluate((text) => {
      let tag = document.getElementById('proof-tag');
      if (!tag) {
        tag = document.createElement('div');
        tag.id = 'proof-tag';
        Object.assign(tag.style, { position: 'fixed', insetInlineStart: 'auto', left: '8px', bottom: '8px', zIndex: 99999, font: '14px/1.4 monospace', background: '#000', color: '#fff', padding: '2px 6px', pointerEvents: 'none', direction: 'ltr' });
        document.body.append(tag);
      }
      tag.textContent = text;
    }, `${String(i).padStart(2, '0')} ${label} | cover ${deg}deg | ${lang} | ${size.width}x${size.height}`);
    // Numbered (ffmpeg's glob input is not available on Windows); the phase name is in the frame's label.
    const frame = path.join(dir, `${String(i).padStart(2, '0')}.png`);
    await page.screenshot({ path: frame });
    if (info.item) {
      const items = [info.item].flat().join('-');
      copyFileSync(frame, path.join(dir, `item${items}-${label}.png`));
      for (const [c, name] of [info.crop ?? []].flat().entries()) {
        const rects = await page.evaluate(`(${crops[name]})().map((c) => ({ ...c, x: Math.max(0, Math.min(innerWidth - c.width, c.x)), y: Math.max(0, Math.min(innerHeight - c.height, c.y)) }))`);
        const parts = [];
        for (const [j, clip] of rects.entries()) {
          const part = path.join(dir, `crop-${name}-${j}.png`);
          await page.screenshot({ path: part, clip });
          parts.push(part);
        }
        const item = [info.item].flat()[c] ?? items;
        const zoom = path.join(dir, `item${item}-${label}-${name}-zoom.png`);
        const inputs = parts.flatMap((p) => ['-i', p]);
        const stack = parts.length > 1 ? `${parts.map((_, j) => `[${j}]`).join('')}hstack=inputs=${parts.length},` : '';
        ffmpeg(...inputs, '-filter_complex', `${stack}scale=iw*6:ih*6:flags=neighbor`, zoom);
        parts.forEach((p) => rmSync(p));
      }
    }
  }
  const overflow = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
  ffmpeg('-i', path.join(dir, '%02d.png'),'-vf', 'scale=640:-1,tile=6x3:padding=6:color=white', '-frames:v', '1', path.join(out, `${name}-phases.png`));
  console.log(`${name}: lang "${lang}", overflow ${overflow}, errors ${errors.length}${errors.length ? ': ' + errors.join(' | ') : ''}`);
  await context.close();
}
await browser.close();
