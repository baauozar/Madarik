// The admin's review page: an instructor submits a course made by this run, the admin reads it (axe in both languages and
// themes), a stale second tab is refused, then the admin rejects it with a reason. Never skipped for lack of data.
import { test, expect } from '@playwright/test';
import { readFileSync } from 'node:fs';
import { createRequire } from 'node:module';
import { AUTH, CULTURE_COOKIE, env, submitCourseForReview, unique, watchConsole } from '../helpers.js';

test.skip(!env.instructorEmail || !env.adminEmail, 'E2E instructor and admin accounts are not set');
test.describe.configure({ mode: 'serial' });
test.setTimeout(180_000);

const axeSource = readFileSync(createRequire(import.meta.url).resolve('axe-core/axe.min.js'), 'utf8');
// One course per browser project, so a run on both never meets the other's course.
let title = '';
test.beforeAll(({}, testInfo) => { title = unique(`review-${testInfo.project.name}`); });
let reviewPath = '';

async function openAs(browser, role, baseURL, extra = {}) {
  const context = await browser.newContext({ storageState: AUTH[role], baseURL, ignoreHTTPSErrors: true, locale: 'en-US', ...extra });
  return { context, page: await context.newPage() };
}

test('an instructor submits a new course for review', async ({ browser, baseURL }) => {
  const { context, page } = await openAs(browser, 'instructor', baseURL);
  const watch = watchConsole(page);
  await submitCourseForReview(page, title);
  watch.assertClean();
  await context.close();
});

test('the admin opens Review from the list and reads the lessons', async ({ browser, baseURL }) => {
  const { context, page } = await openAs(browser, 'admin', baseURL);
  await page.goto(`/admin/courses?status=PendingReview&q=${encodeURIComponent(title)}&culture=en`);
  const href = await page.locator('a[href*="/admin/courses/"][href*="/review"]').first().getAttribute('href');
  reviewPath = new URL(href, baseURL).pathname;
  await page.goto(reviewPath);
  await expect(page.getByRole('region', { name: 'Decision' }).getByRole('button', { name: 'Publish' })).toBeVisible();
  await expect(page.locator('.review-lessons li')).toHaveCount(2);
  await context.close();
});

for (const lang of ['en', 'ar']) {
  for (const colorScheme of ['light', 'dark']) {
    test(`review page has no axe violations: ${lang}, ${colorScheme}`, async ({ browser, baseURL }) => {
      const { context, page } = await openAs(browser, 'admin', baseURL, { colorScheme, reducedMotion: 'reduce' });
      await context.addCookies([{ name: CULTURE_COOKIE, value: `c=${lang}|uic=${lang}`, url: baseURL }]);
      await page.goto(reviewPath);
      await page.evaluate(axeSource); // the CSP blocks an injected script, so axe runs inside the page
      const result = await page.evaluate(() => window.axe.run(document, { runOnly: { type: 'tag', values: ['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa', 'wcag22aa', 'best-practice'] } }));
      expect(result.violations.map((v) => `${v.id}: ${v.nodes.slice(0, 2).map((n) => n.target.join(' ')).join(', ')}`)).toEqual([]);
      await context.close();
    });
  }
}

test('a lesson added after the page loaded refuses Publish; a short reason keeps the admin on the page', async ({ browser, baseURL }) => {
  const admin = await openAs(browser, 'admin', baseURL);
  await admin.page.goto(`${reviewPath}?culture=en`);
  await expect(admin.page.locator('.review-lessons li')).toHaveCount(2);

  // The instructor adds a lesson while the admin is reading.
  const inst = await openAs(browser, 'instructor', baseURL);
  await inst.page.goto('/instructor/curriculum');
  await inst.page.getByRole('link', { name: new RegExp(title, 'i') }).click();
  await expect(inst.page.locator('[data-builder][data-ready]')).toBeAttached();
  const section = inst.page.locator('.ol-sec', { hasText: 'Getting started' });
  await section.getByRole('button', { name: /Add lesson, / }).click();
  await inst.page.getByLabel('Title in English').fill('Third lesson');
  await inst.page.getByLabel('Title in Arabic').fill('الدرس الثالث');
  await inst.page.getByLabel('Video link').fill('https://www.youtube.com/watch?v=dQw4w9WgXcQ');
  await inst.page.getByLabel('Length (mm:ss)').fill('00:10');
  await inst.page.getByRole('button', { name: 'Add lesson', exact: true }).click();
  await expect(section.locator('.ol-row', { hasText: 'Third lesson' })).toBeVisible();
  await inst.context.close();

  await admin.page.getByRole('button', { name: 'Publish' }).click();
  await expect(admin.page.getByText('Someone else changed this item')).toBeVisible();

  // Fresh page: a reason that is too short (browser check bypassed) brings the admin back with the dialog open.
  await admin.page.goto(`${reviewPath}?culture=en`);
  await expect(admin.page.locator('.review-lessons li')).toHaveCount(3);
  await admin.page.getByRole('button', { name: 'Reject' }).click();
  const dialog = admin.page.getByRole('dialog');
  await dialog.getByRole('textbox').fill('No');
  await dialog.locator('form').evaluate((f) => { f.noValidate = true; });
  await dialog.getByRole('button', { name: 'Confirm rejection' }).click();
  await expect(admin.page).toHaveURL(/\/admin\/courses\/[0-9a-f-]+\/review/);
  await expect(admin.page.getByRole('dialog')).toBeVisible();
  await admin.context.close();
});

test('a stale second tab is refused, then the admin rejects with a reason', async ({ browser, baseURL }) => {
  const { context, page } = await openAs(browser, 'admin', baseURL);
  const watch = watchConsole(page);
  await page.goto(`${reviewPath}?culture=en`);
  const stale = await context.newPage(); // opened on the same version: it goes stale once the first tab decides
  await stale.goto(`${reviewPath}?culture=en`);

  await page.getByRole('button', { name: 'Reject' }).click();
  const dialog = page.getByRole('dialog');
  await dialog.getByRole('textbox').fill('The first lesson has no captions; please add them and resubmit.');
  await dialog.getByRole('button', { name: 'Confirm rejection' }).click();
  await expect(page).toHaveURL(/\/admin\/courses/);

  await stale.getByRole('region', { name: 'Decision' }).getByRole('button', { name: 'Publish' }).click();
  await expect(stale.getByText('Someone else changed this item')).toBeVisible();
  watch.assertClean();
  await context.close();
});
