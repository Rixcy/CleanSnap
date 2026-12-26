// npm run artwork: draw the site and desktop icons, then capture the share image and Settings header.
import { chromium } from '@playwright/test';
import { existsSync } from 'node:fs';
import { readFile, writeFile } from 'node:fs/promises';
import { extname, join } from 'node:path';
import { fileURLToPath } from 'node:url';
import sharp from 'sharp';

const root = fileURLToPath(new URL('..', import.meta.url));
const out = (name) => join(root, 'public', name);
const desktop = (name) => join(root, '..', 'Assets', name);

const source = await readFile(join(root, 'src/components/Mark.astro'), 'utf8');
const shapes = source.slice(source.indexOf('>', source.indexOf('<svg')) + 1, source.indexOf('</svg>')).trim();
const mark = (body) => `<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 32 32" fill="none">\n  ${body}\n</svg>\n`;
const png = (body, size) => sharp(Buffer.from(mark(body)), { density: 72 * (size / 32) }).resize(size, size).png({ compressionLevel: 9 }).toBuffer();

// iOS rounds the corners itself, so its icon fills the square.
const square = shapes.replace(/<rect[^>]*>/, '<rect width="32" height="32" fill="#111827">');

/** Render each size from the SVG so the tray never has to shrink a desktop-sized bitmap. */
async function ico(sizes) {
  const images = await Promise.all(sizes.map((size) => png(shapes, size)));
  const header = Buffer.alloc(6 + 16 * sizes.length);
  header.writeUInt16LE(1, 2);
  header.writeUInt16LE(sizes.length, 4);
  let offset = header.length;
  images.forEach((image, i) => {
    const entry = 6 + 16 * i;
    const size = sizes[i] === 256 ? 0 : sizes[i]; // ICO encodes 256 as a zero byte.
    header.writeUInt8(size, entry);
    header.writeUInt8(size, entry + 1);
    header.writeUInt16LE(1, entry + 4);
    header.writeUInt16LE(32, entry + 6);
    header.writeUInt32LE(image.length, entry + 8);
    header.writeUInt32LE(offset, entry + 12);
    offset += image.length;
  });
  return Buffer.concat([header, ...images]);
}

const master = await png(shapes, 512);
await Promise.all([
  writeFile(out('favicon.svg'), mark(shapes)),
  ico([32]).then((image) => writeFile(out('favicon.ico'), image)),
  png(square, 180).then((image) => writeFile(out('apple-touch-icon.png'), image)),
  png(shapes, 192).then((image) => writeFile(out('icon-192.png'), image)),
  writeFile(out('icon-512.png'), master),
  writeFile(desktop('CleanSnap.png'), master),
  ico([16, 24, 32, 48, 64, 128, 256]).then((image) => writeFile(desktop('CleanSnap.ico'), image)),
]);

const types = { '.css': 'text/css', '.html': 'text/html', '.js': 'text/javascript', '.png': 'image/png', '.svg': 'image/svg+xml', '.woff2': 'font/woff2' };
const browser = await chromium.launch();
const page = await browser.newPage({ viewport: { width: 1200, height: 630 }, reducedMotion: 'reduce' });
await page.route('**/*', async (route) => {
  const { pathname } = new URL(route.request().url());
  const file = join(root, 'dist', pathname === '/' ? 'index.html' : pathname);
  if (!existsSync(file)) return route.fulfill({ status: 404 });
  return route.fulfill({ body: await readFile(file), contentType: types[extname(file)] ?? 'application/octet-stream' });
});
await page.goto('http://cleansnap.test/');
await page.addStyleTag({
  content: `
    nav, .actions, .fine, .hint, .for-mouse, .tray { display: none !important; }
    .hero { min-height: 630px !important; padding: 0 !important; }
    .hero::after { display: none; }
    .hero .bar { padding: 26px 56px; }
    .hero .brand { font-size: 30px; gap: 14px; }
    .hero .brand svg { width: 46px; height: 46px; }
    .hero .shot { margin: 34px 56px 0; padding: 34px 40px 36px; }
    .hero h1 { font-size: 122px; }
    .hero .lede { margin-top: 30px; font-size: 27px; font-weight: 600; }
    .hero .meadow { background-position-y: calc(100% + 150px); }
    .hero .sheep { --px: 3px; left: 1046px; bottom: 92px; }
  `,
});
await page.evaluate(() => dispatchEvent(new Event('resize')));
await page.waitForTimeout(1200);
const photo = await page.screenshot();

// Frame the sheep instead of the headline. Both desktop apps ship this same 2× strip.
await page.setViewportSize({ width: 1568, height: 240 });
await page.addStyleTag({
  content: `
    .hero .rest, .hero h1, .hero .lede, .hero .pill { display: none; }
    .hero { min-height: 100vh !important; }
    .hero .bar { height: 100vh; padding: 0 46px; background: linear-gradient(to right, #0b224bba, transparent 72%); }
    .hero .brand { font-size: 65px; gap: 23px; }
    .hero .brand svg { width: 94px; height: 94px; }
    .hero .meadow { --px: 3px; bottom: 0; background-position: -1240px -1484px; }
    .hero .meadow::before {
      content: ''; position: absolute; inset: 0;
      background: inherit; background-size: 1792px auto; background-position: center -340px;
      mask-image: linear-gradient(#000 14%, transparent 53%);
    }
    .hero .sheep { --px: 4px; left: 1216px; bottom: 60px; background-position: 40% 0; }
    .hero .shot { position: absolute; right: 128px; top: 40px; width: 288px; height: 160px; margin: 0; padding: 0; }
    .hero .frame { border-width: 3px; box-shadow: 0 0 0 2px #0b11209e, 0 0 0 100vw rgb(7 22 53 / 0.3); }
    .hero .handle { width: 14px; height: 14px; margin: -8.5px; border-width: 2px; border-radius: 3px; }
  `,
});
await page.evaluate(() => document.fonts.ready);
const header = await page.screenshot();
await browser.close();
const palette = { palette: true, colours: 200, dither: 0, effort: 10 };
await sharp(photo).png(palette).toFile(out('og.png'));
await sharp(header).png(palette).toFile(desktop('SettingsHeader.png'));
