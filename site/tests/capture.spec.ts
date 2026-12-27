import { expect, test } from '@playwright/test';
import { difference, drag, grip, open, picture, pinned, preview, screen, violations } from './helpers';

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
    // The development server quotes this page's own files like the last one.
    const extra = `<link rel="stylesheet" href="https://extension.test/a.css">
      <style>.extra { background: url("https://extension.test/b.svg"); --own: url('/og.png'); }</style>`;
    const html = (await answer.text()).replace('</head>', `${extra}</head>`).replace('<main>', '<img class="extra" src="https://extension.test/a.svg"><main>');
    return route.fulfill({ response: answer, body: html });
  });
  await open(page);
  await drag(page, { x: 200, y: 200 }, { x: 600, y: 440 });
  await expect(preview(page).locator('.size')).toHaveText('400 × 240');
});

test('the preview does not wait for a busy computer', async ({ page }) => {
  // Chrome puts these off until it has nothing else to do, for up to 7 seconds.
  await page.evaluate(() => {
    HTMLCanvasElement.prototype.toBlob = () => {};
    OffscreenCanvas.prototype.convertToBlob = () => new Promise(() => {});
  });
  await drag(page, { x: 200, y: 200 }, { x: 600, y: 440 });
  await expect(preview(page).locator('.size')).toHaveText('400 × 240');
});

test('a copied preview that newer ones push out leaves the others alone', async ({ page }) => {
  const cards = page.locator('[data-live-cards] .card');
  const take = async (width: number) => {
    await drag(page, { x: 200, y: 200 }, { x: 200 + width, y: 300 });
    await expect(preview(page).locator('.size')).toHaveText(`${width} × 100`);
  };
  for (const width of [110, 120, 130, 140]) await take(width);
  await cards.first().getByRole('button', { name: 'Copy' }).press('Enter');
  await take(150);
  await page.waitForTimeout(1200);
  await expect(cards.locator('.size')).toHaveText(['120 × 100', '130 × 100', '140 × 100', '150 × 100']);
  // Each one still has a place of its own in the pile.
  const tops = await cards.evaluateAll((all) => all.map((card) => Math.round(card.getBoundingClientRect().top)));
  await take(160);
  await expect(cards.locator('.size')).toHaveText(['130 × 100', '140 × 100', '150 × 100', '160 × 100']);
  await expect.poll(() => cards.evaluateAll((all) => all.map((card) => Math.round(card.getBoundingClientRect().top)))).toEqual(tops);
});

test('a tap of Space during a drag picks a window, and holding it moves the selection', async ({ page }) => {
  const overlay = page.getByRole('application', { name: 'Capture' });
  await page.mouse.move(200, 200);
  await page.mouse.down();
  await page.mouse.move(500, 400, { steps: 4 });
  await page.keyboard.down('Space');
  await page.mouse.move(600, 450, { steps: 4 });
  await page.keyboard.up('Space');
  await page.mouse.move(650, 500, { steps: 4 });
  // Moved by 100 × 50, then made 50 × 50 bigger.
  await expect(overlay.locator('.pill')).toHaveText('350 × 250');
  await page.keyboard.press('Space');
  await expect(overlay.locator('.hint')).toContainText('Click a window to capture');
  await page.mouse.up();
  await expect(overlay).toBeVisible();
  await page.mouse.click(650, 500);
  const hero = (await page.locator('[data-hero]').boundingBox())!;
  await expect(preview(page).locator('.size')).toHaveText(`${hero.width} × ${Math.round(hero.height)}`);
});

