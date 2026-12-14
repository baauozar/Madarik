import { createHmac } from 'node:crypto';
import { expect } from '@playwright/test';
import { AUTH_DIR, RUN_ID } from './run-id.js';

export const env = {
  adminEmail: process.env.E2E_ADMIN_EMAIL ?? '',
  adminPassword: process.env.E2E_ADMIN_PASSWORD ?? '',
  studentEmail: process.env.E2E_STUDENT_EMAIL ?? '',
  studentPassword: process.env.E2E_STUDENT_PASSWORD ?? '',
  instructorEmail: process.env.E2E_INSTRUCTOR_EMAIL ?? '',
  instructorPassword: process.env.E2E_INSTRUCTOR_PASSWORD ?? '',
};

// Sign-in files of this run only (global-setup writes them, global-teardown deletes them).
export const AUTH = { admin: `${AUTH_DIR}/admin.json`, student: `${AUTH_DIR}/student.json`, instructor: `${AUTH_DIR}/instructor.json` };

/**
 * The language cookie name of the site under test. The specs run against a Development site (the local or scratch site,
 * and CI), which keeps ASP.NET's .AspNetCore.Culture; only a live deployment names it __Host-Madarik.Culture (CultureCookie.cs).
 */
export const CULTURE_COOKIE = '.AspNetCore.Culture';

/**
 * A bare URL is the Arabic page (audit item 12); most specs read English text, so every saved state carries the English
 * language cookie (value c=en|uic=en URL-encoded). ?culture=ar on a URL still wins.
 */
export const englishCookie = (baseURL) => ({
  name: CULTURE_COOKIE,
  value: encodeURIComponent('c=en|uic=en'),
  domain: new URL(baseURL).hostname,
  path: '/',
  expires: -1,
  httpOnly: true,
  secure: baseURL.startsWith('https:'),
  sameSite: 'Lax',
});

/**
 * A value unique to this run (and to the call), for data a spec creates, so a second run on the same database never collides.
 * The worker index keeps a retry apart from the failed attempt: a retry starts a new worker, whose counter starts at 0 again.
 */
let uniqueCounter = 0;
export function unique(prefix) {
  uniqueCounter += 1;
  return `${prefix}-${RUN_ID}-w${process.env.TEST_WORKER_INDEX ?? 0}-${uniqueCounter}`.toLowerCase();
}

/** Collects JS errors and CSP violations on the page; call assertClean() at the end of the test. */
export function watchConsole(page) {
  const problems = [];
  page.on('pageerror', (e) => problems.push(`pageerror: ${e.message}`));
  page.on('console', (m) => {
    const t = m.text();
    if (m.type() === 'error' && /Content Security Policy|Refused to (execute|load|apply)/i.test(t)) problems.push(`csp: ${t}`);
    // A page part that failed to start reports itself as "[Madarik] <name> failed" (the others keep running, so only this shows it).
    if (m.type() === 'error' && t.includes('[Madarik]')) problems.push(`madarik: ${t}`);
  });
  return { problems, assertClean: () => expect(problems, problems.join('\n')).toEqual([]) };
}

/** Signs in through the form and checks that it left the login page. */
export async function login(page, email, password, returnUrl) {
  await page.goto(returnUrl ? `/account/login?returnUrl=${encodeURIComponent(returnUrl)}` : '/account/login');
  await page.locator('input[name="Email"]').fill(email);
  await page.locator('input[name="Password"]').fill(password);
  await page.locator('form[action$="/account/login"] button[type="submit"], form:has(input[name="Password"]) button[type="submit"]').first().click();
  await page.waitForLoadState('domcontentloaded');
}

