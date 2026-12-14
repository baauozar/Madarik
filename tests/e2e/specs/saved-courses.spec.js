// Save for later: a visitor is sent to sign in; a student's choice survives a reload.
import { test, expect } from '@playwright/test';
import { AUTH, env, watchConsole } from '../helpers.js';

test.describe('visitor', () => {
  test('the save control is a sign-in link that returns to the page', async ({ page }) => {
    await page.goto('/courses?culture=en');
    const link = page.locator('a.save-btn').first();
    await expect(link).toHaveAttribute('href', /\/account\/login\?returnUrl=%2Fcourses/);
    await expect(page.locator('button[data-save]')).toHaveCount(0);
  });
});

test.describe('student', () => {
  test.use({ storageState: AUTH.student });
  test.skip(!env.studentEmail, 'E2E_STUDENT_EMAIL not set');

  test('saving and removing keeps its state after a reload; an enrolled course shows no Save', async ({ page }) => {
    const console_ = watchConsole(page);
    await page.goto('/courses?culture=en');
    // The state is filled in after load: wait for it, then take the first button that is still shown (enrolled ones are hidden).
    await expect(page.locator('button[data-save][data-save-ready]:not([hidden])').first()).toBeVisible();
    const ids = await (await page.request.get('/saved-courses/ids')).json();
    for (const id of ids.enrolled) await expect(page.locator(`button[data-save="${id}"]`)).toBeHidden();
    const id = await page.locator('button[data-save]:not([hidden])').first().getAttribute('data-save');
    const button = () => page.locator(`button[data-save="${id}"]`);
    const was = await button().getAttribute('aria-pressed');
    const now = was === 'true' ? 'false' : 'true';
    await button().click();
    await expect(button()).toHaveAttribute('aria-pressed', now);
    await page.reload();
    await expect(button()).toHaveAttribute('aria-pressed', now);
    await button().click(); // leave the account as it was
    await expect(button()).toHaveAttribute('aria-pressed', was);
    console_.assertClean();
  });
});
