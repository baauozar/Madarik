// Every page in the admin side menu opens with no server error and no JS/CSP errors.
import { test, expect } from '@playwright/test';
import { AUTH, env, watchConsole } from '../helpers.js';

test.use({ storageState: AUTH.admin });
test.skip(!env.adminEmail, 'E2E_ADMIN_EMAIL not set');

test('every admin sidebar page loads', async ({ page }) => {
  await page.goto('/admin');
  await expect(page).toHaveURL(/\/admin/);
  const hrefs = await page.locator('#workspaceNavLinks a[href^="/admin"]').evaluateAll((as) => [...new Set(as.map((a) => a.getAttribute('href')))]);
  expect(hrefs.length).toBeGreaterThan(8);

  for (const href of hrefs) {
    const watch = watchConsole(page);
    const res = await page.goto(href);
    expect(res?.status(), href).toBeLessThan(400);
    await expect(page.locator('main'), href).toBeVisible();
    await expect(page.locator('body'), href).not.toContainText('An unhandled exception');
    watch.assertClean();
  }
});

test('admin can open account security (2FA) page', async ({ page }) => {
  const res = await page.goto('/account/security');
  expect(res?.status()).toBe(200);
  // 2FA off: the setup step (current password); on: the turn-off form. The key itself never shows on a plain visit.
  await expect(page.locator('form[action="/account/security/setup"], form[action="/account/security/disable"]').first()).toBeVisible();
  await expect(page.locator('[data-2fa-key]')).toHaveCount(0);
});

test('admin search on users page does not error', async ({ page }) => {
  // The users page reads ?q= (the old probe used ?search=, which the page never read).
  const probe = "' OR 1=1--";
  const res = await page.goto(`/admin/users?q=${encodeURIComponent(probe)}`);
  expect(res?.status()).toBeLessThan(400);
  await expect(page.locator('input[name="q"]')).toHaveValue(probe);
});

test('the command palette is driven by the keyboard: arrows move, Enter opens the chosen link', async ({ page }) => {
  await page.goto('/admin');
  // The palette starts after the first frame: its ready marker says the shortcut is listened for.
  await expect(page.locator('#commandPaletteDialog[data-ready]')).toBeAttached();
  await page.keyboard.press('Control+KeyK');
  const input = page.locator('#commandPaletteSearchInput');
  await expect(input).toBeFocused();

  const options = page.locator('#commandPaletteResultsList [role="option"]');
  await expect(options.first()).toHaveAttribute('aria-selected', 'true');
  await input.press('ArrowDown');
  await expect(options.nth(1)).toHaveAttribute('aria-selected', 'true');
  await expect(input).toHaveAttribute('aria-activedescendant', await options.nth(1).getAttribute('id'));

  const href = await options.nth(1).locator('a').getAttribute('href');
  await input.press('Enter');
  await page.waitForURL((url) => url.pathname + url.search === href);
});

test('the ledger table fits its panel at desktop widths (no sideways scroll)', async ({ page }) => {
  for (const width of [1280, 1440, 1920]) {
    await page.setViewportSize({ width, height: 900 });
    await page.goto('/admin/auditandfinance');
    const table = page.locator('.table--ledger');
    expect(await table.count(), 'the seeded database has paid orders').toBeGreaterThan(0);
    const fits = await table.evaluate((t) => { const w = t.closest('.table-wrap'); return w.scrollWidth <= w.clientWidth; });
    expect(fits, `${width}px`).toBe(true);
  }
});

test('row actions sit in a menu; the confirm dialog hands focus back to More actions', async ({ page }) => {
  await page.setViewportSize({ width: 1440, height: 900 });
  await page.goto('/admin/courses');
  const more = page.locator('.table [popovertarget]').first();
  expect(await more.count(), 'the seeded database has courses').toBeGreaterThan(0);

  // No red button is on screen until a menu is open.
  await expect(page.locator('.table .btn--danger:visible')).toHaveCount(0);

  await more.focus();
  await page.keyboard.press('Enter');
  const menu = page.locator(`#${await more.getAttribute('popovertarget')}`);
  await expect(menu).toBeVisible();
  await page.keyboard.press('Tab');
  await expect(menu.locator('.menu__item:focus')).toHaveCount(1);

  // Escape closes the menu and focus goes back to its button.
  await page.keyboard.press('Escape');
  await expect(menu).toBeHidden();
  await expect(more).toBeFocused();

  // Delete asks first; cancelling returns focus to the same More actions button (the item itself is gone with the menu).
  await more.click();
  await menu.locator('.btn--danger').click();
  const confirm = page.locator('#globalConfirmDialog');
  await expect(confirm).toBeVisible();
  await confirm.locator('[data-dialog-close]').click();
  await expect(confirm).toBeHidden();
  await expect(more).toBeFocused();
});

