import { defineConfig, devices } from '@playwright/test';

const desktop = { ...devices['Desktop Chrome'], viewport: { width: 1440, height: 900 }, permissions: ['clipboard-read', 'clipboard-write'] };

/** Builds the site into a folder of its own and serves it. */
const serve = (folder: string, port: RegExp, env?: Record<string, string>) => ({
  command: `npm run build -- --outDir ${folder} && npm run preview -- --outDir ${folder} --ignore-lock`,
  // Fills in the port. Asking a fixed one instead can hang for two minutes under WSL.
  wait: { stdout: port },
  env,
});

export default defineConfig({
  testDir: 'tests',
  fullyParallel: true,
  forbidOnly: !!process.env.CI,
  reporter: 'list',
  use: { baseURL: `http://localhost:${process.env.SITE_PORT}`, reducedMotion: 'reduce' },
  webServer: [
    serve('dist', /localhost:(?<site_port>\d+)/),
    serve('node_modules/.cache/with-mac', /localhost:(?<mac_port>\d+)/, { NODE_OPTIONS: '--import=./tests/with-mac.mjs' }),
  ],
  projects: [
    { name: 'desktop', testIgnore: ['phone.spec.ts', 'mac.spec.ts'], use: desktop },
    { name: 'phone', testMatch: ['page.spec.ts', 'phone.spec.ts'], use: devices['Pixel 7'] },
    { name: 'with a Mac app', testMatch: ['page.spec.ts', 'mac.spec.ts'], use: { ...desktop, baseURL: `http://localhost:${process.env.MAC_PORT}` } },
  ],
});
