// The home desk story: the scrubbed timeline on a desktop pointer, and the static
// frame 0 with the Courses section in flow on phones, under reduced motion and without script.
import { test, expect, devices } from '@playwright/test';
import { watchConsole } from '../helpers.js';

const DESKTOP = { width: 1440, height: 900 };

// Scroll to a share of the viewport height (the plan's "vh" positions) and let the scrub catch up.
async function scrollToVh(page, vh) {
  await page.evaluate((y) => window.scrollTo(0, y), Math.round((vh * DESKTOP.height) / 100));
}
const storyEnd = (page) => page.evaluate(() => {
  const story = document.querySelector('[data-desk-story]');
  return story.offsetHeight - story.querySelector('.desk-stage').offsetHeight;
});
const opacities = (page, sel) => page.$$eval(sel, (els) => els.map((e) => +getComputedStyle(e).opacity));
const overflowX = (page) => page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);

test.describe('desktop pointer', () => {
  test.use({ viewport: DESKTOP });

  test('the story plays forward and back with the scroll, and the real cards land clickable', async ({ page }) => {
    const watch = watchConsole(page);
    const photos = [];
    page.on('request', (r) => { if (/\/img\/hero\/desk-/.test(r.url())) photos.push(r.url()); });
    await page.goto('/?culture=en');
    await expect(page.locator('[data-desk-story].is-live')).toBeVisible();

    // Frame 0: the title and both actions are there and usable.
    await expect(page.getByRole('heading', { level: 1 })).toBeVisible();
    await expect(page.locator('.intro__ctas a')).toHaveCount(2);
    expect(await opacities(page, '[data-intro]')).toEqual([1]);

    // 147vh: the cover is open (rotateY 178: the matrix's first cell is cos 178).
    await scrollToVh(page, 147);
    await page.waitForFunction(() => {
      const m = new DOMMatrix(getComputedStyle(document.querySelector('[data-cover]')).transform);
      return m.m11 < -0.99;
    });
    // 225vh: every pen stroke is drawn.
    await scrollToVh(page, 225);
    await page.waitForFunction(() => [...document.querySelectorAll('[data-t0]')].every((p) => Math.abs(parseFloat(getComputedStyle(p).strokeDashoffset)) < 0.001));
    // 320vh (9.4 units): the pages have risen off the notebook and it has become the site background; the cards are not there yet.
    await scrollToVh(page, 320);
    await page.waitForFunction(() => +getComputedStyle(document.querySelector('[data-paper]')).opacity > 0.95);
    expect(await page.locator('[data-desk-story].is-landed').count()).toBe(0);

    // The end: six real cards, visible, inside the window and the topmost thing at their centre.
    await page.evaluate((y) => window.scrollTo(0, y), await storyEnd(page));
    await expect(page.locator('[data-desk-story].is-landed')).toHaveCount(1);
    await page.waitForFunction(() => [...document.querySelectorAll('#courses .course-card')].every((c) => +getComputedStyle(c).opacity > 0.99));
    // The tail (the block scrolling up on a short stage) is the last thing the 1s scrub catches up.
    await page.waitForFunction(() => [...document.querySelectorAll('#courses .course-card')].every((c) => c.getBoundingClientRect().bottom <= innerHeight + 1));
    const hits = () => page.$$eval('#courses .course-card', (cards) => cards.map((c) => {
      const r = c.getBoundingClientRect();
      const top = document.elementFromPoint(r.left + r.width / 2, r.top + r.height / 2);
      return r.top >= 0 && r.bottom <= innerHeight + 1 && c.contains(top) ? 'ok' : `${Math.round(r.top)}-${Math.round(r.bottom)} ${top?.className}`;
    }));
    const count = (await hits()).length;
    expect(count).toBeGreaterThan(0);
    await expect.poll(hits).toEqual(Array(count).fill('ok'));
    expect(await overflowX(page)).toBeLessThanOrEqual(0);

    // A refresh (here a resize) renders the timeline at 0 and back: the landed state must survive it.
    const deskH = () => page.evaluate(() => document.querySelector('[data-desk-story]').style.getPropertyValue('--desk-h'));
    const before = await deskH();
    await page.setViewportSize({ width: DESKTOP.width, height: DESKTOP.height - 20 });
    await expect.poll(deskH).not.toBe(before); // the refresh has run (it re-measures the wrapper)
    await expect(page.locator('[data-desk-story].is-landed')).toHaveCount(1);
    await page.setViewportSize(DESKTOP);

    // Back up: reversible (the landed state goes, the leaves are back in flight).
    await scrollToVh(page, 286);
    await expect(page.locator('[data-desk-story].is-landed')).toHaveCount(0);

    // One desk photo for one theme.
    expect(new Set(photos.map((u) => u.split('?')[0])).size).toBe(1);
    watch.assertClean();
  });

  test('a keyboard focus on a course before the cards land jumps to the end of the story', async ({ page }) => {
    await page.goto('/?culture=en');
    await expect(page.locator('[data-desk-story].is-live')).toBeVisible();
    await page.locator('.intro__ctas a').last().focus();
    await page.keyboard.press('Tab');
    await expect(page.locator('[data-desk-story].is-landed')).toHaveCount(1);
    // The latest point of the story where the focused link is wholly in view: the end, or a little before it when the tail
    // would carry the heading up under the stage's top margin.
    const [y, end] = await Promise.all([page.evaluate(() => scrollY), storyEnd(page)]);
    expect(end - y).toBeGreaterThanOrEqual(-2);
    expect(end - y).toBeLessThanOrEqual(40);
    await expect(page.locator('#courses .link-arrow')).toBeInViewport({ ratio: 1 });
    // Shift+Tab back to the title's action: the story returns to its start.
    await page.keyboard.press('Shift+Tab');
    await expect.poll(() => page.evaluate(() => scrollY)).toBeLessThanOrEqual(1);
  });

  test('a keyboard focus on a faded title action jumps back to the start, where the action is visible', async ({ page }) => {
    await page.goto('/?culture=en');
    await expect(page.locator('[data-desk-story].is-live')).toBeVisible();
    // Mid-story: the cover is open and the title has faded.
    await scrollToVh(page, 147);
    await expect(page.locator('[data-desk-story].is-past-intro')).toHaveCount(1);
    // Tab in from the header (the last focusable thing before the story), as a keyboard user would.
    await page.evaluate(() => {
      const before = [...document.querySelectorAll('header a[href], header button')].filter((el) => el.offsetParent !== null);
      before.at(-1).focus();
    });
    await page.keyboard.press('Tab');
    const primary = page.locator('.intro__ctas a').first();
    await expect(primary).toBeFocused();
    await expect.poll(() => page.evaluate(() => scrollY)).toBeLessThanOrEqual(1);
    await expect(page.locator('[data-desk-story].is-past-intro')).toHaveCount(0);
    await expect.poll(async () => (await opacities(page, '[data-intro]'))[0]).toBeGreaterThan(0.99);
    await expect(primary).toBeInViewport();
  });

  test('a reload at the landed state shows the cards at once, without replaying the story', async ({ page }) => {
    await page.goto('/?culture=ar');
    await expect(page.locator('[data-desk-story].is-live')).toBeVisible();
    await page.evaluate((y) => window.scrollTo(0, y), (await storyEnd(page)) - 20);
    await expect(page.locator('[data-desk-story].is-landed')).toHaveCount(1);
    await page.reload();
    await expect(page.locator('[data-desk-story].is-landed')).toHaveCount(1);
    expect(Math.min(...await opacities(page, '#courses .course-card'))).toBeGreaterThan(0.99);
  });
});

