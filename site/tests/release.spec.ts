import { expect, test } from '@playwright/test';
import { LATEST, megabytes, readRelease } from '../src/lib/release';

const file = (name: string, size: number) => ({ name, size, browser_download_url: `https://github.com/Rixcy/CleanSnap/releases/download/v2.1.0/${name}` });
const answer = {
  tag_name: 'v2.1.0',
  html_url: 'https://github.com/Rixcy/CleanSnap/releases/tag/v2.1.0',
  assets: [file('CleanSnap-2.1.0-win-x64-portable.zip', 90 * 1024 ** 2), file('CleanSnap-Setup-2.1.0.exe', 80 * 1024 ** 2), file('SHA256SUMS.txt', 200)],
};

test('reads a release, and refuses one with a file missing', () => {
  const release = readRelease(answer)!;
  expect(release.version).toBe('2.1.0');
  expect(release.installer.name).toBe('CleanSnap-Setup-2.1.0.exe');
  expect(megabytes(release.portable.size)).toBe('90 MB');
  expect(readRelease({ ...answer, assets: answer.assets.slice(1) })).toBeNull();
  expect(readRelease({})).toBeNull();
});

test('reaching for a download gets the newest release', async ({ page }) => {
  await page.route(LATEST, (route) => route.fulfill({ json: answer, headers: { 'access-control-allow-origin': '*' } }));
  await page.goto('/');
  const button = page.getByRole('link', { name: 'Download for Windows' });
  await button.hover();
  await expect(button).toHaveAttribute('href', answer.assets[1].browser_download_url);
  await expect(page.getByRole('link', { name: /Portable ZIP 90 MB/ })).toHaveAttribute('href', answer.assets[0].browser_download_url);
  await expect(page.locator('[data-hero] .fine')).toContainText('Version 2.1.0, 80 MB.');
});
