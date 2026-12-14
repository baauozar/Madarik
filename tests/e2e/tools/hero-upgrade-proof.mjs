// Producer tool, not run in CI (and not a Playwright spec).
// Frame strips of the home desk story at fixed timeline times, for a before/after comparison of the hand-off
//. Each frame is labelled with its time, language, theme and size.
//   node tools/hero-upgrade-proof.mjs <outDir> <label> [set] [sizes] [runs]
//   set: "deal" (7.0 to 10.6 in 0.25 steps, default), "write" (the intro exit, the ink and the doodles) or "trace"
//        (a wheel scroll through the story: frame times, scrub lag and the tail hand-off, written as <label>-trace.json)
//   sizes: "1440x900,1366x680" (default); runs: "ar-light,ar-dark,en-light,en-dark" (default)
// BASE_URL defaults to https://localhost:7150. Needs ffmpeg on PATH. Output is git-ignored.
import { chromium } from '@playwright/test';
import { execFileSync } from 'node:child_process';
import { mkdirSync, rmSync, writeFileSync } from 'node:fs';
import path from 'node:path';

const base = process.env.BASE_URL ?? 'https://localhost:7150';
const out = path.resolve(process.argv[2] ?? 'hero-upgrade');
const label = process.argv[3] ?? 'after';
const set = process.argv[4] ?? 'deal';
const sizes = (process.argv[5] ?? '1440x900,1366x680').split(',').map((s) => { const [width, height] = s.split('x').map(Number); return { width, height }; });
const runs = (process.argv[6] ?? 'ar-light,ar-dark,en-light,en-dark').split(',').map((r) => { const [culture, theme] = r.split('-'); return { culture, theme }; });

const times = {
  deal: [...Array.from({ length: 15 }, (_, i) => 7 + i * 0.25), 10.6],
  write: [0, 0.2, 0.4, 0.6, 0.8, 1, 4.3, 4.8, 5.4, 6, 6.4, 6.6, 6.8, 7, 7.2, 7.3]
}[set];

const ffmpeg = (...args) => execFileSync('ffmpeg', ['-loglevel', 'error', '-y', ...args]);

const settle = (page) => page.evaluate(async () => {
  const sig = () => [...document.querySelectorAll('[data-world], [data-cover], [data-intro], [data-paper], #courses, #courses li, #courses .course-card, .leaf, .leaf__shadow, #courses .section-head *, [data-doodle], [data-t0]')]
    .map((e) => { const s = getComputedStyle(e); return s.transform + s.opacity + s.strokeDashoffset; }).join('|');
  let last = sig(), still = 0;
  for (let i = 0; i < 60 && still < 3; i++) {
    await new Promise((r) => setTimeout(r, 100));
    const now = sig();
    still = now === last ? still + 1 : 0;
    last = now;
  }
});

const open = async (browser, size, culture, theme) => {
  const context = await browser.newContext({ viewport: size, colorScheme: theme, ignoreHTTPSErrors: true });
  const page = await context.newPage();
  const errors = [];
  page.on('pageerror', (e) => errors.push(e.message));
  page.on('console', (m) => { if (m.type() === 'error') errors.push(m.text()); });
  await page.goto(`${base}/?culture=${culture}`);
  await page.waitForSelector('[data-desk-story].is-live');
  await page.evaluate(() => document.fonts.ready);
  await page.waitForLoadState('networkidle');
  const yAt = (time) => page.evaluate((time) => {
    const story = document.querySelector('[data-desk-story]');
    const stage = story.querySelector('.desk-stage');
    const top = parseFloat(getComputedStyle(stage).top) || 0;
    const start = story.getBoundingClientRect().top + scrollY - top;
    const end = start + story.offsetHeight - stage.offsetHeight;
    return time === 'end' ? end : Math.min(end, Math.round(start + (time * 3.8 * innerHeight) / 11.15));
  }, time);
  return { context, page, errors, yAt };
};

async function strips(browser) {
  for (const size of sizes) for (const { culture, theme } of runs) {
    const name = `${label}-${set}-${culture}-${theme}-${size.width}x${size.height}`;
    const dir = path.join(out, name);
    rmSync(dir, { recursive: true, force: true });
    mkdirSync(dir, { recursive: true });
    const { context, page, errors, yAt } = await open(browser, size, culture, theme);
    const lang = await page.evaluate(() => `${document.documentElement.lang} ${document.documentElement.dir} ${document.documentElement.dataset.themeEffective}`);
    for (const [i, t] of times.entries()) {
      await page.evaluate((v) => window.scrollTo(0, v), await yAt(t));
      await settle(page);
      await page.evaluate((text) => {
        let tag = document.getElementById('proof-tag');
        if (!tag) {
          tag = document.createElement('div');
          tag.id = 'proof-tag';
          Object.assign(tag.style, { position: 'fixed', left: '8px', bottom: '8px', zIndex: 99999, font: '22px/1.4 monospace', background: '#000', color: '#fff', padding: '2px 8px', pointerEvents: 'none', direction: 'ltr' });
          document.body.append(tag);
        }
        tag.textContent = text;
      }, `${label} t=${t.toFixed(2)} | ${lang} | ${size.width}x${size.height}`);
      await page.screenshot({ path: path.join(dir, `${String(i).padStart(2, '0')}.png`) });
    }
    const overflow = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
    ffmpeg('-i', path.join(dir, '%02d.png'), '-vf', 'scale=640:-1,tile=4x4:padding=6:color=white', '-frames:v', '1', path.join(out, `${name}.png`));
    console.log(`${name}: lang "${lang}", overflow ${overflow}, errors ${errors.length}${errors.length ? ': ' + errors.join(' | ') : ''}`);
    await context.close();
  }
}

