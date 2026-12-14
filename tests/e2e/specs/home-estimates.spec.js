// The home sections under the story are skipped by the browser until they come near (content-visibility) and stand in
// with a hand-measured height (--est in home.css). When the content changes, the page jumps; this fails first.
import { test, expect } from '@playwright/test';

// The estimates are measured in the site fonts. Chromium once drew all Latin text in the system font (the Arabic face
// declared another weight range, fonts.css), and the English heights then depended on the machine's fallback font.
test('the Latin and Arabic faces of Madarik Sans both draw the English home page', async ({ page }) => {
  await page.goto('/?culture=en');
  await page.waitForLoadState('networkidle');
  const faces = await page.evaluate(async () => {
    await document.fonts.ready;
    return [...document.fonts].filter((f) => f.family.replace(/"/g, '') === 'Madarik Sans').map((f) => f.status);
  });
  expect(faces.length).toBeGreaterThanOrEqual(2);
  expect(faces.every((s) => s === 'loaded'), faces.join(', ')).toBe(true);
});

for (const culture of ['en', 'ar']) {
  for (const width of [1440, 390]) {
    test(`home --est heights match the real ones (${culture}, ${width}px)`, async ({ page }) => {
      await page.setViewportSize({ width, height: 900 });
      await page.goto(`/?culture=${culture}`);
      await page.waitForLoadState('networkidle');
      const rows = await page.evaluate(() => {
        const rem = parseFloat(getComputedStyle(document.documentElement).fontSize);
        const sections = [...document.querySelectorAll('main > section, main > .closing')].filter((s) => getComputedStyle(s).getPropertyValue('--est').trim());
        sections.forEach((s) => { s.style.contentVisibility = 'visible'; });
        return sections.map((s) => {
          const cs = getComputedStyle(s);
          const est = parseFloat(cs.getPropertyValue('--est')) * rem;
          const real = s.getBoundingClientRect().height - parseFloat(cs.paddingTop) - parseFloat(cs.paddingBottom);
          return { name: s.id || s.getAttribute('aria-labelledby') || s.className, est: Math.round(est), real: Math.round(real) };
        });
      });
      expect(rows.length, 'sections with an --est').toBeGreaterThan(3);
      for (const r of rows) {
        // Within 10%, or within 3.5rem for the closing sheet whose English and Arabic text differ by more than that.
        const off = Math.abs(r.real - r.est);
        expect(Math.min(off / r.est, r.name === 'closing-h' && off <= 56 ? 0 : 1), `${r.name}: estimate ${r.est}px, real ${r.real}px`).toBeLessThanOrEqual(0.1);
      }
    });
  }
}
