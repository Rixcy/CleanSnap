import { defineConfig } from 'astro/config';
import sitemap from '@astrojs/sitemap';

// Canonical links, the share image and the sitemap all need the public address.
if (process.env.npm_lifecycle_event === 'deploy' && !process.env.SITE_URL) {
  throw new Error('Set SITE_URL to the public address before deploying, for example SITE_URL=https://example.com');
}

export default defineConfig({
  site: process.env.SITE_URL || 'http://localhost:4321',
  integrations: [sitemap()],
  // Keep the spaces between words and inline tags.
  compressHTML: true,
  devToolbar: { enabled: false },
});
