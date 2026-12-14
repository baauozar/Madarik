// Signs in the admin and the student once and saves the sessions, so we do not use up the login attempt limit in every test.
import { chromium } from '@playwright/test';
import { mkdirSync } from 'node:fs';
import { env, AUTH, login, englishCookie } from './helpers.js';
import { AUTH_DIR } from './run-id.js';

export default async function globalSetup(config) {
  const baseURL = config.projects[0].use.baseURL;
  mkdirSync(AUTH_DIR, { recursive: true });
  const browser = await chromium.launch();

  for (const [role, email, password, file] of [
    ['admin', env.adminEmail, env.adminPassword, AUTH.admin],
    ['student', env.studentEmail, env.studentPassword, AUTH.student],
    ['instructor', env.instructorEmail, env.instructorPassword, AUTH.instructor],
  ]) {
    const context = await browser.newContext({ baseURL, ignoreHTTPSErrors: true, locale: 'en-US' });
    // The saved sessions are English too, like the default state in playwright.config.js.
    await context.addCookies([englishCookie(baseURL)]);
    const page = await context.newPage();
    if (email && password) {
      await login(page, email, password);
      if (page.url().includes('/account/login')) throw new Error(`global-setup: ${role} login failed (${email}). Check E2E_* env vars and seeding.`);
    }
    await context.storageState({ path: file });
    await context.close();
  }
  await browser.close();
}
