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

  const overlay = page.getByRole('application', { name: 'Capture' });
  await button.tap();
  await page.getByRole('button', { name: 'Cancel' }).tap();
  await expect(overlay).toBeHidden();

  // A tap cancels too, without pressing the download button under it.
  const download = (await page.getByRole('link', { name: 'Download for Windows' }).boundingBox())!;
  let left = false;
  page.on('request', (request) => (left ||= request.isNavigationRequest()));
  await button.tap();
  await expect(overlay).toBeVisible();
  await page.touchscreen.tap(download.x + download.width / 2, download.y + download.height / 2);
  await expect(overlay).toBeHidden();
  await page.waitForTimeout(500);
  expect(left).toBe(false);

  await button.tap();
  await swipe([60, 200], [260, 360]);
  const scale = await page.evaluate(() => devicePixelRatio);
  await expect(preview(page).locator('.size')).toHaveText(`${Math.round(200 * scale)} × ${Math.round(160 * scale)}`);

  await expect(preview(page).getByRole('button', { name: 'Copy' })).toBeVisible();
  await preview(page).getByRole('button', { name: 'Pin to the screen' }).tap();
  const pin = page.getByRole('group', { name: 'Pinned capture' });
  await expect(pin).toBeVisible();

  // The first tap on a pin shows its buttons. It doesn't press the one that was hidden there.
  const close = pin.getByRole('button', { name: 'Close pin' });
  const box = (await close.boundingBox())!;
  await pin.blur();
  await expect(pin.locator('.tools')).toHaveCSS('opacity', '0');
  await page.touchscreen.tap(box.x + box.width / 2, box.y + box.height / 2);
  await expect(pin.locator('.tools')).toHaveCSS('opacity', '1');
  await close.tap();
  await expect(pin).toHaveCount(0);
});

test('the pinned design zooms at the first tap, and closes without moving the page', async ({ page }) => {
  await page.goto('/');
  const pin = page.getByRole('group', { name: 'Pinned design' });
  await pin.scrollIntoViewIfNeeded();
  await pin.getByRole('button', { name: 'Zoom in' }).tap();
  await expect(pin.getByRole('button', { name: '120%' })).toBeVisible();
  const before = await page.evaluate(() => scrollY);
  await pin.getByRole('button', { name: 'Close pin' }).tap();
  await expect(pin).toHaveCount(0);
  expect(await page.evaluate(() => scrollY)).toBe(before);
});