test('a Space that is still down after moving a selection does not scroll the page', async ({ page }) => {
  await page.mouse.move(200, 200);
  await page.mouse.down();
  await page.mouse.move(500, 400, { steps: 4 });
  await page.keyboard.down('Space');
  await page.mouse.move(600, 450, { steps: 4 });
  await page.mouse.up();
  for (let i = 0; i < 3; i++) await page.keyboard.down('Space');
  await expect(preview(page).locator('.size')).toHaveText('300 × 200');
  expect(await page.evaluate(() => scrollY)).toBe(0);
  await page.keyboard.up('Space');
  await page.keyboard.press('Space');
  await expect.poll(() => page.evaluate(() => scrollY)).toBeGreaterThan(300);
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
  await expect(preview(page).locator('.actions')).toHaveCSS('opacity', '1');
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

test('the keyboard is never left nowhere, or on a button that is off screen', async ({ page }) => {
  await page.evaluate(() => scrollTo(0, 1600));
  const button = page.locator('[data-tray]');
  await expect(button).toBeVisible();
  const take = async () => {
    await button.press('Enter');
    await page.keyboard.press('Enter');
    await expect(preview(page).getByRole('button', { name: 'Copy' })).toBeFocused();
  };
  await take();
  await preview(page).getByRole('button', { name: 'Dismiss' }).press('Enter');
  await expect(button).toBeFocused();

  await take();
  await preview(page).getByRole('button', { name: 'Pin to the screen' }).press('Enter');
  await expect(pinned(page)).toBeFocused();
  await expect(pinned(page)).toHaveCSS('outline-style', 'solid');
  await page.keyboard.press('Escape');
  await expect(button).toBeFocused();

  // In a low window the slider is out of view, so the page has to follow.
  await page.setViewportSize({ width: 800, height: 400 });
  await page.getByRole('group', { name: 'Pinned design' }).focus();
  await page.keyboard.press('Escape');
  const fade = page.getByRole('slider', { name: /Fade/ });
  await expect(fade).toBeFocused();
  await expect(fade).toBeInViewport();
});

test('holding Enter opens the capture and stops there', async ({ page }) => {
  const overlay = page.getByRole('application', { name: 'Capture' });
  const hold = async () => {
    for (let i = 0; i < 6; i++) await page.keyboard.down('Enter');
  };
  await page.getByRole('button', { name: 'Capture this page' }).focus();
  await hold();
  await expect(overlay).toBeVisible();
  // Nor does a mouse that gets nudged change what the arrow keys chose.
  await page.mouse.move(400, 300);
  await page.mouse.move(420, 320);
  await page.keyboard.up('Enter');
  await hold();
  await expect(preview(page).locator('.size')).toHaveText('864 × 540');
  await expect(preview(page).getByRole('button', { name: 'Copy' })).toBeFocused();
  await hold();
  await page.waitForTimeout(1200);
  await expect(preview(page)).toBeVisible();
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

test('a preview that is grabbed right after Copy stays, and its pin copies with Ctrl + C', async ({ page }) => {
  await drag(page, { x: 200, y: 200 }, { x: 500, y: 400 });
  const card = preview(page);
  await card.hover();
  await card.getByRole('button', { name: 'Copy' }).click();
  await expect(card.locator('.toast')).toHaveText('Copied to clipboard');
  const { x, y } = await grip(card);
  await page.keyboard.down('Control');
  await page.mouse.move(x, y);
  await page.mouse.down();
  await page.mouse.move(x - 350, y - 110, { steps: 4 });
  await page.waitForTimeout(1200);
  await expect(card).toBeVisible();
  await page.mouse.up();
  await page.keyboard.up('Control');

  const pin = pinned(page);
  await expect(pin).toBeFocused();
  await page.evaluate(() => navigator.clipboard.writeText('something else'));
  await page.keyboard.press('Control+c');
  await expect(pin.locator('.status')).toHaveText('Copied!');
  expect(await page.evaluate(async () => (await navigator.clipboard.read())[0].types)).toEqual(['image/png']);
});

test('says so when the browser has no clipboard', async ({ page }) => {
  await page.addInitScript(() => Object.defineProperty(navigator, 'clipboard', { value: undefined }));
  await open(page);
  await drag(page, { x: 200, y: 200 }, { x: 700, y: 500 });
  await preview(page).getByRole('button', { name: 'Copy' }).press('Enter');
  await expect(preview(page).locator('.toast')).toHaveText('Copying is blocked here. Save works.');
  await preview(page).getByRole('button', { name: 'Pin to the screen' }).press('Enter');
  const pin = pinned(page);
  await pin.getByRole('button', { name: 'Copy' }).press('Enter');
  await expect(pin.locator('.status')).toHaveText('Copying is blocked here');
});

test('a preview can be flicked away, pinned with Ctrl, or dropped into the chat', async ({ page }) => {
  const card = preview(page);
  const take = async () => {
    await drag(page, { x: 200, y: 200 }, { x: 500, y: 400 });
    await expect(card).toBeVisible();
    return grip(card);
  };

  const first = await take();
  await drag(page, first, { x: first.x + 90, y: first.y });
  await expect(card).toHaveCount(0);

  const second = await take();
  await page.keyboard.down('Control');
  await drag(page, second, { x: second.x - 400, y: second.y - 200 });
  await page.keyboard.up('Control');
  await expect(card).toHaveCount(0);
  await expect(pinned(page)).toBeFocused();
  await expect(pinned(page).getByRole('img')).toHaveAccessibleName('Your pinned capture, 300 by 200 pixels');
  await page.keyboard.press('Escape');
  await expect(pinned(page)).toHaveCount(0);

  await take();
  const chat = page.locator('[data-chat]');
  await chat.scrollIntoViewIfNeeded();
  // The preview moves up to make room for this button.
  await expect(page.locator('[data-tray]')).toBeVisible();
  const [third, target] = [await grip(card), (await chat.boundingBox())!];
  await drag(page, third, { x: target.x + 150, y: target.y + 200 });
  await expect(chat.getByAltText('Your capture')).toBeVisible();
  await expect(chat).toContainText('Is Brian in it?');
  await expect(card).toHaveCount(0);
});

test('a click opens a preview large and leaves it in its corner, and a double-click pins it', async ({ page }) => {
  const [card, pin] = [preview(page), pinned(page)];
  await drag(page, { x: 200, y: 200 }, { x: 320, y: 260 });
  await expect(card.locator('.size')).toHaveText('120 × 60');
  const { x, y } = await grip(card);
  const [before, thumbnail] = [(await card.boundingBox())!, (await card.locator('img').boundingBox())!];

  await page.mouse.click(x, y);
  await expect(pin).toBeFocused();
  // Only someone using the keyboard needs the ring.
  await expect(pin).toHaveCSS('outline-style', 'none');
  expect((await pin.locator('img').boundingBox())!.width).toBeCloseTo(thumbnail.width * 2, 0);
  expect(await card.boundingBox()).toEqual(before);

  // Another click uses the same one. The first has to be too old to make this a double-click.
  await page.waitForTimeout(400);
  await page.mouse.click(x, y);
  await expect(pin).toHaveCount(1);
  await page.keyboard.press('Escape');
  await expect(pin).toHaveCount(0);
  await expect(card).toBeVisible();

  await page.waitForTimeout(400);
  await page.mouse.dblclick(x, y);
  await expect(card).toHaveCount(0);
  await expect(pin).toHaveCount(1);
  await expect(pin).toBeFocused();
});

test('scrolling over a preview resizes that one, and never over another', async ({ page }) => {
  const cards = page.locator('[data-live-cards] .card');
  await drag(page, { x: 200, y: 200 }, { x: 500, y: 400 });
  await expect(cards).toHaveCount(1);
  await drag(page, { x: 200, y: 200 }, { x: 400, y: 400 });
  await expect(cards).toHaveCount(2);
  const [older, newest] = [cards.first(), cards.last()];
  const box = async (card = newest) => (await card.boundingBox())!;
  const [before, other] = [await box(), await box(older)];

  const { x, y } = await grip(newest);
  await page.mouse.move(x, y);
  await page.mouse.wheel(0, -100);
  await expect.poll(async () => (await box()).width).toBeCloseTo(before.width * 1.15, 0);
  expect((await box(older)).width).toBe(other.width);
  const after = await box();
  expect(after.x + after.width).toBeCloseTo(before.x + before.width, 0);
  expect(after.y + after.height).toBeCloseTo(before.y + before.height, 0);
  await expect(newest.locator('.actions')).toHaveCSS('opacity', '0');

  // As large as it goes, it is still all on screen, and the older one has moved out of its way.
  for (let i = 0; i < 12; i++) await page.mouse.wheel(0, -100);
  await expect.poll(async () => (await box()).width).toBeGreaterThan(before.width * 2);
  const [large, moved] = [await box(), await box(older)];
  expect(Math.min(large.x, large.y)).toBeGreaterThanOrEqual(0);
  expect(moved.x + moved.width <= large.x || moved.y + moved.height <= large.y).toBe(true);
  expect(await page.evaluate(() => scrollY)).toBe(0);

  // It shrinks towards its corner, so that is where the mouse has to be.
  await page.mouse.move(after.x + after.width - 40, after.y + after.height - 20);
  for (let i = 0; i < 20; i++) await page.mouse.wheel(0, 100);
  await expect.poll(async () => (await box()).width).toBeCloseTo(before.width * 0.75, 0);
});

test('the editor demo takes the background out and puts it back', async ({ page }) => {
  const editor = page.locator('[data-editor]');
  const picture = editor.getByAltText('A sheep on a green hill');
  await page.getByRole('button', { name: 'Remove the background' }).click();
  await expect(picture).toBeHidden();
  await expect(editor.getByText('JPEG 92%')).toBeHidden();
  await page.getByRole('button', { name: 'Restore the background' }).click();
  await expect(picture).toBeVisible();
  await expect(editor.getByText('JPEG 92%')).toBeVisible();
});

test('a file that nothing takes goes back to its corner, which says how to pin it', async ({ page }) => {
  const card = preview(page);
  await drag(page, { x: 200, y: 200 }, { x: 500, y: 400 });
  await expect(card).toBeVisible();
  const from = await grip(card);
  await page.mouse.move(from.x, from.y);
  await page.mouse.down();
  await page.mouse.move(700, 300, { steps: 6 });
  await expect(page.locator('.ghost')).toBeVisible();
  await expect(page.locator('h1')).toHaveCSS('cursor', 'no-drop');
  // Ctrl is too late now. The app decides in the first 8 pixels too.
  await page.keyboard.down('Control');
  await page.mouse.move(700, 310);
  await page.mouse.up();
  await page.keyboard.up('Control');
  await expect(card.locator('.toast')).toHaveText('Hold Ctrl to pin it here');
  await expect(page.locator('.ghost')).toHaveCount(0);
  await expect(page.locator('h1')).toHaveCSS('cursor', 'crosshair');
  await expect(pinned(page)).toHaveCount(0);

  await page.mouse.move(from.x, from.y);
  await page.mouse.down();
  await page.mouse.move(700, 300, { steps: 6 });
  await page.mouse.move(700, -40);
  await page.mouse.up();
  await expect(card.locator('.toast')).toHaveText('In the app, this drops the file there');
});

test('the capture, its preview and a pin have no accessibility violations', async ({ page }) => {
  await page.getByRole('button', { name: 'Capture this page' }).press('Enter');
  expect(await violations(page)).toEqual([]);
  await page.keyboard.press('Enter');
  await expect(preview(page)).toBeVisible();
  expect(await violations(page)).toEqual([]);
  await preview(page).getByRole('button', { name: 'Pin to the screen' }).press('Enter');
  await expect(pinned(page)).toBeFocused();
  expect(await violations(page)).toEqual([]);
});

test('the corner demos do what their buttons say', async ({ page }) => {
  const stage = page.locator('[data-stage]');
  await page.getByRole('button', { name: 'Drag it into an app' }).click();
  // An app that takes the file sends its preview away, and the demo brings another.
  await expect(stage.locator('.card')).toHaveCount(0);
  await expect(stage).toContainText('That’s Brian. He does this.');
  await expect(stage.locator('.card')).toHaveCount(1);

  const flick = page.getByRole('button', { name: 'Flick it at the edge' });
  await expect(flick).not.toHaveAttribute('aria-disabled', 'true');
  await flick.click();
  await expect(stage.locator('.card')).toHaveCount(0);
  await expect(stage.locator('.card')).toHaveCount(1);

  const corner = page.getByRole('radio', { name: 'Top left' });
  const sitsThere = async () => {
    const [card, area] = [await stage.locator('.card').boundingBox(), await stage.boundingBox()];
    expect(card!.x - area!.x).toBeCloseTo(22, 0);
    expect(card!.y - area!.y).toBeCloseTo(22, 0);
  };
  await corner.check();
  await expect(sitsThere).toPass();
  // The browser remembers what was ticked, and the preview has to agree with it.
  await page.goto('/nothing-here');
  await page.goBack();
  await expect(corner).toBeChecked();
  await expect(sitsThere).toPass({ timeout: 2000 });
});

test('the drag demo still lands when the page scrolls on the way', async ({ page }) => {
  const stage = page.locator('[data-stage]');
  await stage.scrollIntoViewIfNeeded();
  await page.evaluate(() => scrollBy(0, 200));
  await page.emulateMedia({ reducedMotion: 'no-preference' });
  await page.getByRole('button', { name: 'Drag it into an app' }).click();
  await expect(page.locator('.ghost')).toBeVisible();
  await page.mouse.wheel(0, -300);
  await expect(stage).toContainText('That’s Brian. He does this.');
});

test('a double-click on a window takes one picture', async ({ page }) => {
  await page.getByRole('button', { name: /called Where Brian has been/ }).dblclick({ position: { x: 30, y: 60 } });
  await expect(preview(page)).toBeVisible();
  await page.waitForTimeout(600);
  await expect(page.locator('[data-live-cards] .card')).toHaveCount(1);
});

test('the magnifier reads the top of the page after opening further down', async ({ page }) => {
  const color = page.locator('[data-rest] .loupe b');
  await page.mouse.move(1000, 200);
  await expect(color).toHaveText(/#(?!000000)/);
  const before = await color.textContent();

  await page.goto('about:blank');
  await page.goto('/#download');
  // It takes its picture while the page is down there.
  await expect(color).toHaveText(/#(?!000000)/);
  expect(await page.evaluate(() => scrollY)).toBeGreaterThan(1000);
  await expect(async () => {
    await page.evaluate(() => scrollTo(0, 0));
    await expect(page.locator('[data-hero]')).toHaveAttribute('data-framed', { timeout: 200 });
  }).toPass();
  await page.mouse.move(1000, 201);
  await page.mouse.move(1000, 200);
  await expect(color).toHaveText(before!);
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
