import AxeBuilder from '@axe-core/playwright';
import { expect, type Locator, type Page } from '@playwright/test';
import sharp from 'sharp';

export interface Box {
  x: number;
  y: number;
  width: number;
  height: number;
}

/** Opens the page and waits for the capture around the headline, which means the scripts are ready. */
export async function open(page: Page): Promise<void> {
  await page.goto('/');
  await expect(page.locator('[data-rest] .loupe')).toBeVisible();
}

export async function drag(page: Page, from: { x: number; y: number }, to: { x: number; y: number }): Promise<void> {
  await page.mouse.move(from.x, from.y);
  await page.mouse.down();
  await page.mouse.move(to.x, to.y, { steps: 8 });
  await page.mouse.up();
}

/** The preview of the visitor's own capture, not the sample one further down the page. */
export const preview = (page: Page): Locator => page.locator('[data-live-cards] .card').last();

/** A pinned capture, or one that is open for a closer look. */
export const pinned = (page: Page): Locator => page.getByRole('group', { name: 'Pinned capture' });

/** A place on a preview to press, clear of its buttons. */
export async function grip(card: Locator): Promise<{ x: number; y: number }> {
  const { x, y, width } = (await card.boundingBox())!;
  return { x: x + width / 2, y: y + 14 };
}

/** Accessibility problems on the page as it stands. The pinned design is a picture, faded on purpose. */
export async function violations(page: Page): Promise<string[]> {
  const report = await new AxeBuilder({ page }).exclude('.design').analyze();
  return report.violations.map(({ id, nodes }) => `${id}: ${nodes.map(({ target }) => target.join(' ')).join(', ')}`);
}

/** The PNG inside a preview. */
export async function picture(card: Locator): Promise<Buffer> {
  const bytes = await card.locator('img').evaluate(async (image: HTMLImageElement) => {
    const file = await (await fetch(image.src)).arrayBuffer();
    return [...new Uint8Array(file)];
  });
  return Buffer.from(bytes);
}

/** What the browser itself says is on screen, without CleanSnap's own interface. */
export async function screen(page: Page, clip: Box, also = ''): Promise<Buffer> {
  const style = `[data-overlay] { visibility: hidden !important; } ${also}`;
  return page.screenshot({ clip, style });
}

/** The share of pixels that are clearly different, from 0 to 1. */
export async function difference(one: Buffer, two: Buffer): Promise<number> {
  const [a, b] = await Promise.all([one, two].map((image) => sharp(image).removeAlpha().raw().toBuffer({ resolveWithObject: true })));
  expect([a.info.width, a.info.height]).toEqual([b.info.width, b.info.height]);
  let different = 0;
  for (let i = 0; i < a.data.length; i += 3) {
    if ([0, 1, 2].some((part) => Math.abs(a.data[i + part] - b.data[i + part]) > 40)) different++;
  }
  return different / (a.data.length / 3);
}
