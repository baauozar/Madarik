import { test, expect } from '@playwright/test';
import { AUTH, env, watchConsole } from '../helpers.js';

test.use({ storageState: AUTH.student });
test.skip(!env.studentEmail, 'E2E_STUDENT_EMAIL not set');

// Enrols the student in the first free course they are not in yet, straight from the course page (one post, no receipt
// page). On a database a previous run already used, every free course may be taken: then the course page offers
// "continue learning" instead, which is the same classroom. Either way the run is repeatable.
async function openAFreeCourseClassroom(page) {
  await page.goto('/courses?price=free');
  const hrefs = await page.locator('main a[href^="/courses/"]:not([href*="live-search"])').evaluateAll(
    (as) => [...new Set(as.map((a) => a.getAttribute('href')).filter((h) => !h.includes('?')))]);
  let alreadyEnrolled = null;
  for (const href of hrefs) {
    await page.goto(href);
    const slug = href.split('/').pop();
    const enroll = page.locator('form[action^="/checkout/free"] button[type="submit"]').first();
    if (await enroll.count()) {
      await enroll.click();
      await expect(page).toHaveURL(new RegExp(`/student/classroom/${slug}`));
      return { slug, enrolledNow: true };
    }
    if (!alreadyEnrolled && await page.locator(`a[href="/student/classroom/${slug}"]`).count()) alreadyEnrolled = slug;
  }
  return alreadyEnrolled ? { slug: alreadyEnrolled, enrolledNow: false } : null;
}

test('student workspace pages load', async ({ page }) => {
  for (const href of ['/student/dashboard', '/student/notes', '/student/certificates', '/student/profile']) {
    const watch = watchConsole(page);
    const res = await page.goto(href);
    expect(res?.status(), href).toBe(200);
    watch.assertClean();
  }
});

test('student cannot open admin or instructor areas', async ({ page }) => {
  for (const path of ['/admin', '/instructor']) {
    await page.goto(path);
    await expect(page, path).not.toHaveURL(new RegExp(`${path}(/|$)`));
  }
});

test('a free course enrolls from the course page, then the classroom opens', async ({ page }) => {
  const found = await openAFreeCourseClassroom(page);
  expect(found, 'the seeded database has a free course').toBeTruthy();

  // Enrolled (now or in an earlier run): the classroom opens, and the course page no longer offers the enroll form.
  const res = await page.goto(`/student/classroom/${found.slug}`);
  expect(res?.status()).toBe(200);
  await expect(page.locator('main')).toBeVisible();
  await page.goto(`/courses/${found.slug}`);
  await expect(page.locator('form[action^="/checkout/free"]')).toHaveCount(0);
});

test('data export returns JSON for the signed-in student only', async ({ page }) => {
  const res = await page.request.get('/student/profile/export-data');
  expect(res.status()).toBe(200);
  const json = await res.json();
  expect(json.Profile?.Email?.toLowerCase()).toBe(env.studentEmail.toLowerCase());
});

test('classroom tabs answer from the first moment: ready as soon as the page is parsed, not after idle time', async ({ page }) => {
  await page.goto('/student/dashboard');
  let link = page.locator('a[href^="/student/classroom/"]').first();
  if ((await link.count()) === 0) {
    expect(await openAFreeCourseClassroom(page), 'a free course to enrol in').toBeTruthy();
    await page.goto('/student/dashboard');
    link = page.locator('a[href^="/student/classroom/"]').first();
  }
  const href = (await link.getAttribute('href')) ?? '';
  // Record whether the tabs were wired one task after DOMContentLoaded (the lounge bundle once held the start-up back for seconds).
  await page.addInitScript(() => {
    document.addEventListener('DOMContentLoaded', () => setTimeout(() => {
      window.__tabsReadyAtDcl = Boolean(document.querySelector('[data-tabs][data-ready]'));
    }, 0));
  });
  await page.goto(href, { waitUntil: 'domcontentloaded' });
  await page.locator('[role="tab"][data-tab="questions"]').click({ timeout: 1500 });
  await expect(page.locator('[role="tab"][data-tab="questions"]')).toHaveAttribute('aria-selected', 'true');
  await expect.poll(() => page.evaluate(() => window.__tabsReadyAtDcl), { timeout: 1000 }).toBe(true);
});

test('classroom tabs: notes first, questions and lounge one click away, the choice kept in the URL hash', async ({ page }) => {
  // Stands on its own: enrol first when the student has no classroom yet.
  await page.goto('/student/dashboard');
  let link = page.locator('a[href^="/student/classroom/"]').first();
  if ((await link.count()) === 0) {
    expect(await openAFreeCourseClassroom(page), 'a free course to enrol in').toBeTruthy();
    await page.goto('/student/dashboard');
    link = page.locator('a[href^="/student/classroom/"]').first();
  }
  await page.goto((await link.getAttribute('href')) ?? '');

  const notes = page.locator('[role="tab"][data-tab="notes"]');
  const questions = page.locator('[role="tab"][data-tab="questions"]');
  const lounge = page.locator('[role="tab"][data-tab="lounge"]');
  const lessons = page.locator('#classroomRoot');
  expect(await notes.count(), 'the course has lessons').toBeGreaterThan(0);
  await expect(page.locator('[data-tabs][data-ready]')).toBeAttached(); // the tabs answer clicks from here on

  await expect(notes).toHaveAttribute('aria-selected', 'true');
  await expect(page.locator('#panel-notes')).toBeVisible();
  await expect(page.locator('#panel-questions')).toBeHidden();

  await questions.click();
  await expect(page.locator('#panel-questions')).toBeVisible();
  await expect(page.locator('#panel-notes')).toBeHidden();
  await expect(page).toHaveURL(/#questions$/);

  // Arrow keys move between the tabs (the keyboard pattern of a tab list); the lounge keeps its form in the page.
  await questions.focus();
  await page.keyboard.press('End');
  await expect(lounge).toHaveAttribute('aria-selected', 'true');
  await expect(page.locator('[data-lounge-form]')).toBeVisible();

  // A reload lands on the chosen tab.
  await page.reload();
  await expect(lounge).toHaveAttribute('aria-selected', 'true');
  await expect(lessons).toBeVisible();
  await expect(page.locator('[data-classroom][data-ready]')).toBeAttached(); // classroom.js loads after first paint: N works from here on

  // The N shortcut selects the notes tab before it focuses the note field.
  await page.locator('body').click({ position: { x: 5, y: 5 } });
  await page.keyboard.press('KeyN');
  await expect(notes).toHaveAttribute('aria-selected', 'true');
  await expect(page.locator('#quickNoteContentInput')).toBeFocused();
});

test('no student page scrolls sideways at 375, 768 or 1024px, in English and Arabic', async ({ page }) => {
  const bad = [];
  for (const culture of ['en', 'ar']) {
    for (const width of [375, 768, 1024]) {
      await page.setViewportSize({ width, height: 900 });
      for (const href of ['/student/dashboard', '/student/notes', '/student/certificates', '/student/profile']) {
        await page.goto(`${href}?culture=${culture}`);
        const over = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
        if (over > 0) bad.push(`${href} ${culture} ${width}px: +${over}px`);
      }
    }
  }
  expect(bad).toEqual([]);
});
