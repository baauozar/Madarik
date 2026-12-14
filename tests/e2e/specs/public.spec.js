// Public pages: they work (200), have at least one h1, and have no JS errors or CSP violations.
import { test, expect } from '@playwright/test';
import { watchConsole } from '../helpers.js';

const pages = ['/', '/courses', '/instructors', '/blog', '/about-us', '/contact', '/privacy', '/terms', '/verify', '/thank-you'];

for (const path of pages) {
  test(`public page ${path} renders cleanly`, async ({ page }) => {
    const watch = watchConsole(page);
    const res = await page.goto(path);
    expect(res?.status(), `${path} status`).toBe(200);
    await expect(page.locator('h1').first()).toBeVisible();
    // Motion safety valve: the heading becomes visible within 3 seconds even if the script breaks (a polling wait, not a fixed timeout)
    await expect(page.locator('h1').first()).toHaveCSS('opacity', '1', { timeout: 3_000 });
    watch.assertClean();
  });
}

test('course details: structured data, OG image and a working CTA', async ({ page }) => {
  const watch = watchConsole(page);
  await page.goto('/courses');
  const firstCourse = page.locator('a[href^="/courses/"]:not([href*="live-search"])').first();
  await expect(firstCourse).toBeVisible();
  await firstCourse.click();
  await expect(page).toHaveURL(/\/courses\/[^/]+$/);

  const ld = await page.locator('script[type="application/ld+json"]').allTextContents();
  const types = ld.flatMap((t) => { const j = JSON.parse(t); return [].concat(j).map((x) => x['@type']); });
  expect(types).toContain('Course');

  const og = await page.locator('meta[property="og:image"]').getAttribute('content');
  expect(og).toMatch(/^https?:\/\/.+\.(png|jpe?g|webp)(\?.*)?$/i);   // sharing platforms do not render SVG

  // Anonymous visitor: the enrol button sends them to sign in or register, not straight to payment
  const cta = page.locator('a[href*="/account/"], a[href^="/checkout/"]').first();
  await expect(cta).toBeVisible();
  watch.assertClean();
});

test('certificate verification: unknown code keeps the friendly page but answers 404', async ({ page }) => {
  const res = await page.goto('/verify/NOT-A-REAL-CODE');
  expect(res?.status()).toBe(404);
  await expect(page.locator('h1').first()).toBeVisible();
});

test('robots.txt and sitemap.xml are served', async ({ request }) => {
  expect((await request.get('/robots.txt')).status()).toBe(200);
  const sitemap = await request.get('/sitemap.xml');
  expect(sitemap.status()).toBe(200);
  const xml = await sitemap.text();
  expect(xml).toContain('<urlset');
  // every page in both languages, with its alternate links: Arabic is the bare address, English carries ?culture=en
  expect(xml).toMatch(/\/courses<\/loc>/);
  expect(xml).toContain('/courses?culture=en</loc>');
  expect(xml).toMatch(/<xhtml:link rel="alternate" hreflang="x-default" href="[^"]+\/courses" \/>/);
});

// canonical and hreflang: compare only the path and the query (the origin App:PublicBaseUrl may differ from BASE_URL).
const pathOf = (href) => { const u = new URL(href); return u.pathname + u.search; };
const seoLinks = async (page) => ({
  canonical: pathOf(await page.locator('link[rel="canonical"]').getAttribute('href')),
  en: pathOf(await page.locator('link[rel="alternate"][hreflang="en"]').getAttribute('href')),
  ar: pathOf(await page.locator('link[rel="alternate"][hreflang="ar"]').getAttribute('href')),
  xDefault: pathOf(await page.locator('link[rel="alternate"][hreflang="x-default"]').getAttribute('href')),
  ogUrl: pathOf(await page.locator('meta[property="og:url"]').getAttribute('content')),
});

test('English page: self-canonical with ?culture=en, hreflang pair matches', async ({ page }) => {
  await page.goto('/courses?culture=en');
  await expect(page.locator('html')).toHaveAttribute('lang', 'en');
  const seo = await seoLinks(page);
  expect(seo.canonical).toBe('/courses?culture=en');
  expect(seo.en).toBe(seo.canonical);
  expect(seo.ar).toBe('/courses');
  expect(seo.xDefault).toBe('/courses');
  expect(seo.ogUrl).toBe(seo.canonical);
});

test('Arabic page: ?culture=ar still answers Arabic, canonical is the bare address', async ({ page }) => {
  await page.goto('/courses?culture=ar');
  await expect(page.locator('html')).toHaveAttribute('lang', 'ar');
  const seo = await seoLinks(page);
  expect(seo.canonical).toBe('/courses');
  expect(seo.ar).toBe(seo.canonical);
  expect(seo.en).toBe('/courses?culture=en');
  expect(seo.xDefault).toBe('/courses');
  await expect(page.locator('meta[property="og:locale:alternate"]')).toHaveAttribute('content', 'en_US');
});

test('upper-case path of a cached page redirects to lower case', async ({ request }) => {
  const res = await request.get('/COURSES', { maxRedirects: 0 });
  expect(res.status()).toBe(301);
  expect(res.headers()['location']).toBe('/courses');
});

test('HEAD on a public page answers 200 without a body', async ({ request }) => {
  const res = await request.head('/courses');
  expect(res.status()).toBe(200);
  expect((await res.body()).length).toBe(0);
});

test('HEAD on a GET that changes state is refused without running it', async ({ request }) => {
  const res = await request.head('/account/confirm-email?userId=nobody&code=x');
  expect(res.status()).toBe(405);
  expect(res.headers()['allow']).toBe('GET');
});

test('GET with a form body is rejected before the output cache', async ({ request }) => {
  const res = await request.fetch('/courses', { method: 'GET', form: { q: 'poisoned' } });
  expect(res.status()).toBe(400);
  const page = await request.get('/courses');
  expect(await page.text()).not.toContain('value="poisoned"');
});
