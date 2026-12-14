// Submitting the empty course form focuses the first invalid control in page order (the title), not the Markdown description.
import { test, expect } from '@playwright/test';
import { AUTH, env } from '../helpers.js';

test.use({ storageState: AUTH.instructor });
test.skip(!env.instructorEmail, 'E2E_INSTRUCTOR_EMAIL not set');

test('empty course form: focus lands on the English title, and typing works', async ({ page }) => {
  await page.goto('/instructor/courses/create');
  await page.getByRole('button', { name: /save draft/i }).click();
  await expect.poll(() => page.evaluate(() => document.activeElement?.getAttribute('name'))).toBe('TitleEn');
  expect(await page.evaluate(() => Math.round(window.scrollY))).toBeLessThan(200); // no jump down to the description
  await page.keyboard.type('Typed after the refusal');
  await expect(page.locator('input[name="TitleEn"]')).toHaveValue('Typed after the refusal');
  // A click on the title later takes focus too.
  await page.locator('input[name="TitleAr"]').click();
  await page.locator('input[name="TitleEn"]').click();
  await expect.poll(() => page.evaluate(() => document.activeElement?.getAttribute('name'))).toBe('TitleEn');
});
