import { expect, test } from '@playwright/test';
import { violations } from './helpers';

test('has no accessibility violations', async ({ page }) => {
  await page.goto('/');
  expect(await violations(page)).toEqual([]);
});

test('loads without errors, and only from its own address', async ({ page, baseURL }) => {
  const problems: string[] = [];
  page.on('console', (message) => ['error', 'warning'].includes(message.type()) && problems.push(message.text()));
  page.on('pageerror', (error) => problems.push(String(error)));
  page.on('request', (request) => !/^(data|blob):/.test(request.url()) && !request.url().startsWith(baseURL!) && problems.push(request.url()));
  await page.goto('/', { waitUntil: 'networkidle' });
  expect(problems).toEqual([]);
});

test('fits every width, without scrolling sideways or cutting words off', async ({ page }) => {
  await page.goto('/');
  for (const width of [1440, 1024, 768, 390, 320, 1440]) {
    await page.setViewportSize({ width, height: 800 });
    const spill = () =>
      page.evaluate(() => {
        scrollTo(1000, 0);
        const { scrollWidth, clientWidth } = document.documentElement;
        const cut = [...document.querySelectorAll('h1, h2, h3, .lede, .button, td')].filter((element) => element.getBoundingClientRect().right > clientWidth);
        return { scrolled: scrollX, spare: scrollWidth - clientWidth, cut: cut.map((element) => element.textContent) };
      });
    await expect.poll(spill, `at ${width}px`).toEqual({ scrolled: 0, spare: 0, cut: [] });
  }
});

test('says everything without JavaScript, and shows no dead buttons', async ({ browser, baseURL }) => {
  const context = await browser.newContext({ javaScriptEnabled: false, baseURL });
  const page = await context.newPage();
  await page.goto('/');
  await expect(page.getByRole('heading', { level: 1 })).toBeVisible();
  await expect(page.getByRole('link', { name: 'Download for Windows' })).toHaveAttribute('href', /CleanSnap-Setup-.+\.exe$/);
  await expect(page.getByRole('table')).toHaveCount(4);
  await expect(page.locator('button:visible, input:visible')).toHaveCount(0);
  await context.close();
});

test('every link on the page and file in the head exists', async ({ page, request }) => {
  await page.goto('/');
  const links = await page.locator('a[href^="#"]').evaluateAll((all) => all.map((link) => link.getAttribute('href')!));
  for (const link of new Set(links)) await expect(page.locator(link)).toHaveCount(1);

  const files = await page.locator('head link[rel~="icon"], head link[rel="apple-touch-icon"], head link[rel="manifest"]').evaluateAll((all) =>
    all.map((link) => (link as HTMLLinkElement).href),
  );
  for (const file of [...files, '/og.png', '/icon-192.png', '/icon-512.png', '/robots.txt', '/sitemap-index.xml']) {
    expect((await request.get(file)).status(), file).toBe(200);
  }
});

test('a wrong address gets a page of its own', async ({ page }) => {
  const answer = await page.goto('/nothing-here');
  expect(answer!.status()).toBe(404);
  await page.getByRole('link', { name: 'Go to the CleanSnap home page' }).click();
  await expect(page).toHaveTitle(/free screenshots/);
});
