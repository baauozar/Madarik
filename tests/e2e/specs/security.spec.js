import { test, expect } from '@playwright/test';

test('protected areas redirect anonymous visitors to sign-in', async ({ page }) => {
  for (const path of ['/admin', '/instructor', '/student/dashboard', '/account/security']) {
    await page.goto(path);
    await expect(page, path).toHaveURL(/\/account\/login/);
  }
});

test('security headers are present', async ({ request }) => {
  const res = await request.get('/');
  const h = res.headers();
  expect(h['content-security-policy']).toBeTruthy();
  expect(h['content-security-policy']).not.toContain("'unsafe-eval'");
  expect(h['content-security-policy']).toMatch(/script-src 'self';/);   // files only: no nonce, no inline script
  expect(h['x-content-type-options']).toBe('nosniff');
  expect(h['referrer-policy']).toBeTruthy();
});

test('sensitive files are not served', async ({ request }) => {
  for (const path of ['/appsettings.json', '/appsettings.Development.json', '/.git/config', '/web.config', '/App_Data/']) {
    const res = await request.get(path, { maxRedirects: 0 });
    expect([301, 302, 400, 403, 404], `${path} -> ${res.status()}`).toContain(res.status());
  }
});

test('POST without antiforgery token is rejected', async ({ request }) => {
  const res = await request.post('/contact', {
    form: { FullName: 'x', Phone: '0500000000', Email: 'x@example.com', Subject: 'x', Message: 'csrf probe message' },
    maxRedirects: 0,
  });
  // GracefulAntiforgeryExceptionFilter: the form is not processed; the visitor is sent back (no Referer here, so to the
  // sign-in page) with an "expired form" notice. Asserting the exact answer also fails on a 500, which not.toBe(200) let pass.
  expect(res.status()).toBe(302);
  expect(res.headers()['location']).toBe('/account/login');
});

test('open redirect via returnUrl is blocked', async ({ page }) => {
  await page.goto('/account/login?returnUrl=https%3A%2F%2Fevil.example%2F');
  const value = await page.locator('input[name="ReturnUrl"]').inputValue();
  expect(value).not.toContain('evil.example');
});

test('reflected input is HTML-encoded in search', async ({ page }) => {
  // The catalog reads ?q= (it used to be probed with ?search=, which nothing reads, so the test could not fail).
  const probe = '<img src=x onerror=window.__xss=1>';
  await page.goto(`/courses?q=${encodeURIComponent(probe)}`);
  await expect(page.locator('input[name="q"]').first()).toHaveValue(probe);   // echoed back as text
  await expect(page.locator('img[src="x"]')).toHaveCount(0);
  expect(await page.evaluate(() => window.__xss)).toBeUndefined();
});