test.describe('short laptop', () => {
  const LAPTOP = { width: 1366, height: 680 };
  test.use({ viewport: LAPTOP });

  test('frame 0 keeps the title and tagline above the notebook, and the first zoom still ends centred', async ({ page }) => {
    await page.goto('/?culture=ar');
    await expect(page.locator('[data-desk-story].is-live')).toBeVisible();
    await page.evaluate(() => document.fonts.ready);
    const rect = (sel) => page.locator(sel).evaluate((e) => { const r = e.getBoundingClientRect(); return { top: r.top, bottom: r.bottom, cy: r.top + r.height / 2 }; });
    const [tagline, book] = await Promise.all([rect('.intro__tagline'), rect('[data-book]')]);
    expect(tagline.bottom).toBeLessThanOrEqual(book.top);

    // The end of the first zoom (2.2 of the 11.15 units over 380vh): the notebook is centred in the stage again.
    await page.evaluate((y) => window.scrollTo(0, y), Math.round((2.2 / 11.15) * 3.8 * LAPTOP.height));
    await expect.poll(async () => {
      const [b, s] = await Promise.all([rect('[data-book]'), rect('.desk-stage')]);
      return Math.abs(b.cy - s.cy);
    }).toBeLessThanOrEqual(3);
  });

  // WCAG 2.4.7 / 2.4.11: the Courses block is taller than this stage (the tail scrolls it up), so a focus jump to the end
  // of the story left the heading's link above the window. Every focus inside lands where it is wholly visible.
  test('Tab into the Courses block keeps every focused thing inside the window', async ({ page }) => {
    await page.goto('/?culture=en');
    await expect(page.locator('[data-desk-story].is-live')).toBeVisible();
    const inView = () => page.evaluate(() => {
      const el = document.activeElement;
      const r = (el.closest('.course-card') ?? el).getBoundingClientRect();
      const head = document.querySelector('.site-head')?.getBoundingClientRect().bottom ?? 0;
      return r.top >= head - 1 && r.bottom <= innerHeight + 1 ? 'in' : `${el.textContent.trim().slice(0, 30)}: ${Math.round(r.top)}-${Math.round(r.bottom)}`;
    });
    await page.locator('.intro__ctas a').last().focus();
    await page.keyboard.press('Tab');
    await expect(page.locator('#courses .link-arrow')).toBeFocused();
    await expect(page.locator('[data-desk-story].is-landed')).toHaveCount(1);
    expect(await inView()).toBe('in');
    const cards = await page.locator('#courses .course-card').count();
    for (let i = 0; i < cards; i++) {
      await page.keyboard.press('Tab');
      await expect.poll(inView).toBe('in');
    }
    // And back up to the heading's link.
    for (let i = 0; i < cards; i++) await page.keyboard.press('Shift+Tab');
    await expect(page.locator('#courses .link-arrow')).toBeFocused();
    await expect.poll(inView).toBe('in');
  });
});

