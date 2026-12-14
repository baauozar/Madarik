// The signed-in public header (language, bell, theme, desk link, sign out) must never overflow sideways, whatever the width:
// the menu moves into the drawer below 1180px for a signed-in user.
import { test, expect } from '@playwright/test';
import { AUTH, env } from '../helpers.js';

const widths = [320, 375, 768, 900, 1024, 1100, 1180, 1181, 1280, 1440];

for (const [role, email] of [['student', env.studentEmail], ['instructor', env.instructorEmail], ['admin', env.adminEmail]]) {
  test.describe(`${role} header`, () => {
    test.use({ storageState: AUTH[role] });
    test.skip(!email, `E2E ${role} account not set`);

    for (const culture of ['en', 'ar']) {
      test(`does not overflow from 320 to 1440 (${culture})`, async ({ page }) => {
        for (const width of widths) {
          await page.setViewportSize({ width, height: 800 });
          await page.goto(`/courses?culture=${culture}`);
          await expect(page.locator('[data-bell-slot] .bell')).toBeVisible(); // the bell is the last piece to arrive
          const over = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
          expect(over, `${role} ${culture} at ${width}px overflows by ${over}px`).toBeLessThanOrEqual(0);
          const head = await page.evaluate(() => { const h = document.querySelector('.site-head__row'); return h.scrollWidth - h.clientWidth; });
          expect(head, `${role} ${culture} header row at ${width}px`).toBeLessThanOrEqual(0);
          // Whatever the width, a way to the menu and to the desk exists: the nav, or the drawer button.
          const nav = await page.locator('.site-nav').isVisible();
          const toggle = await page.locator('.nav-toggle').isVisible();
          expect(nav || toggle, `no menu at ${width}px`).toBe(true);
        }
      });
    }
  });
}
