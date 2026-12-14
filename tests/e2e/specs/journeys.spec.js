// The three journeys that carry the product, each walked end to end and serially (a later step needs the earlier one):
//   1. an instructor creates a course, adds a section and two lessons, and submits it for review;
//   2. the admin rejects it with a reason, the instructor sees it and resubmits, the admin publishes it;
//   3. a student enrolls free, completes every lesson, and the certificate page and its PDF answer.
// The course is made by this run (unique title) and left published, so nothing seeded is touched.
import { test, expect } from '@playwright/test';
import { AUTH, env, unique, watchConsole } from '../helpers.js';

test.skip(!env.instructorEmail || !env.adminEmail || !env.studentEmail, 'E2E instructor, admin and student accounts are not all set');
test.describe.configure({ mode: 'serial' });
test.setTimeout(180_000);

const title = unique('journey');
const lessons = [['First lesson', 'الدرس الأول'], ['Second lesson', 'الدرس الثاني']];
let slug = '';

/** A page signed in as another role, for steps where two people take turns in one test. */
async function openAs(browser, role, baseURL) {
  const context = await browser.newContext({ storageState: AUTH[role], baseURL, ignoreHTTPSErrors: true, locale: 'en-US' });
  return { page: await context.newPage(), close: () => context.close() };
}
const rowOf = (page, text) => page.locator('tbody tr', { hasText: text });