// Owner feedback 2026-12-13 at 1366x768: the tagline sat under the notebook in frame 0, and the page bottoms were cut while
// and after the cover opened.
test.describe('1366x768 laptop', () => {
  const SIZE = { width: 1366, height: 768 };
  test.use({ viewport: SIZE });
  const rect = (page, sel) => page.locator(sel).evaluate((e) => { const r = e.getBoundingClientRect(); return { top: r.top, bottom: r.bottom, left: r.left, right: r.right }; });
  // Scroll to a time of the story (timeline units, 380vh over 11.15) and wait until the scrub has caught up.
  async function toUnit(page, t) {
    await page.evaluate((time) => {
      const story = document.querySelector('[data-desk-story]');
      const stage = story.querySelector('.desk-stage');
      const start = story.getBoundingClientRect().top + scrollY - (parseFloat(getComputedStyle(stage).top) || 0);
      window.scrollTo(0, Math.round(start + (time * 3.8 * innerHeight) / 11.15));
    }, t);
    await page.waitForFunction(async () => {
      const sig = () => ['[data-world]', '[data-cover]', '#courses li:first-child', '#courses li:first-child .leaf__shadow']
        .map((s) => { const c = getComputedStyle(document.querySelector(s)); return c.transform + c.opacity; }).join();
      const a = sig();
      await new Promise((r) => setTimeout(r, 250));
      return a === sig();
    });
  }

  for (const culture of ['ar', 'en']) {
    test(`frame 0 (${culture}): the tagline is not covered by the notebook`, async ({ page }) => {
      await page.goto(`/?culture=${culture}`);
      await expect(page.locator('[data-desk-story].is-live')).toBeVisible();
      await page.evaluate(() => document.fonts.ready);
      const [tagline, book] = await Promise.all([rect(page, '.intro__tagline'), rect(page, '[data-book]')]);
      expect(tagline.bottom).toBeLessThanOrEqual(book.top - 8);
      // Nothing of the notebook is the topmost thing under the tagline's text.
      const top = await page.locator('.intro__tagline').evaluate((el) => {
        const r = el.getBoundingClientRect();
        return document.elementFromPoint(r.left + r.width / 2, r.top + r.height / 2) === el;
      });
      expect(top).toBe(true);
    });
  }

  test('the page bottoms stay inside the window while the cover opens and once it is open', async ({ page }) => {
    await page.goto('/?culture=ar');
    await expect(page.locator('[data-desk-story].is-live')).toBeVisible();
    const stage = await rect(page, '.desk-stage');
    for (const t of [2.8, 3.3, 3.8, 4.3, 7.2]) {
      await toUnit(page, t);
      for (const sel of ['[data-page]', '.book__face--back', '[data-cover]']) {
        const r = await rect(page, sel);
        expect(r.top, `${sel} top at ${t}`).toBeGreaterThanOrEqual(stage.top);
        expect(r.bottom, `${sel} bottom at ${t}`).toBeLessThanOrEqual(SIZE.height - 16);
      }
    }
    // Open: the photo still covers the stage's right edge (no band of background beside the spread).
    const world = await rect(page, '[data-world]');
    expect(world.right).toBeGreaterThanOrEqual(stage.right - 1);
  });

  test('dark: the open cover shows its own page, not the desk photo', async ({ page }) => {
    await page.emulateMedia({ colorScheme: 'dark' });
    await page.goto('/?culture=ar');
    await expect(page.locator('[data-desk-story].is-live')).toBeVisible();
    const bg = (sel) => page.locator(sel).evaluate((e) => getComputedStyle(e, '::before').backgroundImage);
    expect(await bg('.book__face--back')).toContain('page-r-dark');
    expect(await bg('.book__face:not(.book__face--back)')).toContain('desk-dark');
  });

  test('the pages rise off the open notebook before it gives way to the background', async ({ page }) => {
    await page.goto('/?culture=ar');
    await expect(page.locator('[data-desk-story].is-live')).toBeVisible();
    await toUnit(page, 7.45);
    // The first leaf is on the open right page, with its shadow, while the notebook is still there.
    const [leaf, back] = await Promise.all([rect(page, '#courses li:first-child .leaf'), rect(page, '.book__face--back')]);
    const centre = (r) => [(r.left + r.right) / 2, (r.top + r.bottom) / 2];
    const [lx, ly] = centre(leaf), [bx, by] = centre(back);
    expect(Math.abs(lx - bx)).toBeLessThan(60);
    expect(Math.abs(ly - by)).toBeLessThan(60);
    expect(+(await page.locator('#courses li:first-child .leaf__shadow').evaluate((e) => getComputedStyle(e).opacity))).toBeGreaterThan(0.5);
    expect(+(await page.locator('[data-paper]').evaluate((e) => getComputedStyle(e).opacity))).toBe(0);
  });

  test('the underline waits for the name, each card arrives on its own leaf and the heading by line', async ({ page }) => {
    await page.goto('/?culture=ar');
    await expect(page.locator('[data-desk-story].is-live')).toBeVisible();
    const offsets = (sel) => page.$$eval(sel, (els) => els.map((e) => Math.abs(parseFloat(getComputedStyle(e).strokeDashoffset))));
    // 6.4: the pen is still writing, the underline (the first doodle of the left page) is not drawn yet.
    await toUnit(page, 6.4);
    expect((await offsets('[data-page] [data-doodle]'))[0]).toBeGreaterThan(0.99);
    // 7.2: the name is written and everything on both pages is drawn, before the first leaf rises.
    await toUnit(page, 7.2);
    expect(Math.max(...await offsets('[data-doodle]'))).toBeLessThan(0.35);
    expect((await offsets('[data-page] [data-doodle]'))[0]).toBeLessThan(0.001);
    // 9.1: the first card is on its landed leaf while the last leaf is still flying with no card on it.
    await toUnit(page, 9.1);
    const cards = await opacities(page, '#courses .course-card');
    expect(cards[0]).toBeGreaterThan(0.6);
    expect(cards.at(-1)).toBe(0);
    // The heading is split into masked lines (never words or letters) and is still rising.
    expect(await page.locator('#courses-h .split-line').count()).toBeGreaterThan(0);
    expect(await page.locator('#courses-h .split-line').first().evaluate((e) => new DOMMatrix(getComputedStyle(e).transform).m42)).toBeGreaterThan(0);
  });
});

