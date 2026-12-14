// Curriculum builder: the outline holds no form until one is asked for; add a section, add two lessons, move one,
// and delete with the confirmation dialog. The instructor makes a draft course of their own first, so no published course is touched
// (an instructor's edit sends a published course back to review).
import { test, expect } from '@playwright/test';
import { AUTH, env, unique, watchConsole } from '../helpers.js';

test.use({ storageState: AUTH.instructor });
test.skip(!env.instructorEmail, 'E2E_INSTRUCTOR_EMAIL not set');

async function createDraftCourse(page, title) {
  await page.goto('/instructor/courses/create');
  await page.locator('input[name="TitleEn"]').fill(title);
  await page.locator('input[name="TitleAr"]').fill(`دورة ${title}`);
  await page.locator('select[name="CategoryId"]').selectOption({ index: 1 });
  await page.locator('input[name="Price"]').fill('0');
  await page.locator('input[name="PromoVideoEmbedUrl"]').fill('https://www.youtube.com/watch?v=dQw4w9WgXcQ');
  // The description boxes carry the markdown editor: set the underlying field directly.
  const text = 'A short course made by the end-to-end test. It covers one small topic from start to finish.';
  await page.locator('textarea[name="DescriptionEn"]').evaluate((el, v) => { el.value = v; }, text);
  await page.locator('textarea[name="DescriptionAr"]').evaluate((el, v) => { el.value = v; }, 'دورة قصيرة أنشأها اختبار التحقق، وتغطي موضوعاً صغيراً من البداية إلى النهاية.');
  await page.getByRole('button', { name: /save draft/i }).click();
  await expect(page).toHaveURL(/\/instructor\//);
}

test('builder: add a section and lessons, move one, delete with confirmation', async ({ page }) => {
  const title = unique('builder');
  await createDraftCourse(page, title);
  await page.goto('/instructor/curriculum');
  await page.getByRole('link', { name: new RegExp(title, 'i') }).click();
  const watch = watchConsole(page);

  await expect(page.locator('[data-builder][data-ready]')).toBeAttached(); // the lazy builder script has started
  // Nothing is open on load.
  await expect(page.locator('.ol-form')).toHaveCount(0);

  // Add a section.
  await page.getByRole('button', { name: 'Add section' }).click();
  await expect(page.locator('.ol-form')).toHaveCount(1);
  await expect(page.locator('.ol-form select, .ol-form [name*="order" i]')).toHaveCount(0); // no order or "which section" field
  await page.getByLabel('Name in English').fill('Getting started');
  await page.getByLabel('Name in Arabic').fill('البداية');
  await page.getByRole('button', { name: 'Add section' }).last().click();
  const section = page.locator('.ol-sec', { hasText: 'Getting started' });
  await expect(section).toBeVisible();
  await expect(page.locator('#add-sec')).toBeFocused(); // after the save, keyboard focus is back on the add button, not on the body

  // Add two lessons into it (the form opens in place, one at a time).
  for (const [en, ar, length] of [['First lesson', 'الدرس الأول', '05:00'], ['Second lesson', 'الدرس الثاني', '07:30']]) {
    await section.getByRole('button', { name: /Add lesson, / }).click();
    await expect(page.locator('.ol-form')).toHaveCount(1);
    await page.getByLabel('Title in English').fill(en);
    await page.getByLabel('Title in Arabic').fill(ar);
    await page.getByLabel('Length (mm:ss)').fill(length);
    await page.getByRole('button', { name: 'Add lesson', exact: true }).click();
    await expect(section.locator('.ol-row', { hasText: en })).toBeVisible();
    await expect(section.getByRole('button', { name: /Add lesson, / })).toBeFocused();
  }

  // Esc closes an open form and returns focus to the button that opened it.
  const add = section.getByRole('button', { name: /Add lesson, / });
  await add.click();
  await page.keyboard.press('Escape');
  await expect(page.locator('.ol-form')).toHaveCount(0);
  await expect(add).toBeFocused();

  // Move the second lesson up: the order changes, the position is announced and focus returns to its More actions button.
  const second = section.locator('.ol-row', { hasText: 'Second lesson' });
  await second.getByRole('button', { name: /More actions/ }).click();
  await page.getByRole('button', { name: 'Move up' }).filter({ visible: true }).click();
  await expect(section.locator('.ol-row').first()).toContainText('Second lesson');
  await expect(page.locator('#builderLive')).toHaveText('Moved to position 1');
  await expect(section.locator('.ol-row', { hasText: 'Second lesson' }).getByRole('button', { name: /More actions/ })).toBeFocused();

  // Delete a lesson: the confirmation dialog stands in the way until it is accepted.
  const first = section.locator('.ol-row', { hasText: 'First lesson' });
  await first.getByRole('button', { name: /More actions/ }).click();
  await page.getByRole('button', { name: 'Remove lesson' }).filter({ visible: true }).click();
  await page.locator('#globalConfirmDialog').getByRole('button', { name: /confirm|yes|delete/i }).click();
  await expect(section.locator('.ol-row', { hasText: 'First lesson' })).toHaveCount(0);

  // A refused lesson comes back open, with what was typed and the reason (a length that is not mm:ss).
  await section.getByRole('button', { name: /Add lesson, / }).click();
  await page.getByLabel('Title in English').fill('Broken length');
  await page.getByLabel('Title in Arabic').fill('مدة خاطئة');
  await page.getByLabel('Length (mm:ss)').fill('12');
  await page.getByRole('button', { name: 'Add lesson', exact: true }).click();
  await expect(page.locator('.ol-form')).toHaveCount(1);
  await expect(page.getByLabel('Title in English')).toHaveValue('Broken length');
  await expect(page).toHaveURL(/\/instructor\/curriculum\?courseId=/); // never the POST path
  // The page's own check catches the length first: its reason shows under the field and nothing was sent.
  await expect(page.locator('.ol-form [data-field][data-invalid="true"] [data-error-text]')).toContainText(/\S/);

  // A video link the server refuses: the same form is open again with everything typed and the reason shown.
  await page.getByLabel('Length (mm:ss)').fill('05:00');
  await page.getByLabel('Video link').fill('https://example.com/not-allowed');
  await page.getByRole('button', { name: 'Add lesson', exact: true }).click();
  await expect(page).toHaveURL(/\/instructor\/curriculum\?courseId=/);
  await expect(page.locator('.ol-form')).toHaveCount(1);
  await expect(page.getByLabel('Title in English')).toHaveValue('Broken length');
  await expect(page.getByLabel('Video link')).toHaveValue('https://example.com/not-allowed');
  await expect(page.locator('.ol-form [data-form-errors]')).toBeVisible();

  // Clean up: delete the section (and with it the rest) with the confirmation dialog, then the course.
  await page.keyboard.press('Escape');
  await section.getByRole('button', { name: /More actions/ }).first().click();
  await page.getByRole('button', { name: 'Delete section' }).filter({ visible: true }).click();
  await page.locator('#globalConfirmDialog').getByRole('button', { name: /confirm|yes|delete/i }).click();
  await expect(page.locator('.ol-sec', { hasText: 'Getting started' })).toHaveCount(0);

  watch.assertClean();
});
