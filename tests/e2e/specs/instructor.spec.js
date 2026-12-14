// Instructor role: every side menu page opens, their course edit page works, and the id of a course that is not theirs returns 404
// (not 500 and not an edit page). The ownership rule between two different instructors is covered by InstructorOwnershipTests in the .NET tests.
import { test, expect } from '@playwright/test';
import { AUTH, env, watchConsole } from '../helpers.js';

test.use({ storageState: AUTH.instructor });
test.skip(!env.instructorEmail, 'E2E_INSTRUCTOR_EMAIL not set');

test('every instructor sidebar page loads', async ({ page }) => {
  await page.goto('/instructor/dashboard');
  await expect(page).toHaveURL(/\/instructor/);
  const hrefs = await page.locator('#workspaceNavLinks a[href^="/instructor"]').evaluateAll((as) => [...new Set(as.map((a) => a.getAttribute('href')))]);
  expect(hrefs.length).toBeGreaterThan(3);

  for (const href of hrefs) {
    const watch = watchConsole(page);
    const res = await page.goto(href);
    expect(res?.status(), href).toBeLessThan(400);
    await expect(page.locator('main'), href).toBeVisible();
    watch.assertClean();
  }
});

test('instructor opens the edit page of an own course', async ({ page }) => {
  await page.goto('/instructor/courses');
  const edit = page.locator('a[href*="/courses/edit/" i]').first();
  // The demo seed (Seed__DemoData=true) gives the demo instructor the demo profile and its courses, also on an older
  // database: no course here is a seed bug, not a reason to skip.
  expect(await edit.count(), 'the demo instructor owns no course').toBeGreaterThan(0);
  const watch = watchConsole(page);
  const res = await page.goto((await edit.getAttribute('href')) ?? '');
  expect(res?.status()).toBe(200);
  await expect(page.locator('form input[name="TitleEn"]')).toBeVisible();
  watch.assertClean();
});

// An unknown id answers 404 through the edit page. Another instructor's course (the ownership rule) is covered by the
// integration tests (EveryInstructorCommandRespectsOwnershipTests, InstructorOwnershipTests), which own both accounts.
test('an unknown course id answers 404 on the edit page', async ({ page }) => {
  const res = await page.goto('/instructor/courses/edit/00000000-0000-7000-8000-000000000000');
  expect(res?.status()).toBe(404);
});
