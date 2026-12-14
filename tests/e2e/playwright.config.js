// End-to-end tests against a site that is really running (locally or in CI).
// Variables: BASE_URL, E2E_ADMIN_EMAIL/PASSWORD, E2E_STUDENT_EMAIL/PASSWORD, E2E_INSTRUCTOR_EMAIL/PASSWORD. See README.md.
import { defineConfig, devices } from '@playwright/test';
import { RUN_ID } from './run-id.js';
import { englishCookie } from './helpers.js';

const baseURL = process.env.BASE_URL ?? 'https://localhost:7150';

export default defineConfig({
  testDir: './specs',
  globalSetup: './global-setup.js',
  globalTeardown: './global-teardown.js',
  // Per run, so two overlapping runs never delete each other's traces (they failed with ENOENT on a shared folder).
  outputDir: `test-results/${RUN_ID}`,
  fullyParallel: false,          // login attempt limit (5/minute, RateLimiting:AuthPerMinute) and shared data: we run one test at a time
  workers: 1,
  retries: process.env.CI ? 1 : 0,
  timeout: 60_000,
  expect: { timeout: 10_000 },
  reporter: process.env.CI ? [['list'], ['html', { open: 'never', outputFolder: `playwright-report/${RUN_ID}` }]] : 'list',
  use: {
    baseURL,
    ignoreHTTPSErrors: true,
    locale: 'en-US',
    // English by default (a bare URL is Arabic); language.spec.js clears it to test the Arabic default.
    storageState: { cookies: [englishCookie(baseURL)], origins: [] },
    // CI artifacts are downloadable from a public repo: traces hold cookies and request bodies, so CI keeps none.
    trace: process.env.CI ? 'off' : 'retain-on-failure',
    screenshot: 'only-on-failure',
  },
  projects: [
    { name: 'chromium', use: { ...devices['Desktop Chrome'] } },
    // A second engine for what every visitor and every student touches: the public pages and the classroom (student spec).
    // The rest (dashboards, admin, builder) is Chromium only.
    {
      name: 'firefox',
      testMatch: ['**/public.spec.js', '**/arabic-pages.spec.js', '**/catalogue.spec.js', '**/student.spec.js', '**/header-widths.spec.js', '**/home-estimates.spec.js', '**/a11y.spec.js', '**/admin.spec.js', '**/course-review.spec.js'],
      use: { ...devices['Desktop Firefox'] },
    },
  ],
});