test.describe('journey 1: the instructor builds a course and submits it', () => {
  test.use({ storageState: AUTH.instructor });

  test('create, add a section and two lessons, submit for review', async ({ page }) => {
    const watch = watchConsole(page);
    await page.goto('/instructor/courses/create');
    await page.locator('input[name="TitleEn"]').fill(title);
    await page.locator('input[name="TitleAr"]').fill(`دورة ${title}`);
    await page.locator('select[name="CategoryId"]').selectOption({ index: 1 });
    await page.locator('input[name="Price"]').fill('0');
    await page.locator('input[name="PromoVideoEmbedUrl"]').fill('https://www.youtube.com/watch?v=dQw4w9WgXcQ');
    await page.locator('textarea[name="DescriptionEn"]').evaluate((el, v) => { el.value = v; }, 'A short course made by the journey test. It covers one small topic from start to finish.');
    await page.locator('textarea[name="DescriptionAr"]').evaluate((el, v) => { el.value = v; }, 'دورة قصيرة أنشأها اختبار الرحلة، وتغطي موضوعاً صغيراً من البداية إلى النهاية.');
    await page.getByRole('button', { name: /save draft/i }).click();
    await expect(page).toHaveURL(/\/instructor\//);

    await page.goto('/instructor/curriculum');
    await page.getByRole('link', { name: new RegExp(title, 'i') }).click();
    await expect(page.locator('[data-builder][data-ready]')).toBeAttached();

    await page.getByRole('button', { name: 'Add section' }).click();
    await page.getByLabel('Name in English').fill('Getting started');
    await page.getByLabel('Name in Arabic').fill('البداية');
    await page.getByRole('button', { name: 'Add section' }).last().click();
    const section = page.locator('.ol-sec', { hasText: 'Getting started' });
    await expect(section).toBeVisible();

    for (const [i, [en, ar]] of lessons.entries()) {
      await section.getByRole('button', { name: /Add lesson, / }).click();
      await page.getByLabel('Title in English').fill(en);
      await page.getByLabel('Title in Arabic').fill(ar);
      await page.getByLabel('Video link').fill('https://www.youtube.com/watch?v=dQw4w9WgXcQ');
      await page.getByLabel('Length (mm:ss)').fill('00:10'); // 80% of 10 s is 8 s: a heartbeat can credit it at once
      if (i === 0) await page.getByLabel('Free preview on the course page').check();
      await page.getByRole('button', { name: 'Add lesson', exact: true }).click();
      await expect(section.locator('.ol-row', { hasText: en })).toBeVisible();
    }

    await page.getByRole('button', { name: 'Submit for review' }).click();
    await page.goto('/instructor/courses');
    const row = rowOf(page, title);
    await expect(row.locator('.badge')).toHaveText('In review');
    slug = (await row.locator('.sub bdi').first().innerText()).replace(/^\//, '');
    expect(slug).not.toBe('');
    watch.assertClean();
  });
});

test.describe('journey 2: review, rejection, resubmission and publishing', () => {
  test('the admin rejects with a reason, the instructor resubmits, the admin publishes', async ({ browser }, testInfo) => {
    const baseURL = testInfo.project.use.baseURL;
    const reason = 'Please describe what each lesson covers before this goes live.';

    const admin = await openAs(browser, 'admin', baseURL);
    await admin.page.goto('/admin/courses');
    let row = rowOf(admin.page, title);
    await row.getByRole('button', { name: /More actions/ }).click();
    await admin.page.getByRole('button', { name: 'Reject', exact: true }).filter({ visible: true }).click();
    const dialog = admin.page.locator('dialog[open]');
    await dialog.getByLabel('Rejection reason').fill(reason);
    await dialog.getByRole('button', { name: 'Confirm rejection' }).click();
    await expect(rowOf(admin.page, title).locator('.badge')).toHaveText('Draft');

    const instructor = await openAs(browser, 'instructor', baseURL);
    await instructor.page.goto('/instructor/courses');
    row = rowOf(instructor.page, title);
    await expect(row).toContainText(reason);
    await row.getByRole('button', { name: /More actions/ }).click();
    await instructor.page.getByRole('button', { name: 'Submit for review' }).filter({ visible: true }).click();
    await expect(rowOf(instructor.page, title).locator('.badge')).toHaveText('In review');

    await admin.page.goto('/admin/courses');
    row = rowOf(admin.page, title);
    await row.getByRole('button', { name: /More actions/ }).click();
    await admin.page.getByRole('button', { name: 'Publish', exact: true }).filter({ visible: true }).click();
    await expect(rowOf(admin.page, title).locator('.badge')).toHaveText('Published');

    const visitor = await browser.newContext({ baseURL, ignoreHTTPSErrors: true });
    const res = await visitor.request.get(`/courses/${slug}`);
    expect(res.status()).toBe(200);
    await Promise.all([admin.close(), instructor.close(), visitor.close()]);
  });
});

test.describe('journey 3: a student enrolls free, completes every lesson and gets the certificate', () => {
  test.use({ storageState: AUTH.student });

  test('enroll, complete both lessons, certificate page and PDF', async ({ page }) => {
    const watch = watchConsole(page);
    await page.goto(`/courses/${slug}?culture=en`);
    await page.locator('form[action^="/checkout/free"] button[type="submit"]').first().click();
    await expect(page).toHaveURL(new RegExp(`/student/classroom/${slug}`));

    for (let n = 0; n < lessons.length; n++) {
      const root = page.locator('[data-classroom]');
      await expect(root).toHaveAttribute('data-ready', 'true');
      const lectureId = await root.getAttribute('data-lecture-id');
      const enrollmentId = await root.getAttribute('data-enrollment-id');
      const token = await page.locator('input[name="__RequestVerificationToken"]').first().inputValue();

      // The player cannot play in a test: the heartbeat the page would send is posted directly (the first beat may credit up to 40 s).
      const beat = await page.request.post('/student/classroom/heartbeat', {
        headers: { RequestVerificationToken: token },
        form: { enrollmentId, courseLectureId: lectureId, positionSeconds: '10', playedSeconds: '10' }
      });
      expect(beat.ok()).toBe(true);
      await page.reload();

      // One lesson every 10 seconds per student: a click inside that window answers "please wait", so it is retried.
      const last = n === lessons.length - 1;
      await expect(async () => {
        if (!page.url().includes('/student/classroom/')) await page.goto(`/student/classroom/${slug}`);
        await page.locator('#completeButton').click();
        if (!last) {
          await expect(page.locator('[data-classroom]')).not.toHaveAttribute('data-lecture-id', lectureId, { timeout: 3_000 });
        } else {
          await page.goto('/student/certificates');
          await expect(page.getByText(title).filter({ visible: true }).first()).toBeVisible({ timeout: 3_000 });
        }
      }).toPass({ timeout: 45_000, intervals: [1_000, 3_000, 5_000] });
    }

    await page.goto('/student/certificates');
    // The card of this course: the innermost block that holds both its title and a verify link.
    const verifyLink = page.locator('a[href^="/verify/"]');
    const link = page.locator(':is(article, li, div)', { hasText: title, has: verifyLink }).last().locator('a[href^="/verify/"]').first();
    const href = await link.getAttribute('href');
    expect(href).toMatch(/^\/verify\/[A-Z0-9-]+$/i);
    const verify = await page.request.get(href);
    expect(verify.status()).toBe(200);
    const pdf = await page.request.get(`${href}/pdf`);
    expect(pdf.status()).toBe(200);
    expect(pdf.headers()['content-type']).toContain('application/pdf');
    watch.assertClean();
  });
});
