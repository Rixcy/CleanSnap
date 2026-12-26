import { expect, test, type Page } from '@playwright/test';
import { grip, pinned, preview } from './helpers';

/** A quick swipe, still moving when the finger lifts. */
async function swipe(page: Page, from: { x: number; y: number }, to: { x: number; y: number }): Promise<void> {
  const client = await page.context().newCDPSession(page);
  const at = (t: number) => ({ x: from.x + (to.x - from.x) * t, y: from.y + (to.y - from.y) * t });
  await client.send('Input.dispatchTouchEvent', { type: 'touchStart', touchPoints: [at(0)] });
  for (let i = 1; i <= 8; i++) await client.send('Input.dispatchTouchEvent', { type: 'touchMove', touchPoints: [at(i / 8)] });
  await client.send('Input.dispatchTouchEvent', { type: 'touchEnd', touchPoints: [] });
}

test('a finger can capture, pin and cancel', async ({ page }) => {
  await page.goto('/');
  const button = page.getByRole('button', { name: 'Capture this page' });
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
  await swipe(page, { x: 60, y: 200 }, { x: 260, y: 360 });
  const scale = await page.evaluate(() => devicePixelRatio);
  await expect(preview(page).locator('.size')).toHaveText(`${Math.round(200 * scale)} × ${Math.round(160 * scale)}`);

  // Nothing on this part of the page takes a file, so the preview goes back and offers its pin.
  await swipe(page, await grip(preview(page)), { x: 120, y: 300 });
  await expect(preview(page).locator('.toast')).toHaveText('Tap the pin to keep it here');
  await expect(preview(page).getByRole('button', { name: 'Copy' })).toBeVisible();
  await preview(page).getByRole('button', { name: 'Pin to the screen' }).tap();
  const pin = pinned(page);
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

test('a quick swipe never costs the next tap, and the page still scrolls from the sample preview', async ({ page }) => {
  await page.goto('/');
  const button = page.getByRole('button', { name: 'Capture this page' });
  await button.tap();
  await swipe(page, { x: 60, y: 200 }, { x: 260, y: 360 });
  await expect(preview(page)).toBeVisible();
  const from = await grip(preview(page));
  await swipe(page, from, { x: from.x + 90, y: from.y });
  await expect(preview(page)).toHaveCount(0);
  await button.tap();
  await expect(page.getByRole('application', { name: 'Capture' })).toBeVisible();
  await page.getByRole('button', { name: 'Cancel' }).tap();

  const sample = page.locator('[data-stage] .card');
  await sample.scrollIntoViewIfNeeded();
  const [start, before] = [await grip(sample), await page.evaluate(() => scrollY)];
  await swipe(page, start, { x: start.x, y: start.y - 200 });
  await expect.poll(() => page.evaluate(() => scrollY)).toBeGreaterThan(before + 100);
  await expect(page.locator('.ghost')).toHaveCount(0);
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