// A wheel scroll through the whole story at a steady pace (100px every 50ms, then a stop). Per animation frame: the frame's
// length, the scroll position, the Courses block's first card top and the timeline's lag behind the scroll (in timeline
// units, read from the first leaf's flight is not possible from outside, so the lag is measured as settle time after the stop).
async function trace(browser) {
  const report = {};
  for (const size of sizes) {
    const { context, page, errors, yAt } = await open(browser, size, 'ar', 'light');
    const client = await context.newCDPSession(page);
    const end = await yAt('end');
    await page.mouse.move(size.width / 2, size.height / 2);
    // WAIT_MS: start scrolling later, to tell the story's own long frames from the page's start-up tasks.
    await page.waitForTimeout(+(process.env.WAIT_MS ?? 0));
    await page.evaluate(() => {
      window.__frames = [];
      const card = document.querySelector('#courses .courses > li');
      const courses = document.querySelector('#courses');
      const world = document.querySelector('[data-world]');
      const paper = document.querySelector('[data-paper]');
      const cards = [...document.querySelectorAll('#courses .course-card')];
      let last = performance.now();
      const tick = (now) => {
        window.__frames.push({
          dt: +(now - last).toFixed(1), y: Math.round(scrollY),
          block: +courses.getBoundingClientRect().top.toFixed(1), card: +card.getBoundingClientRect().top.toFixed(1),
          layer: world.style.willChange !== '', paper: +getComputedStyle(paper).opacity > 0,
          // Where the story is (the timeline's own time is not reachable from outside): the paper layer and the cards' opacity.
          at: [paper, ...cards].map((e) => (+getComputedStyle(e).opacity).toFixed(2)).join(' ')
        });
        last = now;
        window.__raf = requestAnimationFrame(tick);
      };
      window.__raf = requestAnimationFrame(tick);
    });
    await client.send('Performance.enable');
    const before = await client.send('Performance.getMetrics');
    const started = Date.now();
    for (let y = 0; y < end + 600; y += 100) { await page.mouse.wheel(0, 100); await page.waitForTimeout(50); }
    const stopped = Date.now();
    await settle(page);
    const settled = Date.now();
    const after = await client.send('Performance.getMetrics');
    const frames = await page.evaluate(() => { cancelAnimationFrame(window.__raf); return window.__frames; });
    const metric = (m, n) => m.metrics.find((x) => x.name === n)?.value ?? 0;
    const dts = frames.slice(1).map((f) => f.dt).sort((a, b) => a - b);
    // The tail hand-off: the Courses block's top while the pin releases. A jump is a frame whose move is far from its neighbours'.
    const moves = frames.slice(1).map((f, i) => ({ y: f.y, dy: f.y - frames[i].y, dBlock: +(f.block - frames[i].block).toFixed(1) }));
    const release = moves.filter((m) => m.y > end - 500 && m.y < end + 300);
    report[`${size.width}x${size.height}`] = {
      frames: dts.length,
      scrollMs: stopped - started,
      settleAfterStopMs: settled - stopped,
      medianFrameMs: dts[Math.floor(dts.length / 2)],
      p95FrameMs: dts[Math.floor(dts.length * 0.95)],
      maxFrameMs: dts.at(-1),
      over25ms: dts.filter((d) => d > 25).length,
      over50ms: dts.filter((d) => d > 50).length,
      longFramesAtY: frames.filter((f) => f.dt > 33).map((f) => `${f.y}px:${f.dt}ms`),
      longFramesState: frames.filter((f) => f.dt > 60).map((f) => `${f.y}px:${f.dt}ms paper+cards ${f.at}`),
      // The frame in which desk.js dropped the world's layer (4.3: the photo re-rasters at its final scale), and the next one.
      layerDropFramesMs: frames.flatMap((f, i) => (i && frames[i - 1].layer && !f.layer ? [f.dt, frames[i + 1]?.dt] : [])),
      aroundLayerDrop: frames.flatMap((f, i) => (i && frames[i - 1].layer && !f.layer ? frames.slice(Math.max(0, i - 4), i + 6).map((x) => `${x.y}px:${x.dt}`) : [])),
      paperStartFramesMs: frames.flatMap((f, i) => (i && !frames[i - 1].paper && f.paper ? [f.dt, frames[i + 1]?.dt] : [])),
      scriptMs: Math.round((metric(after, 'ScriptDuration') - metric(before, 'ScriptDuration')) * 1000),
      layoutMs: Math.round((metric(after, 'LayoutDuration') - metric(before, 'LayoutDuration')) * 1000),
      recalcStyleMs: Math.round((metric(after, 'RecalcStyleDuration') - metric(before, 'RecalcStyleDuration')) * 1000),
      layouts: metric(after, 'LayoutCount') - metric(before, 'LayoutCount'),
      storyEndY: end,
      releaseMaxBlockStepPx: Math.max(...release.map((m) => Math.abs(m.dBlock))),
      releaseMaxScrollStepPx: Math.max(...release.map((m) => Math.abs(m.dy))),
      errors
    };
    console.log(`${label} trace ${size.width}x${size.height}:`, JSON.stringify(report[`${size.width}x${size.height}`]));
    await context.close();
  }
  writeFileSync(path.join(out, `${label}-trace.json`), JSON.stringify(report, null, 2));
}

mkdirSync(out, { recursive: true });
// HEADED=1 runs a visible Chrome (the machine's GPU; headless Chrome may raster in software).
const browser = await chromium.launch({ channel: 'chrome', headless: !process.env.HEADED });
if (set === 'trace') await trace(browser); else await strips(browser);
await browser.close();