test('phone tables keep a mixed Arabic and Latin value on one line, not split to both sides of the card', async ({ page }) => {
  await page.setViewportSize({ width: 390, height: 844 });
  for (const path of ['/admin/auditandfinance?culture=ar', '/admin/courses?culture=ar', '/admin/users?culture=ar']) {
    await page.goto(path);
    const cells = page.locator('.table td[data-label]');
    expect(await cells.count(), `${path} has stacked cells`).toBeGreaterThan(0);
    const result = await cells.evaluateAll((tds) => {
      const bad = [];
      for (const td of tds) {
        // A stacked cell is a block: its values are never flex items sent to opposite edges.
        const display = getComputedStyle(td).display;
        if (display === 'none') continue; // a cell the phone layout hides on purpose
        if (display !== 'block') bad.push(`display:${display}`);
        // The values of one cell (several <bdi> for mixed text) start on the same line when they are short enough to fit.
        const parts = [...td.querySelectorAll(':scope > bdi')];
        if (parts.length > 1 && td.textContent.length < 30) {
          const tops = parts.map((p) => Math.round(p.getBoundingClientRect().top));
          if (Math.max(...tops) - Math.min(...tops) > 4) bad.push(`split:${td.textContent.trim()}`);
        }
      }
      return bad;
    });
    expect(result, path).toEqual([]);
  }
});

test('on a phone every action button of every admin table sits inside the screen', async ({ page }) => {
  await page.goto('/admin');
  const adminHrefs = await page.locator('#workspaceNavLinks a[href^="/admin"]').evaluateAll((as) => [...new Set(as.map((a) => a.getAttribute('href')))]);
  // The instructor tables use the same row-menu rule; the admin account may open them too.
  const hrefs = [...adminHrefs, '/instructor/courses', '/instructor/announcements'];
  for (const width of [375, 390]) {
    await page.setViewportSize({ width, height: 844 });
    for (const href of hrefs) {
      await page.goto(href);
      const outside = await page.evaluate((w) => {
        const bad = [];
        for (const el of document.querySelectorAll('.table td.cell-actions a, .table td.cell-actions button, .table td.cell-actions summary')) {
          const r = el.getBoundingClientRect();
          if (r.width === 0 || r.height === 0) continue; // hidden (a closed menu's items)
          if (r.left < -0.5 || r.right > w + 0.5) bad.push(`${(el.textContent || el.getAttribute('aria-label') || '').trim().slice(0, 30)} ${Math.round(r.left)}-${Math.round(r.right)}`);
        }
        return bad;
      }, width);
      expect(outside, `${href} at ${width}px`).toEqual([]);
    }
  }
});

test('no dashboard page scrolls sideways at 375, 768 or 1024px, in English and Arabic', async ({ page }) => {
  await page.goto('/admin');
  const adminHrefs = await page.locator('#workspaceNavLinks a[href^="/admin"]').evaluateAll((as) => [...new Set(as.map((a) => a.getAttribute('href')))]);
  // The instructor desk is reachable by the admin account too.
  const instructorHrefs = ['/instructor', '/instructor/courses', '/instructor/curriculum', '/instructor/announcements', '/instructor/questions',
    '/instructor/submissions', '/instructor/analytics', '/instructor/enrollments', '/instructor/profile'];
  const bad = [];
  for (const culture of ['en', 'ar']) {
    for (const width of [375, 768, 1024]) {
      await page.setViewportSize({ width, height: 900 });
      for (const href of [...adminHrefs, ...instructorHrefs]) {
        await page.goto(`${href}${href.includes('?') ? '&' : '?'}culture=${culture}`);
        const over = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
        if (over > 0) bad.push(`${href} ${culture} ${width}px: +${over}px`);
      }
    }
  }
  expect(bad).toEqual([]);
});

test('the HTML editor preview shows only what the post will publish, in English and Arabic', async ({ page }) => {
  const html = '<h2>Heading</h2><p>Kept <strong>bold</strong> text</p><script>window.__ran = 1</script>'
    + '<img src="/missing.png" onerror="window.__ran = 1"><a href="javascript:alert(1)">bad link</a>'
    + '<a href="https://example.com/" rel="OPENER nofollow" target="_blank">new tab</a>';
  for (const culture of ['en', 'ar']) {
    const watch = watchConsole(page);
    await page.goto(`/admin/blog?culture=${culture}`);
    await page.locator('[data-dialog-open="modalNewBlogPost"]').click();
    const field = page.locator('#modalNewBlogPost textarea[name="contentHtmlAr"]');
    await expect(field).toHaveAttribute('data-editor-ready', '1');
    const editor = field.locator('xpath=..');
    const [write, preview] = [editor.locator('button[aria-pressed]').nth(0), editor.locator('button[aria-pressed]').nth(1)];
    const pane = editor.locator('.editor__preview');

    // Empty: the preview says so instead of showing a blank box.
    await preview.click();
    await expect(pane.locator('p')).toHaveCount(1);
    await expect(pane).not.toBeEmpty();

    await write.click();
    await field.fill(html);
    await preview.click();
    await expect(pane).toHaveAttribute('dir', 'rtl');
    await expect(pane.getByRole('heading', { name: 'Heading' })).toBeVisible();
    await expect(pane.locator('strong')).toHaveText('bold');
    await expect(pane.locator('script, img, [onerror]')).toHaveCount(0);
    await expect(pane.getByText('bad link')).not.toHaveAttribute('href', /.*/);
    await expect(pane.getByRole('link', { name: 'new tab' })).toHaveAttribute('rel', 'nofollow noopener noreferrer');
    expect(await page.evaluate(() => window.__ran)).toBeUndefined();
    watch.assertClean();
  }
});