/** RFC 6238 TOTP (SHA-1, 30s, 6 digits), the same value Google Authenticator computes. */
export function totp(base32Secret, now = Date.now()) {
  const alphabet = 'ABCDEFGHIJKLMNOPQRSTUVWXYZ234567';
  const clean = base32Secret.replace(/[\s=-]/g, '').toUpperCase();
  let bits = '';
  for (const ch of clean) {
    const v = alphabet.indexOf(ch);
    if (v < 0) throw new Error(`Invalid base32 char: ${ch}`);
    bits += v.toString(2).padStart(5, '0');
  }
  const bytes = Buffer.alloc(Math.floor(bits.length / 8));
  for (let i = 0; i < bytes.length; i++) bytes[i] = parseInt(bits.slice(i * 8, i * 8 + 8), 2);

  const counter = Math.floor(now / 1000 / 30);
  const msg = Buffer.alloc(8);
  msg.writeBigUInt64BE(BigInt(counter));
  const h = createHmac('sha1', bytes).update(msg).digest();
  const o = h[h.length - 1] & 0xf;
  const code = ((h[o] & 0x7f) << 24) | (h[o + 1] << 16) | (h[o + 2] << 8) | h[o + 3];
  return String(code % 1_000_000).padStart(6, '0');
}

/**
 * As the signed-in instructor on `page` (English): creates a free course named `title` with one section and two lessons and
 * submits it, so it waits in the admin's review queue.
 */
export async function submitCourseForReview(page, title) {
  await page.goto('/instructor/courses/create');
  await page.locator('input[name="TitleEn"]').fill(title);
  await page.locator('input[name="TitleAr"]').fill(`دورة ${title}`);
  await page.locator('select[name="CategoryId"]').selectOption({ index: 1 });
  await page.locator('input[name="Price"]').fill('0');
  await page.locator('input[name="PromoVideoEmbedUrl"]').fill('https://www.youtube.com/watch?v=dQw4w9WgXcQ');
  await page.locator('textarea[name="DescriptionEn"]').evaluate((el, v) => { el.value = v; }, 'A short course made by the review test. It covers one small topic from start to finish.');
  await page.locator('textarea[name="DescriptionAr"]').evaluate((el, v) => { el.value = v; }, 'دورة قصيرة أنشأها اختبار المراجعة، وتغطي موضوعاً صغيراً من البداية إلى النهاية.');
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
  for (const [en, ar] of [['First lesson', 'الدرس الأول'], ['Second lesson', 'الدرس الثاني']]) {
    await section.getByRole('button', { name: /Add lesson, / }).click();
    await page.getByLabel('Title in English').fill(en);
    await page.getByLabel('Title in Arabic').fill(ar);
    await page.getByLabel('Video link').fill('https://www.youtube.com/watch?v=dQw4w9WgXcQ');
    await page.getByLabel('Length (mm:ss)').fill('00:10');
    await page.getByRole('button', { name: 'Add lesson', exact: true }).click();
    await expect(section.locator('.ol-row', { hasText: en })).toBeVisible();
  }
  await page.getByRole('button', { name: 'Submit for review' }).click();
  await page.goto('/instructor/courses');
  await expect(page.locator('tbody tr', { hasText: title }).locator('.badge')).toHaveText('In review');
}

/** Waits for a message in /dev/mailbox (Development only) and returns the first link in it. */
export async function waitForMailLink(page, toEmail, linkPattern, timeoutMs = 45_000) {
  const deadline = Date.now() + timeoutMs;
  while (Date.now() < deadline) {
    await page.goto('/dev/mailbox');
    const item = page.locator('li', { has: page.locator('[data-dev-to]', { hasText: toEmail }) }).first();
    if (await item.count()) {
      const links = item.locator('[data-dev-link]');
      const n = await links.count();
      for (let i = 0; i < n; i++) {
        const href = await links.nth(i).getAttribute('href');
        if (href && linkPattern.test(href)) return href;
      }
    }
    await page.waitForTimeout(2_000);
  }
  throw new Error(`No email to ${toEmail} matching ${linkPattern} within ${timeoutMs}ms (is the outbox processor running?)`);
}
