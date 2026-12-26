import { expect, test } from '@playwright/test';
import { LATEST, megabytes, readRelease } from '../src/lib/release';
import { release } from './releases.mjs';

const answer = release('2.1.0');
const without = (file: RegExp) => ({ ...answer, assets: answer.assets.filter(({ name }) => !file.test(name)) });

test('reads a release with or without a Mac app, and refuses one with a Windows file missing', () => {
  const { version, installer, portable, mac } = readRelease(answer)!;
  expect([version, installer.name, mac!.name]).toEqual(['2.1.0', 'CleanSnap-Setup-2.1.0.exe', 'CleanSnap-2.1.0-macos-universal.zip']);
  expect([megabytes(portable.size), megabytes(mac!.size)]).toEqual(['90 MB', '2.3 MB']);
  expect(readRelease(without(/macos/))!.mac).toBeUndefined();
  expect(readRelease(without(/portable/))).toBeNull();
  expect(readRelease({})).toBeNull();
});

test('reaching for a download gets the newest release', async ({ page }) => {
  await page.route(LATEST, (route) => route.fulfill({ json: answer, headers: { 'access-control-allow-origin': '*' } }));
  await page.goto('/');
  const button = page.getByRole('link', { name: 'Download for Windows' });
  await button.hover();
  await expect(button).toHaveAttribute('href', /\/v2\.1\.0\/CleanSnap-Setup-2\.1\.0\.exe$/);
  await expect(page.getByRole('link', { name: 'Portable ZIP 90 MB' })).toHaveAttribute('href', /\/v2\.1\.0\/.+portable\.zip$/);
  await expect(page.locator('[data-hero] .fine:visible')).toContainText('Version 2.1.0, 80 MB.');
});
