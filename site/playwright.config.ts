import { defineConfig, devices } from '@playwright/test';

export default defineConfig({
  testDir: 'tests',
  fullyParallel: true,
  forbidOnly: !!process.env.CI,
  reporter: 'list',
  use: { baseURL: `http://localhost:${process.env.SITE_PORT}`, reducedMotion: 'reduce' },
  webServer: {
    command: 'npm run build && npm run preview -- --ignore-lock',
    // Fills in SITE_PORT. Asking a fixed port instead can hang for two minutes under WSL.
    wait: { stdout: /localhost:(?<site_port>\d+)/ },
  },
  projects: [
    {
      name: 'desktop',
      testIgnore: 'phone.spec.ts',
      use: { ...devices['Desktop Chrome'], viewport: { width: 1440, height: 900 }, permissions: ['clipboard-read', 'clipboard-write'] },
    },
    { name: 'phone', testMatch: ['page.spec.ts', 'phone.spec.ts'], use: devices['Pixel 7'] },
  ],
});
