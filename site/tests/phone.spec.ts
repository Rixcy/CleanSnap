import { expect, test } from '@playwright/test';
import { preview } from './helpers';

test('a finger can capture, pin and cancel', async ({ page }) => {
  await page.goto('/');
  const button = page.getByRole('button', { name: 'Capture this page' });
  const client = await page.context().newCDPSession(page);
  const swipe = async (from: [number, number], to: [number, number]) => {
    const at = (t: number) => ({ x: from[0] + (to[0] - from[0]) * t, y: from[1] + (to[1] - from[1]) * t });
    await client.send('Input.dispatchTouchEvent', { type: 'touchStart', touchPoints: [at(0)] });
    for (let i = 1; i <= 8; i++) await client.send('Input.dispatchTouchEvent', { type: 'touchMove', touchPoints: [at(i / 8)] });
    await client.send('Input.dispatchTouchEvent', { type: 'touchEnd', touchPoints: [] });
  };

  await button.tap();
  await page.getByRole('button', { name: 'Cancel' }).tap();
  await expect(page.getByRole('application', { name: 'Capture' })).toBeHidden();

  await button.tap();
  await swipe([60, 200], [260, 360]);
  const scale = await page.evaluate(() => devicePixelRatio);
  await expect(preview(page).locator('.size')).toHaveText(`${Math.round(200 * scale)} × ${Math.round(160 * scale)}`);

  await expect(preview(page).getByRole('button', { name: 'Copy' })).toBeVisible();
  await preview(page).getByRole('button', { name: 'Pin to the screen' }).tap();
  await expect(page.getByRole('group', { name: 'Pinned capture' })).toBeVisible();
});
