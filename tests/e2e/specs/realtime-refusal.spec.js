// Live connections (Scripts/hub-connection.js): a normal connect works, and a refusal from the server stops the browser
// instead of retrying forever. The refusal is simulated by answering negotiate with 403, which is what the HubAccess
// policy sends a staff account without two-factor (Development keeps that rule off, so the real case cannot run here).
// The page clock is fast-forwarded so the old backoff (0, 2, 5, 10, 20, 30 s) would have retried many times.
import { test, expect } from '@playwright/test';
import { AUTH, env, watchConsole } from '../helpers.js';

test.use({ storageState: AUTH.student });
test.skip(!env.studentEmail, 'E2E_STUDENT_EMAIL not set');

const negotiate = (hub) => new RegExp(`/hubs/${hub}/negotiate`);

/** Counts negotiate calls and answers them with the given status. */
async function refuseNegotiate(page, hub, status = 403) {
  const calls = { count: 0 };
  await page.route(negotiate(hub), (route) => {
    calls.count += 1;
    return route.fulfill({ status, body: '' });
  });
  return calls;
}

/** Moves the page clock past every backoff step, then lets any retry it caused reach the network. */
async function pastEveryBackoffStep(page) {
  await page.clock.runFor(120_000);
  await page.waitForLoadState('networkidle');
}

test('notifications connect for a signed-in student', async ({ page }) => {
  const watch = watchConsole(page);
  const connected = page.waitForResponse((r) => negotiate('notifications').test(r.url()) && r.status() === 200);
  await page.goto('/student/dashboard');
  await connected;
  watch.assertClean();
});

test('a 403 at negotiate stops the notifications connection after one try', async ({ page }) => {
  await page.clock.install();
  const calls = await refuseNegotiate(page, 'notifications');

  await page.goto('/student/dashboard');
  await expect.poll(() => calls.count).toBe(1);
  await pastEveryBackoffStep(page);

  expect(calls.count).toBe(1);
});

test('a refused lounge shows the two-factor link and stops retrying', async ({ page }) => {
  await page.goto('/student/dashboard');
  // count() does not wait: getAttribute on a missing link waited out the whole test timeout instead of skipping.
  const link = page.locator('a[href^="/student/classroom/"]').first();
  expect(await link.count(), 'the seeded student is enrolled in a course').toBeGreaterThan(0);
  const classroom = (await link.getAttribute('href')) ?? '';

  await page.clock.install();
  const calls = await refuseNegotiate(page, 'coursechat');
  await page.goto(classroom);

  // The lounge lives in the classroom's third tab: select it first.
  await expect(page.locator('[data-tabs][data-ready]')).toBeAttached(); // the tabs answer clicks from here on
  await page.locator('[role="tab"][data-tab="lounge"]').click();
  const lounge = page.locator('[data-lounge]');
  await expect(lounge.locator('a[href*="/account/security"]')).toBeVisible();
  await expect(lounge.getByRole('textbox')).toBeDisabled();

  await pastEveryBackoffStep(page);
  expect(calls.count).toBe(1);
});
