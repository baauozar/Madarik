// Catalogue controls and the course page's single primary button.
// Saving a course is added to this file once the save command exists.
import { test, expect } from '@playwright/test';

test('price and sort work as plain query links and keep the language', async ({ page }) => {
  await page.goto('/courses?price=free&sort=shortest&culture=en');
  await expect(page.getByRole('radio', { name: 'Free' })).toBeChecked();
  await expect(page.locator('#catalog-sort')).toHaveValue('shortest');
  await expect(page.locator('meta[name="robots"]')).toHaveAttribute('content', /noindex/);
  await expect(page.locator('link[rel="canonical"]')).toHaveAttribute('href', /\/courses(\?culture=en)?$/);
  for (const card of await page.locator('.course-card .price').allTextContents()) expect(card.trim()).toBe('Free');
});

test('an empty combination offers to clear the filters', async ({ page }) => {
  await page.goto('/courses?q=zzzznothing&culture=en');
  await expect(page.getByText('No courses match these filters')).toBeVisible();
  await expect(page.getByRole('link', { name: 'Reset filters' })).toBeVisible();
});

test('the course page has one primary button on the first screen and the side card turns primary after it', async ({ page }) => {
  await page.setViewportSize({ width: 1440, height: 900 });
  await page.goto('/courses?price=paid&culture=en');
  await page.locator('.course-card h3 a').first().click();
  await expect(page.locator('html')).not.toHaveAttribute('data-hero-cta', 'out');
  const visiblePrimaries = await page.locator('.btn--primary:visible').evaluateAll((els) => els.filter((e) => e.getBoundingClientRect().top < innerHeight).length);
  expect(visiblePrimaries).toBe(1);
  await page.evaluate(() => window.scrollTo(0, 1400));
  await expect(page.locator('html')).toHaveAttribute('data-hero-cta', 'out');
});
