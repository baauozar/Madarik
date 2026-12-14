// No page part may fail to start: each reports itself as "[Madarik] <name> failed" on the console (watchConsole flags it).
import { test, expect } from '@playwright/test';
import fs from 'node:fs';
import { AUTH, watchConsole } from '../helpers.js';

const publicPages = ['/', '/courses', '/instructors', '/blog', '/about-us'];

for (const path of publicPages) {
  test(`no part fails to start on ${path}`, async ({ page }) => {
    const watch = watchConsole(page);
    await page.goto(path);
    await page.waitForLoadState('networkidle');
    watch.assertClean();
  });
}

test('no part fails to start on an article and a course page', async ({ page }) => {
  const watch = watchConsole(page);
  await page.goto('/blog');
  await page.locator('a[href^="/blog/"]').first().click();
  await page.waitForLoadState('networkidle');
  await page.goto('/courses');
  await page.locator('.course-card h3 a').first().click();
  await page.waitForLoadState('networkidle');
  watch.assertClean();
});

test.describe('dashboard', () => {
  test.skip(!fs.existsSync(AUTH.admin), 'needs the admin sign-in state (global setup)');
  test.use({ storageState: AUTH.admin });
  test('no part fails to start on the admin overview, and Arabic course titles keep their spaces', async ({ page }) => {
    const watch = watchConsole(page);
    await page.goto('/admin?culture=ar');
    await page.waitForLoadState('networkidle');
    watch.assertClean();
    const text = await page.locator('main').innerText();
    expect(text).not.toMatch(/GitHubg ?Git|للمبتدئينGitHub/);
  });
});
