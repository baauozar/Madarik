// Instructor profile edits wait for an admin: the instructor saves, the public list still shows the old name, the admin
// opens the Review page and approves, and the new name is public. Then a second edit is refused with a reason the
// instructor reads, and the original name is put back (and approved) so the run leaves the profile as it found it.
import { test, expect } from '@playwright/test';
import { AUTH, env, unique, watchConsole } from '../helpers.js';

test.skip(!env.instructorEmail || !env.adminEmail, 'E2E instructor and admin accounts are not set');
test.describe.configure({ mode: 'serial' });
test.setTimeout(180_000);

// One name per browser project, so a run on both never meets the other's edit.
let firstName = '';
let secondName = '';
let originalName = '';
test.beforeAll(({}, testInfo) => {
  firstName = unique(`profile-a-${testInfo.project.name}`);
  secondName = unique(`profile-b-${testInfo.project.name}`);
});

async function openAs(browser, role, baseURL) {
  const context = await browser.newContext({ storageState: AUTH[role], baseURL, ignoreHTTPSErrors: true, locale: 'en-US' });
  return { context, page: await context.newPage() };
}

/** A visitor with no sign-in: what the public pages show. */
async function publicInstructors(browser, baseURL) {
  const context = await browser.newContext({ baseURL, ignoreHTTPSErrors: true, locale: 'en-US' });
  const page = await context.newPage();
  await page.goto('/instructors?culture=en');
  const text = await page.locator('main').innerText();
  await context.close();
  return text;
}

/** Saves the instructor's profile form with this English name (the other fields are kept, or filled when the profile is new). */
async function saveProfile(page, englishName) {
  await page.goto('/instructor/profile?culture=en');
  const fill = async (name, value) => {
    const field = page.locator(`[name="${name}"]`);
    if (!(await field.inputValue()).trim()) await field.fill(value);
  };
  await fill('FullNameAr', 'مدرّس تجريبي');
  await fill('TitleEn', 'Software engineer');
  await fill('TitleAr', 'مهندس برمجيات');
  await fill('BioSummaryEn', 'Teaches programming to beginners with small projects.');
  await fill('BioSummaryAr', 'يدرّس البرمجة للمبتدئين عبر مشاريع صغيرة.');
  await fill('BioFullEn', 'Teaches programming to beginners with small projects and plain explanations.');
  await fill('BioFullAr', 'يدرّس البرمجة للمبتدئين عبر مشاريع صغيرة وشرح بسيط.');
  await page.locator('[name="FullNameEn"]').fill(englishName);
  await page.getByRole('button', { name: 'Save profile' }).click();
}

/** The admin's Review page for the pending change that proposes this name, opened by its address. */
async function reviewPathFor(page, baseURL, englishName) {
  await page.goto('/admin/profile-changes?culture=en');
  const row = page.getByRole('row').filter({ hasText: englishName });
  const href = await row.getByRole('link', { name: /Review/ }).getAttribute('href');
  return new URL(href, baseURL).pathname;
}

test('the instructor saves: the profile waits, the public list keeps the old name', async ({ browser, baseURL }) => {
  const { context, page } = await openAs(browser, 'instructor', baseURL);
  const watch = watchConsole(page);
  await page.goto('/instructor/profile?culture=en');
  originalName = await page.locator('[name="FullNameEn"]').inputValue();

  await saveProfile(page, firstName);
  await expect(page.getByText('Your changes were sent for review')).toBeVisible();
  await expect(page.getByRole('status').filter({ hasText: 'Your changes are waiting for review' })).toBeVisible();
  await expect(page.locator('[name="FullNameEn"]')).toHaveValue(firstName);
  watch.assertClean();
  await context.close();

  expect(await publicInstructors(browser, baseURL)).not.toContain(firstName);
});

test('the admin reads the side-by-side Review page and approves; the new name is public', async ({ browser, baseURL }) => {
  const { context, page } = await openAs(browser, 'admin', baseURL);
  const watch = watchConsole(page);
  const reviewPath = await reviewPathFor(page, baseURL, firstName);
  await expect(page.locator('#workspaceNavLinks a[href^="/admin/profile-changes"]')).toBeVisible();

  await page.goto(`${reviewPath}?culture=en`);
  const nameRow = page.locator('.diff__item', { hasText: 'Full name (English)' });
  await expect(nameRow.getByText('Changed')).toBeVisible();
  await expect(nameRow.locator('.diff__col--new')).toContainText(firstName);

  await page.getByRole('region', { name: 'Decision' }).getByRole('button', { name: 'Approve' }).click();
  await expect(page).toHaveURL(/\/admin\/profile-changes(\?culture=en)?$/);
  await expect(page.getByText('Profile changes approved')).toBeVisible();
  watch.assertClean();
  await context.close();

  expect(await publicInstructors(browser, baseURL)).toContain(firstName);
});

test('a short reason keeps the admin on the page; a real reason is shown to the instructor, who restores the name', async ({ browser, baseURL }) => {
  const inst = await openAs(browser, 'instructor', baseURL);
  await saveProfile(inst.page, secondName);
  await expect(inst.page.getByText('Your changes were sent for review')).toBeVisible();

  const admin = await openAs(browser, 'admin', baseURL);
  const reviewPath = await reviewPathFor(admin.page, baseURL, secondName);
  await admin.page.goto(`${reviewPath}?culture=en`);
  await admin.page.getByRole('button', { name: 'Reject' }).click();
  const dialog = admin.page.getByRole('dialog');
  await dialog.getByRole('textbox').fill('No');
  await dialog.getByRole('button', { name: 'Confirm rejection' }).click();
  // The page's own check answers under the field and nothing is sent (the server refuses a short reason too: integration tests).
  await expect(dialog.getByText('Use at least 5 characters.')).toBeVisible();
  await expect(admin.page).toHaveURL(/\/admin\/profile-changes\/[0-9a-f-]+/);

  const reason = 'Please use your full name, as it appears on your courses.';
  await admin.page.getByRole('dialog').getByRole('textbox').fill(reason);
  await admin.page.getByRole('dialog').getByRole('button', { name: 'Confirm rejection' }).click();
  await expect(admin.page).toHaveURL(/\/admin\/profile-changes(\?culture=en)?$/);
  await expect(admin.page.getByText('Profile changes rejected')).toBeVisible();

  await inst.page.goto('/instructor/profile?culture=en');
  await expect(inst.page.getByRole('status').filter({ hasText: 'Your last changes were not approved' })).toContainText(reason);
  expect(await publicInstructors(browser, baseURL)).not.toContain(secondName);

  // Put the original name back so the run leaves the profile as it found it.
  if (originalName.trim()) {
    await saveProfile(inst.page, originalName);
    const restorePath = await reviewPathFor(admin.page, baseURL, originalName);
    await admin.page.goto(`${restorePath}?culture=en`);
    await admin.page.getByRole('region', { name: 'Decision' }).getByRole('button', { name: 'Approve' }).click();
    await expect(admin.page.getByText('Profile changes approved')).toBeVisible();
  }
  await inst.context.close();
  await admin.context.close();
});
