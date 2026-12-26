import { expect, test } from '@playwright/test';
import { difference, drag, open, picture, preview, screen, violations } from './helpers';

test.beforeEach(({ page }) => open(page));

test('a drag captures exactly what is on screen', async ({ page }) => {
  const box = { x: 160, y: 120, width: 900, height: 420 };
  const real = await screen(page, box);
  await drag(page, box, { x: box.x + box.width, y: box.y + box.height });
  await expect(preview(page).locator('.size')).toHaveText('900 × 420');
  expect(await difference(await picture(preview(page)), real)).toBeLessThan(0.01);
});

test('a pin shows up in the next capture', async ({ page }) => {
  await drag(page, { x: 200, y: 200 }, { x: 600, y: 440 });
  await preview(page).getByRole('button', { name: 'Pin to the screen' }).press('Enter');
  await page.getByRole('group', { name: 'Pinned capture' }).blur();
  await page.mouse.move(5, 5);
  await expect(preview(page)).toHaveCount(0);
  const box = { x: 400, y: 260, width: 640, height: 380 };
  await expect(page.locator('.layer .status')).toBeHidden();
  await expect(page.locator('.layer .tools')).toHaveCSS('opacity', '0');
  const real = await screen(page, box);
  await page.locator('[data-hero] [data-capture]').click();
  await drag(page, box, { x: box.x + box.width, y: box.y + box.height });
  await expect(preview(page).locator('.size')).toHaveText('640 × 380');
  expect(await difference(await picture(preview(page)), real)).toBeLessThan(0.01);
});

test('a failed download spoils one capture, not the ones after it', async ({ page }) => {
  let down = true;
  await page.route('**/*.png', (route) => (down ? route.abort() : route.continue()));
  await page.reload();
  await page.getByRole('button', { name: 'Capture this page' }).click();
  await expect(page.locator('[data-notice]')).toHaveText(/couldn’t take that picture/);
  down = false;
  await drag(page, { x: 200, y: 200 }, { x: 600, y: 440 });
  await expect(preview(page).locator('.size')).toHaveText('400 × 240');
});

test('still works on a page that a translator or an extension has added files to', async ({ page }) => {
  // Neither file may be read by the page, only shown.
  await page.route('https://extension.test/**', (route) => {
    const [contentType, body] = route.request().url().endsWith('.css')
      ? ['text/css', '.extra { position: absolute; }']
      : ['image/svg+xml', '<svg xmlns="http://www.w3.org/2000/svg" width="9" height="9"/>'];
    return route.fulfill({ contentType, body });
  });
  await page.route('/', async (route) => {
    const answer = await route.fetch();
    const extra =
      '<link rel="stylesheet" href="https://extension.test/a.css"><style>.extra { background: url("https://extension.test/b.svg"); }</style>';
    const html = (await answer.text()).replace('</head>', `${extra}</head>`).replace('<main>', '<img class="extra" src="https://extension.test/a.svg"><main>');
    return route.fulfill({ response: answer, body: html });
  });
  await open(page);
  await drag(page, { x: 200, y: 200 }, { x: 600, y: 440 });
  await expect(preview(page).locator('.size')).toHaveText('400 × 240');
});

test('Escape cancels and puts the first capture back', async ({ page }) => {
  await page.mouse.move(300, 300);
  await page.mouse.down();
  await page.mouse.move(600, 500, { steps: 4 });
  await expect(page.getByRole('application', { name: 'Capture' })).toBeVisible();
  await page.keyboard.press('Escape');
  await page.mouse.up();
  await expect(page.getByRole('application', { name: 'Capture' })).toBeHidden();
  await expect(page.locator('[data-hero]')).toHaveAttribute('data-framed');
  await expect(preview(page)).toHaveCount(0);
});

