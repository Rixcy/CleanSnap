import { devices, expect, test } from '@playwright/test';
import { LATEST } from '../src/lib/release';
import { release } from './releases.mjs';

// These run on a copy of the site built for a release that has a Mac app.

test('offers the Mac app beside the Windows one, and says what it leaves out', async ({ page }) => {
  await page.route(LATEST, (route) => route.fulfill({ json: release('2.1.0'), headers: { 'access-control-allow-origin': '*' } }));
  await page.goto('/');
  await expect(page.locator('[data-hero]')).toContainText('a free screenshot tool for Windows and Mac.');
  await expect(page.getByRole('link', { name: 'Download for Windows' })).toBeVisible();
  await expect(page.getByRole('link', { name: 'Download for Mac' })).toBeHidden();
  for (const limit of ['Only the Windows app does this.', 'The Mac app doesn’t record.', 'it can’t pick windows or record']) {
    await expect(page.locator('main')).toContainText(limit);
  }

  const button = page.getByRole('link', { name: 'Mac app 2.3 MB' });
  await expect(button).toHaveAttribute('href', /\/v2\.0\.0\/CleanSnap-2\.0\.0-macos-universal\.zip$/);
  await button.hover();
  await expect(button).toHaveAttribute('href', /\/v2\.1\.0\/CleanSnap-2\.1\.0-macos-universal\.zip$/);
});

test.describe('on a Mac', () => {
  test.use({ userAgent: devices['Desktop Safari'].userAgent });

  test('the first button leads to the Mac app', async ({ page }) => {
    await page.goto('/');
    await expect(page.getByRole('link', { name: 'Download for Windows' })).toBeHidden();
    await expect(page.locator('[data-hero] .fine:visible')).toHaveText('Version 2.0.0. macOS 14 or later. No account.');
    await page.getByRole('link', { name: 'Download for Mac' }).click();
    await expect(page.getByRole('link', { name: /Mac app/ })).toBeInViewport();
  });
});
