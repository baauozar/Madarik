// The page turn of the public theme and language switches: the theme
// flips under the sheet and the layer is gone with focus back on the toggle; a language switch lands on the other
// language's address with the cover removed, anonymous (GET link) and signed in (POST form); reduced motion never fetches
// the chunk; without WebGL the circle reveal runs instead; back after a switch is never covered and shows the language it left; a failed navigation in
// a hidden tab uncovers and unlocks once the tab is shown; boot.js covers a new page only for a fresh flag in its own
// language with a short word; and no page loads the chunk by itself. Chromium only (the chunk's WebGL and the trace tooling are checked there).
import { test, expect } from '@playwright/test';
import { watchConsole, env, AUTH } from '../helpers.js';

const CHUNK = /\/js\/page-turn-[^/]*\.js/;
const themeToggle = (page) => page.locator("header [data-action='theme']").filter({ visible: true }).first();
const langSwitch = (page) => page.locator("header [data-action='lang']").filter({ visible: true }).first();

/** Hovers a switch so its chunk loads (as a visitor's pointer does) and waits for it. */
async function preload(page, control) {
  const loaded = page.waitForResponse((r) => CHUNK.test(r.url()));
  await control.hover();
  await loaded;
}

/** Counts every page-turn layer that was ever added, and notes a circle reveal, so a test can tell which one ran. */
const countLayers = (page) => page.evaluate(() => {
  window.__turnLayers = 0;
  window.__circle = false;
  new MutationObserver((list) => list.forEach((m) => m.addedNodes.forEach((n) => { if (n.classList?.contains('turn')) window.__turnLayers += 1; })))
    .observe(document.body, { childList: true });
  new MutationObserver(() => { if (document.documentElement.classList.contains('theme-reveal')) window.__circle = true; })
    .observe(document.documentElement, { attributes: true, attributeFilter: ['class'] });
});

