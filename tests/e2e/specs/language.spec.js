// Audit item 12: a bare URL is the Arabic page and English is ?culture=en. A first visit (no language cookie) is Arabic,
// the switch goes to ?culture=en and back to the bare address, and on a course page it lands on the other language's
// slug in one hop (the switch's own 302, no 301 after it).
import { test, expect } from '@playwright/test';
import { watchConsole, englishCookie } from '../helpers.js';

// No language cookie: the default state in playwright.config.js is English.
test.use({ storageState: { cookies: [], origins: [] } });

const pathOf = (href) => { const u = new URL(href, 'https://x'); return u.pathname + u.search; };

/** Clicks the visible language switch and returns the redirects before the page that answered 200. */
async function switchLanguage(page, name) {
  const [res] = await Promise.all([
    page.waitForResponse((r) => r.request().isNavigationRequest() && r.frame() === page.mainFrame() && r.status() === 200),
    page.getByRole('link', { name }).filter({ visible: true }).first().click(),
  ]);
  const hops = [];
  for (let r = res.request().redirectedFrom(); r; r = r.redirectedFrom()) hops.push(pathOf(r.url()));
  // The switch may navigate a moment after the click (the page turn covers the page first), so the click itself does not
  // wait for the new page: wait until it is the one shown.
  await page.waitForURL(res.url(), { waitUntil: 'domcontentloaded' });
  return hops;
}

test('a first visit is Arabic, the switch goes to ?culture=en and back to the bare address', async ({ page }) => {
  const watch = watchConsole(page);
  await page.goto('/');
  await expect(page.locator('html')).toHaveAttribute('lang', 'ar');
  await expect(page.locator('html')).toHaveAttribute('dir', 'rtl');

  const toEnglish = await switchLanguage(page, /English/);
  expect(toEnglish).toHaveLength(1);
  expect(toEnglish[0]).toMatch(/^\/culture\/setculture/);
  expect(pathOf(page.url())).toBe('/?culture=en');
  await expect(page.locator('html')).toHaveAttribute('lang', 'en');
  await expect(page.locator('html')).toHaveAttribute('dir', 'ltr');

  // The switch wrote the language cookie: the bare address now stays English.
  await page.goto('/');
  await expect(page.locator('html')).toHaveAttribute('lang', 'en');

  const toArabic = await switchLanguage(page, /العربية/);
  expect(toArabic).toHaveLength(1);
  expect(pathOf(page.url())).toBe('/');
  await expect(page.locator('html')).toHaveAttribute('lang', 'ar');
  watch.assertClean();
});

test('a bare address with the English cookie stays English', async ({ browser, baseURL }) => {
  const context = await browser.newContext({ baseURL, ignoreHTTPSErrors: true, storageState: { cookies: [englishCookie(baseURL)], origins: [] } });
  const page = await context.newPage();
  await page.goto('/');
  await expect(page.locator('html')).toHaveAttribute('lang', 'en');
  await expect(page.locator('html')).toHaveAttribute('dir', 'ltr');
  await context.close();
});

test('on a course page the switch lands on the other language slug in one hop', async ({ page }) => {
  const watch = watchConsole(page);
  await page.goto('/courses');
  // A course with an Arabic slug, so the two languages have different addresses.
  const arabicSlug = page.locator('a[href^="/courses/%d" i]').first();
  test.skip(await arabicSlug.count() === 0, 'No course with an Arabic slug on /courses in this database');
  await arabicSlug.click();
  await expect(page).toHaveURL(/\/courses\/%D[^?]+$/i);
  const arabic = pathOf(await page.locator('link[rel="alternate"][hreflang="ar"]').getAttribute('href'));
  const english = pathOf(await page.locator('link[rel="alternate"][hreflang="en"]').getAttribute('href'));
  expect(pathOf(page.url())).toBe(arabic);
  expect(english).toMatch(/^\/courses\/[a-z0-9-]+\?culture=en$/);

  const toEnglish = await switchLanguage(page, /English/);
  expect(pathOf(page.url())).toBe(english);
  expect(toEnglish).toHaveLength(1);
  expect(toEnglish[0]).toMatch(/^\/culture\/setculture/);
  await expect(page.locator('html')).toHaveAttribute('lang', 'en');

  const toArabic = await switchLanguage(page, /العربية/);
  expect(pathOf(page.url())).toBe(arabic);
  expect(toArabic).toHaveLength(1);
  await expect(page.locator('html')).toHaveAttribute('lang', 'ar');
  watch.assertClean();
});
