// A full account journey: register, confirm the email through /dev/mailbox, sign in, turn on 2FA with an authenticator app (password first, then the key), sign out, sign in with the code.
// Needs Development (for /dev/mailbox) and a running Outbox processor.
import { test, expect } from '@playwright/test';
import { login, totp, waitForMailLink } from '../helpers.js';

test.describe.configure({ mode: 'serial' });

const stamp = Date.now();
const email = `e2e.${stamp}@madarik.local`;
// No character may repeat 4 or more times in a row (the password rule): base 36 of the stamp, runs cut to two.
const password = `E2e!Lifecycle#${stamp.toString(36).replace(/(.)\1{2,}/g, '$1$1')}`;
let sharedKey = '';

test('register a new student', async ({ page }) => {
  await page.goto('/account/register');
  await page.locator('input[name="FullName"]').fill('E2E Learner');
  await page.locator('input[name="Email"]').fill(email);
  await page.locator('input[name="Password"]').fill(password);
  await page.locator('input[name="ConfirmPassword"]').fill(password);
  await page.locator('input[name="AcceptTerms"][type="checkbox"]').check();
  await page.locator('form[action$="/account/register"] button[type="submit"]').click();
  await expect(page).toHaveURL(/register-confirmation|registerconfirmation/i);
});

test('cannot sign in before confirming the email', async ({ page }) => {
  await login(page, email, password);
  await expect(page).toHaveURL(/\/account\/login/);
});

test('confirm the email from the dev mailbox', async ({ page }) => {
  const link = await waitForMailLink(page, email, /confirm/i);
  const res = await page.goto(link);
  expect(res?.status()).toBe(200);

  // The link only shows a form (mail scanners open links on their own); the sign-up password and the click confirm and redirect.
  await page.locator('form[action^="/account/confirm-email"] input[name="password"]').fill(password);
  await page.locator('form[action^="/account/confirm-email"] button[type="submit"]').click();
  await expect(page).toHaveURL(/\/account\/email-confirmed/);
});

test('sign in, enable authenticator 2FA, get recovery codes', async ({ page }) => {
  await login(page, email, password, '/account/security');
  await expect(page).toHaveURL(/\/account\/security/);

  // Opening the page shows no key: it appears only after the current password is checked.
  await expect(page.locator('[data-2fa-key]')).toHaveCount(0);
  await page.locator('form[action="/account/security/setup"] input[name="currentPassword"]').fill(password);
  await page.locator('form[action="/account/security/setup"] button[type="submit"]').click();

  sharedKey = (await page.locator('[data-2fa-key]').innerText()).trim();
  expect(sharedKey.replace(/\s/g, '').length).toBeGreaterThanOrEqual(16);

  await page.locator('form[action="/account/security/enable"] input[name="code"]').fill(totp(sharedKey));
  await page.locator('form[action="/account/security/enable"] button[type="submit"]').click();

  await expect(page.locator('form[action="/account/security/disable"]')).toBeVisible();
  const codes = await page.locator('[data-recovery-code]').count();
  expect(codes).toBeGreaterThanOrEqual(8);
});

test('next sign-in asks for the authenticator code and accepts it', async ({ page }) => {
  test.skip(!sharedKey, 'previous step did not capture the key');
  await login(page, email, password);
  await expect(page).toHaveURL(/login-2fa/i);

  // The code used to turn 2FA on is refused a second time (RFC 6238 replay protection). The next 30-second step's code
  // is a new code and is inside the accepted window, so there is no need to wait for it.
  const code = totp(sharedKey, Date.now() + 30_000);
  await page.locator('input[name="twoFactorCode"]').fill(code);
  await page.locator('form:has(input[name="twoFactorCode"]) button[type="submit"]').click();
  await expect(page).toHaveURL(/\/student/);
});
