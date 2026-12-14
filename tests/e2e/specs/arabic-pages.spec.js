// Arabic public pages: no sideways scroll at phone and tablet widths (a whole English paragraph used to be unwrappable),
// and Latin names keep their order inside Arabic text (an unisolated «C#» rendered as «#C»).
import { test, expect } from '@playwright/test';

const pages = ['/', '/courses', '/instructors', '/blog', '/about-us'];

for (const width of [390, 768]) {
  test(`arabic pages do not scroll sideways at ${width}px`, async ({ page }) => {
    await page.setViewportSize({ width, height: 900 });
    const slugs = [];
    for (const path of pages) {
      await page.goto(`${path}?culture=ar`);
      const wide = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
      expect(wide, `${path} overflows by ${wide}px`).toBeLessThanOrEqual(1);
    }
    await page.goto('/courses?q=GitHub&culture=ar');
    const href = await page.locator('.course-card h3 a').first().getAttribute('href');
    slugs.push(href);
    await page.goto(`${href}?culture=ar`);
    const wide = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
    expect(wide, `${href} overflows by ${wide}px`).toBeLessThanOrEqual(1);
  });
}

test('arabic pages keep Latin names in order', async ({ page }) => {
  for (const path of [...pages, '/courses?q=C%23']) {
    await page.goto(path.includes('?') ? `${path}&culture=ar` : `${path}?culture=ar`);
    const text = await page.locator('main').innerText();
    expect(text, `${path}: reversed C#`).not.toMatch(/#C(?![A-Za-z0-9])/);
    expect(text, `${path}: reversed .NET`).not.toMatch(/NET\.(?!\w)/);
    expect(text, `${path}: reversed percent`).not.toMatch(/%\d/);
  }
});

// A flex container drops the spaces between its text runs: «Git و GitHub» turned into «GitوGitHub».
test('arabic course titles keep their spaces on the phone catalog', async ({ page }) => {
  await page.setViewportSize({ width: 390, height: 900 });
  await page.goto('/courses?q=GitHub&culture=ar');
  const text = await page.locator('main').innerText();
  expect(text).toMatch(/Git و[ \u00A0]?GitHub/);   // the space after Git is lost when the link is a flex box
});

test('arabic times and dates keep their order', async ({ page }) => {
  await page.goto('/blog?culture=ar');
  const text = await page.locator('main').innerText();
  // «ديسمبر 2026 04» is a date read backwards: the day comes first, then the month, then the year.
  expect(text).not.toMatch(/(يناير|فبراير|مارس|أبريل|مايو|يونيو|يوليو|أغسطس|سبتمبر|أكتوبر|نوفمبر|ديسمبر)\s+\d{4}\s+\d{1,2}(?!\d)/);
  await page.goto('/courses?q=GitHub&culture=ar');
  const href = await page.locator('.course-card h3 a').first().getAttribute('href');
  await page.goto(`${href}?culture=ar`);
  const stamps = await page.locator('.cover__stamps').innerText();
  expect(stamps).not.toMatch(/^\s*(دروس|دقيقة|ساعات)/);
});
