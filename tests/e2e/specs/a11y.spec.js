// Accessibility: axe-core (WCAG 2.0/2.1/2.2 A and AA + best practices) on public pages and every dashboard area,
// in Arabic (RTL) and English, light and dark. Any violation fails with the rule, the element and the fix axe suggests.
import { test, expect } from '@playwright/test';
import { readFileSync } from 'node:fs';
import { createRequire } from 'node:module';
import { AUTH, CULTURE_COOKIE, env, submitCourseForReview, unique } from '../helpers.js';

const axeSource = readFileSync(createRequire(import.meta.url).resolve('axe-core/axe.min.js'), 'utf8');
const TAGS = ['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa', 'wcag22aa', 'best-practice'];

const publicPages = ['/', '/courses', '/instructors', '/blog', '/about-us', '/contact', '/verify', '/account/login', '/account/register'];
const adminPages = ['/admin/dashboard/index', '/admin/courses', '/admin/users', '/admin/reviews/index', '/instructor/dashboard',
  '/instructor/courses', '/student/dashboard', '/student/profile', '/account/security', '/admin/auditandfinance'];

async function violations(page) {
  // The CSP blocks inline <script>, so axe is evaluated in the page instead of injected.
  await page.evaluate(axeSource);
  const result = await page.evaluate((tags) => window.axe.run(document, { runOnly: { type: 'tag', values: tags } }), TAGS);
  return result.violations.map((v) => `${v.id} (${v.impact}): ${v.help}\n  ${v.nodes.slice(0, 3).map((n) => n.target.join(' ')).join('\n  ')}`);
}

// Reduced motion: contrast is measured on content at rest, not halfway through a fade-in reveal.
for (const lang of ['ar', 'en']) {
  for (const colorScheme of ['light', 'dark']) {
    test.describe(`a11y ${lang} ${colorScheme}`, () => {
      test.use({ colorScheme, reducedMotion: 'reduce' });

      test('public pages have no axe violations', async ({ page, context, baseURL }) => {
        await context.addCookies([{ name: CULTURE_COOKIE, value: `c=${lang}|uic=${lang}`, url: baseURL }]);
        for (const path of publicPages) {
          await page.goto(path, { waitUntil: 'networkidle' });
          expect(await violations(page), `${path}`).toEqual([]);
        }
      });
    });
  }
}

const openAs = async (browser, role, baseURL) =>
  browser.newContext({ storageState: AUTH[role], baseURL, ignoreHTTPSErrors: true, locale: 'en-US' });

test.describe('a11y dashboards', () => {
  test.skip(!env.adminEmail || !env.instructorEmail, 'needs E2E_ADMIN_* and E2E_INSTRUCTOR_* accounts');
  test.use({ storageState: AUTH.admin, reducedMotion: 'reduce' });

  // The admin overview's review table (a scrolling table inside a labelled panel) only renders while a course waits for
  // review. This spec always submits its own course (a course another spec submitted could be published or rejected
  // mid-run) and rejects exactly that one afterwards, so a run (and a retry, whose new worker runs these hooks again)
  // leaves nothing in the review queue.
  let submittedTitle = '';
  test.beforeAll(async ({ browser, baseURL }) => {
    test.setTimeout(120_000);
    const instructor = await openAs(browser, 'instructor', baseURL);
    const title = unique('a11y-review');
    await submitCourseForReview(await instructor.newPage(), title);
    submittedTitle = title;
    await instructor.close();
  });

  test.afterAll(async ({ browser, baseURL }) => {
    test.setTimeout(60_000);
    if (!submittedTitle) return;
    const admin = await openAs(browser, 'admin', baseURL);
    const page = await admin.newPage();
    await page.goto(`/admin/courses?status=PendingReview&q=${encodeURIComponent(submittedTitle)}&culture=en`);
    // The Review link sits in the row's "More actions" menu: open its address instead of the menu.
    const link = page.locator('a[href*="/admin/courses/"][href*="/review"]').first();
    if (!(await link.count())) { await admin.close(); return; }
    await page.goto(await link.getAttribute('href'));
    await page.getByRole('button', { name: 'Reject' }).click();
    await page.getByRole('dialog').getByRole('textbox').fill('Removed by the accessibility test once its check was done.');
    await page.getByRole('dialog').getByRole('button', { name: 'Confirm rejection' }).click();
    await expect(page).toHaveURL(/\/admin\/courses(\?|$)/);
    await admin.close();
  });

  for (const lang of ['ar', 'en']) {
    for (const colorScheme of ['light', 'dark']) {
      test.describe(`${lang} ${colorScheme}`, () => {
        test.use({ colorScheme });

        test('dashboard pages have no axe violations', async ({ page, context, baseURL }) => {
          await context.addCookies([{ name: CULTURE_COOKIE, value: `c=${lang}|uic=${lang}`, url: baseURL }]);
          for (const path of adminPages) {
            await page.goto(path, { waitUntil: 'networkidle' });
            if (path === '/admin/dashboard/index') {
              const wrap = page.locator('.ov-courses .table-wrap');
              await expect(wrap).toBeVisible();
              // Whether it scrolls sideways depends on the data, the language and the width: narrow it so the scrolling
              // state (a focusable named region inside the labelled panel) is always what axe checks.
              await wrap.evaluate((w) => { w.style.maxInlineSize = '240px'; });
              await expect(wrap).toHaveAttribute('role', 'region');
            }
            expect(await violations(page), `${path}`).toEqual([]);
          }
        });
      });
    }
  }
});