test.describe('page turn', () => {
  test.use({ storageState: { cookies: [], origins: [] } }); // anonymous, Arabic by default

  test('the theme turns over under the sheet, the layer goes and focus is back on the toggle', async ({ page }) => {
    const watch = watchConsole(page);
    await page.emulateMedia({ colorScheme: 'light' });
    await page.goto('/courses');
    await expect(page.locator('html')).toHaveAttribute('data-theme-effective', 'light');
    const toggle = themeToggle(page);
    await preload(page, toggle);
    await countLayers(page);
    const started = Date.now();
    await toggle.click();
    await expect(page.locator('.turn')).toHaveCount(1);
    await expect(page.locator('html')).toHaveAttribute('data-theme-effective', 'dark');
    await expect(page.locator('.turn')).toHaveCount(0, { timeout: 3500 });
    expect(Date.now() - started).toBeLessThan(3500);
    expect(await page.evaluate(() => [window.__turnLayers, window.__circle])).toEqual([1, false]);
    expect(await toggle.evaluate((el) => el === document.activeElement)).toBe(true);
    await expect(toggle).not.toHaveAttribute('aria-disabled', /./);
    watch.assertClean();
  });

  test('an anonymous Arabic page switches to ?culture=en, English and uncovered', async ({ page }) => {
    const watch = watchConsole(page);
    // No HTTP cache, so Back really asks the server again (as in CI, where Chromium keeps no copy of a page served with an
    // untrusted certificate): the page left behind must name its language, the English cookie must not decide it.
    const cdp = await page.context().newCDPSession(page);
    await cdp.send('Network.enable');
    await cdp.send('Network.setCacheDisabled', { cacheDisabled: true });
    await page.goto('/courses');
    await expect(page.locator('html')).toHaveAttribute('lang', 'ar');
    const link = langSwitch(page);
    await preload(page, link);
    await countLayers(page);
    await link.click();
    await expect(page.locator('.turn')).toHaveCount(1); // the old page is covered before it leaves
    await page.waitForURL(/[?&]culture=en/);
    await expect(page.locator('html')).toHaveAttribute('lang', 'en');
    await expect(page.locator('html')).not.toHaveClass(/turn-cover/, { timeout: 3500 });
    await expect(page.locator('.turn')).toHaveCount(0, { timeout: 3500 });
    expect(await page.evaluate(() => sessionStorage.getItem('madarik:turn'))).toBeNull();
    // Back: the Arabic page again, never covered.
    await page.goBack();
    await expect(page).toHaveURL(/\/courses\?culture=ar$/);
    await expect(page.locator('html')).toHaveAttribute('lang', 'ar');
    await expect(page.locator('html')).not.toHaveClass(/turn-cover/);
    await expect(page.locator('.turn')).toHaveCount(0, { timeout: 4500 });
    watch.assertClean();
  });

  test('reduced motion switches at once and never fetches the chunk', async ({ page }) => {
    const chunkRequests = [];
    page.on('request', (r) => { if (CHUNK.test(r.url())) chunkRequests.push(r.url()); });
    await page.emulateMedia({ reducedMotion: 'reduce', colorScheme: 'light' });
    await page.goto('/courses');
    const toggle = themeToggle(page);
    await toggle.hover();
    await toggle.click();
    await expect(page.locator('html')).toHaveAttribute('data-theme-effective', 'dark');
    await langSwitch(page).click();
    await page.waitForURL(/[?&]culture=en/);
    await expect(page.locator('html')).toHaveAttribute('lang', 'en');
    expect(chunkRequests).toEqual([]);
  });

  test('a language switch whose navigation fails while the tab is hidden uncovers once the tab is shown', async ({ page }) => {
    // The switch's request is answered with 204 No Content: the browser drops the navigation and the old page stays with
    // its cover, as after a stalled or failed request. (A request held open forever also holds every Playwright and
    // DevTools call on the page, so it cannot be driven.) The 4s give-up then comes while the tab is hidden.
    await page.route(/\/culture\/setculture/, (route) => route.fulfill({ status: 204 }));
    await page.goto('/courses');
    const link = langSwitch(page);
    await preload(page, link);
    const answered = page.waitForResponse(/\/culture\/setculture/);
    await link.click();
    await answered; // go() ran and the navigation was dropped
    await expect(page.locator('.turn')).toHaveCount(1);
    const setHidden = (hidden) => page.evaluate((h) => {
      Object.defineProperty(document, 'hidden', { configurable: true, get: () => h });
      Object.defineProperty(document, 'visibilityState', { configurable: true, get: () => (h ? 'hidden' : 'visible') });
      document.dispatchEvent(new Event('visibilitychange'));
    }, hidden);
    await setHidden(true);
    await page.waitForTimeout(4500); // past the 4s give-up, which must wait for the tab to be shown
    await expect(page.locator('.turn')).toHaveCount(1);
    await expect(link).toHaveAttribute('aria-disabled', 'true');
    await setHidden(false);
    await expect(page.locator('.turn')).toHaveCount(0, { timeout: 2000 });
    await expect(link).not.toHaveAttribute('aria-disabled', /./);
    await expect(themeToggle(page)).not.toHaveAttribute('aria-disabled', /./);
    // Still the Arabic page; the press named its language in the address so Back never shows it in English.
    await expect(page).toHaveURL(/\/courses\?culture=ar$/);
  });

  test('a new page is covered only by a fresh flag for its own language with a short word', async ({ context }) => {
    const cases = [
      ['a fresh flag (control)', { to: 'en', word: 'Madarik', age: 0 }, true],
      ['a flag older than 8s', { to: 'en', word: 'Madarik', age: 9000 }, false],
      ['a flag for the other language', { to: 'ar', word: 'Madarik', age: 0 }, false],
      ['an over-long word', { to: 'en', word: 'x'.repeat(41), age: 0 }, false],
    ];
    for (const [label, flag, covered] of cases) {
      const page = await context.newPage();
      await page.addInitScript(({ to, word, age }) => {
        sessionStorage.setItem('madarik:turn', JSON.stringify({ to, word, at: Date.now() - age, w: 4, kb: false }));
        window.__covered = false;
        new MutationObserver(() => { if (document.documentElement?.classList.contains('turn-cover')) window.__covered = true; })
          .observe(document, { subtree: true, attributes: true, attributeFilter: ['class'] });
      }, flag);
      await page.goto('/courses?culture=en');
      await expect(page.locator('html')).toHaveAttribute('lang', 'en');
      expect(await page.evaluate(() => window.__covered), label).toBe(covered);
      await expect(page.locator('html'), label).not.toHaveClass(/turn-cover/, { timeout: 3500 });
      expect(await page.evaluate(() => sessionStorage.getItem('madarik:turn')), `${label}: the flag is read once`).toBeNull();
      await page.close();
    }
  });

  test('a page load never requests the chunk', async ({ page }) => {
    const chunkRequests = [];
    page.on('request', (r) => { if (CHUNK.test(r.url())) chunkRequests.push(r.url()); });
    for (const url of ['/', '/courses', '/?culture=en']) {
      await page.goto(url);
      await page.waitForLoadState('load');
    }
    expect(chunkRequests).toEqual([]);
  });
});