test('reduced motion: frame 0 and the courses in flow, no story', async ({ browser }) => {
  const context = await browser.newContext({ viewport: DESKTOP, reducedMotion: 'reduce', ignoreHTTPSErrors: true });
  const page = await context.newPage();
  const pages = [];
  page.on('request', (r) => { if (/\/img\/hero\/page-/.test(r.url())) pages.push(r.url()); });
  await page.goto('/?culture=en');
  await page.waitForLoadState('networkidle');
  expect(await page.locator('.is-live').count()).toBe(0);
  expect(Math.min(...await opacities(page, '#courses .course-card'))).toBe(1);
  expect(pages).toEqual([]);
  await context.close();
});

test('phone: frame 0, no story, the inner pages are never requested, one crop of the photo', async ({ browser }) => {
  const context = await browser.newContext({ ...devices['Pixel 7'], colorScheme: 'dark', ignoreHTTPSErrors: true });
  const page = await context.newPage();
  const pages = [], photos = [];
  page.on('request', (r) => {
    if (/\/img\/hero\/page-/.test(r.url())) pages.push(r.url());
    if (/\/img\/hero\/desk-/.test(r.url())) photos.push(new URL(r.url()).pathname);
  });
  await page.goto('/?culture=ar');
  await page.waitForLoadState('networkidle');
  expect(await page.locator('.is-live').count()).toBe(0);
  await expect(page.getByRole('heading', { level: 1 })).toBeVisible();
  expect(pages).toEqual([]);
  // A portrait phone loads only its theme's crop, drawn where the full photo's middle would be.
  expect([...new Set(photos)]).toEqual(['/img/hero/desk-dark-phone.webp']);
  const placed = await page.locator('.world__img--system').evaluate((img) => {
    const world = img.closest('[data-world]').getBoundingClientRect();
    const r = img.getBoundingClientRect();
    const drawnW = r.height * (img.naturalWidth / img.naturalHeight);
    const left = r.left + (r.width - drawnW) * 0.49;
    return { left: (left - world.left) / world.width, width: drawnW / world.width };
  });
  expect(Math.abs(placed.left - 0.245)).toBeLessThan(0.002);
  expect(Math.abs(placed.width - 0.5)).toBeLessThan(0.002);
  expect(await overflowX(page)).toBeLessThanOrEqual(0);
  await context.close();
});

test('no script: the courses are complete and visible', async ({ browser }) => {
  const context = await browser.newContext({ viewport: DESKTOP, javaScriptEnabled: false, ignoreHTTPSErrors: true });
  const page = await context.newPage();
  await page.goto('/?culture=en');
  expect(await page.locator('#courses .course-card').count()).toBeGreaterThan(0);
  expect(Math.min(...await opacities(page, '#courses .course-card'))).toBe(1);
  await context.close();
});