test('Space picks a window, with the part behind another one', async ({ page }) => {
  const notes = page.locator('.window.notes');
  await notes.scrollIntoViewIfNeeded();
  await page.evaluate(() => scrollBy(0, 200));
  await page.locator('[data-tray]').click();
  await page.keyboard.press('Space');
  const box = (await notes.boundingBox())!;
  await page.mouse.move(box.x + 40, box.y + 60);
  await page.mouse.click(box.x + 40, box.y + 60);
  await expect(preview(page).locator('.size')).toHaveText(`${Math.round(box.width)} × ${Math.round(box.height)}`);

  // Letters land on a different fraction of a pixel, so their edges may differ. The other window covers a third.
  const real = await screen(page, box, '.photo { visibility: hidden; } section { background: #fff !important; } .window { box-shadow: none !important; }');
  expect(await difference(await picture(preview(page)), real)).toBeLessThan(0.08);
});

test('works from the keyboard alone', async ({ page }) => {
  const button = page.getByRole('button', { name: 'Capture this page' });
  await button.focus();
  await page.keyboard.press('Enter');
  for (let i = 0; i < 5; i++) await page.keyboard.press('Shift+ArrowLeft');
  await page.keyboard.press('Enter');
  await expect(preview(page).locator('.size')).toHaveText('814 × 540');

  const copy = preview(page).getByRole('button', { name: 'Copy' });
  await expect(copy).toBeFocused();
  await page.keyboard.press('Enter');
  await expect(preview(page)).toHaveCount(0);
  await expect(button).toBeFocused();
  const copied = await page.evaluate(async () => {
    const [item] = await navigator.clipboard.read();
    const image = await createImageBitmap(await item.getType('image/png'));
    return [image.width, image.height];
  });
  expect(copied).toEqual([814, 540]);
});

test('Alt + click copies and keeps the preview, and Save names the file as the app does', async ({ page }) => {
  await drag(page, { x: 200, y: 200 }, { x: 500, y: 400 });
  const card = preview(page);
  await card.hover();
  await card.getByRole('button', { name: 'Copy' }).click({ modifiers: ['Alt'] });
  await expect(card.locator('.toast')).toHaveText('Copied to clipboard');
  await page.waitForTimeout(1200);
  await expect(card).toBeVisible();

  const download = page.waitForEvent('download');
  await card.getByRole('button', { name: 'Save' }).click();
  expect((await download).suggestedFilename()).toMatch(/^CleanSnap \d{4}-\d\d-\d\d at \d\d\.\d\d\.\d\d\.png$/);
});

test('says so when the browser has no clipboard', async ({ page }) => {
  await page.addInitScript(() => Object.defineProperty(navigator, 'clipboard', { value: undefined }));
  await open(page);
  await drag(page, { x: 200, y: 200 }, { x: 700, y: 500 });
  await preview(page).getByRole('button', { name: 'Copy' }).press('Enter');
  await expect(preview(page).locator('.toast')).toHaveText('Copying is blocked here. Save works.');
  await preview(page).getByRole('button', { name: 'Pin to the screen' }).press('Enter');
  const pin = page.getByRole('group', { name: 'Pinned capture' });
  await pin.getByRole('button', { name: 'Copy' }).press('Enter');
  await expect(pin.locator('.status')).toHaveText('Copying is blocked here');
});

test('a preview can be flicked away, dragged out as a pin, or dropped into the chat', async ({ page }) => {
  const box = () => preview(page).boundingBox().then((area) => ({ x: area!.x + area!.width / 2, y: area!.y + 20 }));

  await drag(page, { x: 200, y: 200 }, { x: 500, y: 400 });
  await expect(preview(page)).toBeVisible();
  const first = await box();
  await drag(page, first, { x: first.x + 90, y: first.y });
  await expect(preview(page)).toHaveCount(0);

  await drag(page, { x: 200, y: 200 }, { x: 500, y: 400 });
  await expect(preview(page)).toBeVisible();
  const second = await box();
  await drag(page, second, { x: second.x - 400, y: second.y - 200 });
  const pin = page.getByRole('group', { name: 'Pinned capture' });
  await expect(pin).toBeFocused();
  await expect(pin.getByRole('img')).toHaveAccessibleName('Your pinned capture, 300 by 200 pixels');
  await page.keyboard.press('Escape');
  await expect(pin).toHaveCount(0);

  await drag(page, { x: 200, y: 200 }, { x: 500, y: 400 });
  await expect(preview(page)).toBeVisible();
  const chat = page.locator('[data-chat]');
  await chat.scrollIntoViewIfNeeded();
  // The preview moves up to make room for this button.
  await expect(page.locator('[data-tray]')).toBeVisible();
  const [third, target] = [await box(), (await chat.boundingBox())!];
  await page.keyboard.down('Control');
  await drag(page, third, { x: target.x + 150, y: target.y + 200 });
  await page.keyboard.up('Control');
  await expect(chat.getByAltText('Your capture')).toBeVisible();
  await expect(chat).toContainText('Is Brian in it?');
});

