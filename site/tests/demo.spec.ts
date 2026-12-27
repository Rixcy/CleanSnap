import { readFile } from 'node:fs/promises';
import { expect, test } from '@playwright/test';
import { createTestHarness } from 'wrangler';

test('the README video answers the Apple player’s two-byte probe and seeks', async () => {
  const movie = await readFile('public/demo.mp4');
  const server = createTestHarness({ workers: [{ configPath: './wrangler.jsonc' }] });
  try {
    await server.listen();
    for (const [range, start, end] of [
      ['0-1', 0, 1],
      ['7-19', 7, 19],
      [`${movie.length - 11}-`, movie.length - 11, movie.length - 1],
      ['-5', movie.length - 5, movie.length - 1],
    ] as const) {
      const response = await server.fetch('/demo.mp4', { headers: { Range: `bytes=${range}` } });
      const bytes = Buffer.from(await response.arrayBuffer());
      expect(response.status).toBe(206);
      expect(response.headers.get('Content-Range')).toBe(`bytes ${start}-${end}/${movie.length}`);
      expect(bytes).toEqual(movie.subarray(start, end + 1));
    }
  } finally {
    await server.close();
  }
});