test.describe('page turn without WebGL', () => {
  // Its own browser: launch options cannot change inside a file that shares its worker with the other tests.
  test('the theme switch falls back to the circle reveal and leaves no cover', async ({ playwright, baseURL }) => {
    const browser = await playwright.chromium.launch({ args: ['--disable-3d-apis'] });
    try {
      const context = await browser.newContext({ baseURL, ignoreHTTPSErrors: true, locale: 'en-US', colorScheme: 'light' });
      const page = await context.newPage();
      const watch = watchConsole(page);
      await page.goto('/courses?culture=ar');
      await expect(page.locator('html')).toHaveAttribute('lang', 'ar');
      const toggle = themeToggle(page);
      await preload(page, toggle);
      await countLayers(page);
      await toggle.click();
      await expect(page.locator('html')).toHaveAttribute('data-theme-effective', 'dark');
      await expect(page.locator('html')).not.toHaveClass(/theme-reveal/, { timeout: 3000 });
      expect(await page.evaluate(() => [window.__turnLayers, window.__circle])).toEqual([0, true]);
      await langSwitch(page).click();
      await page.waitForURL(/[?&]culture=en/);
      await expect(page.locator('html')).toHaveAttribute('lang', 'en');
      await expect(page.locator('html')).not.toHaveClass(/turn-cover/);
      watch.assertClean();
    } finally {
      await browser.close();
    }
  });
});

test.describe('page turn signed in', () => {
  test.skip(!env.studentEmail, 'E2E_STUDENT_EMAIL/PASSWORD not set');
  test.use({ storageState: AUTH.student });

  test('the signed-in language form posts and lands on the English page, uncovered', async ({ page }) => {
    const watch = watchConsole(page);
    await page.goto('/courses?culture=ar');
    await expect(page.locator('html')).toHaveAttribute('lang', 'ar');
    const button = langSwitch(page);
    await expect(button).toHaveJSProperty('tagName', 'BUTTON');
    await preload(page, button);
    const posted = page.waitForRequest((r) => r.method() === 'POST' && r.url().includes('/culture/setculture'));
    await button.click();
    await posted;
    await page.waitForURL(/[?&]culture=en/);
    await expect(page.locator('html')).toHaveAttribute('lang', 'en');
    await expect(page.locator('html')).not.toHaveClass(/turn-cover/, { timeout: 3500 });
    await expect(page.locator('.turn')).toHaveCount(0, { timeout: 3500 });
    watch.assertClean();
  });
});
