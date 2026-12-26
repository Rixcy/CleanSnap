// npm run artwork: draws the icons from the mark, then photographs the built page for the share image.
import { chromium } from '@playwright/test';
import { existsSync } from 'node:fs';
import { readFile, writeFile } from 'node:fs/promises';
import { extname, join } from 'node:path';
import { fileURLToPath } from 'node:url';
import sharp from 'sharp';

const root = fileURLToPath(new URL('..', import.meta.url));
const out = (name) => join(root, 'public', name);

const source = await readFile(join(root, 'src/components/Mark.astro'), 'utf8');
const shapes = source.slice(source.indexOf('>', source.indexOf('<svg')) + 1, source.indexOf('</svg>')).trim();
const mark = (body) => `<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 32 32" fill="none">\n  ${body}\n</svg>\n`;
const png = (body, size) => sharp(Buffer.from(mark(body)), { density: 72 * (size / 32) }).resize(size, size).png({ compressionLevel: 9 }).toBuffer();

// iOS rounds the corners itself, so its icon fills the square.
const square = shapes.replace(/<rect[^>]*>/, '<rect width="32" height="32" fill="#111827">');

/** Browsers accept a PNG inside an .ico, behind a 22-byte header. */
function ico(image, size) {
  const header = Buffer.alloc(22);
  header.writeUInt16LE(1, 2);
  header.writeUInt16LE(1, 4);
  header.writeUInt8(size, 6);
  header.writeUInt8(size, 7);
  header.writeUInt16LE(1, 10);
  header.writeUInt16LE(32, 12);
  header.writeUInt32LE(image.length, 14);
  header.writeUInt32LE(header.length, 18);
  return Buffer.concat([header, image]);
}

await Promise.all([
  writeFile(out('favicon.svg'), mark(shapes)),
  png(shapes, 32).then((image) => writeFile(out('favicon.ico'), ico(image, 32))),
  png(square, 180).then((image) => writeFile(out('apple-touch-icon.png'), image)),
  png(shapes, 192).then((image) => writeFile(out('icon-192.png'), image)),
  png(shapes, 512).then((image) => writeFile(out('icon-512.png'), image)),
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
await browser.close();
await sharp(photo).png({ palette: true, colours: 200, dither: 0, effort: 10 }).toFile(out('og.png'));