test('the capture, its preview and a pin have no accessibility violations', async ({ page }) => {
  await page.getByRole('button', { name: 'Capture this page' }).press('Enter');
  expect(await violations(page)).toEqual([]);
  await page.keyboard.press('Enter');
  await expect(preview(page)).toBeVisible();
  expect(await violations(page)).toEqual([]);
  await preview(page).getByRole('button', { name: 'Pin to the screen' }).press('Enter');
  await expect(page.getByRole('group', { name: 'Pinned capture' })).toBeFocused();
  expect(await violations(page)).toEqual([]);
});

test('the corner demos do what their buttons say', async ({ page }) => {
  const stage = page.locator('[data-stage]');
  await page.getByRole('button', { name: 'Hold Ctrl and drag it' }).click();
  await expect(stage).toContainText('That’s Brian. He does this.');

  const flick = page.getByRole('button', { name: 'Flick it at the edge' });
  await expect(flick).not.toHaveAttribute('aria-disabled', 'true');
  await flick.click();
  await expect(stage.locator('.card')).toHaveCount(0);
  await expect(stage.locator('.card')).toHaveCount(1);

  await page.getByRole('radio', { name: 'Top left' }).check();
  await expect(async () => {
    const [card, area] = [await stage.locator('.card').boundingBox(), await stage.boundingBox()];
    expect(card!.x - area!.x).toBeCloseTo(22, 0);
    expect(card!.y - area!.y).toBeCloseTo(22, 0);
  }).toPass();
});

test('a preview never covers the download button or the floating Capture button', async ({ page }) => {
  const card = preview(page);
  const covers = async (selector: string) => {
    const [one, two] = [(await card.boundingBox())!, (await page.locator(selector).first().boundingBox())!];
    return one.x < two.x + two.width && two.x < one.x + one.width && one.y < two.y + two.height && two.y < one.y + one.height;
  };
  // 1080p at 150% and 125%, and a 768p laptop, with the browser's own bars taken off.
  for (const [width, height] of [[1280, 593], [1536, 730], [1366, 650]]) {
    await page.setViewportSize({ width, height });
    await open(page);
    await drag(page, { x: width - 400, y: 100 }, { x: width - 60, y: height - 60 });
    await expect(card).toBeVisible();
    expect(await covers('[data-download]'), `at ${width} × ${height}`).toBe(false);
  }
  await page.evaluate(() => scrollTo(0, 1600));
  await expect(page.locator('[data-tray]')).toBeVisible();
  await expect.poll(() => covers('[data-tray]')).toBe(false);
});

test('the pinned design zooms and fades', async ({ page }) => {
  const pin = page.getByRole('group', { name: 'Pinned design' });
  const [fade, zoom] = [page.getByRole('slider', { name: /Fade/ }), page.getByRole('slider', { name: /Zoom/ })];
  await fade.fill('100');
  await expect(pin.locator('.view')).toHaveCSS('opacity', '1');
  await pin.hover();
  await page.mouse.move(...(await pin.boundingBox().then((area) => [area!.x + 90, area!.y + 90] as const)));
  await page.mouse.wheel(0, -100);
  await expect(zoom).toHaveValue('115');
  await page.keyboard.down('Shift');
  await page.mouse.wheel(0, 100);
  await page.keyboard.up('Shift');
  await expect(fade).toHaveValue('92');
  await pin.focus();
  await page.keyboard.press('0');
  await expect(zoom).toHaveValue('100');
});
