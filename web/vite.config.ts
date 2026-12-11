import { readFileSync } from 'node:fs';
import react from '@vitejs/plugin-react';
import { VitePWA } from 'vite-plugin-pwa';
import { defineConfig } from 'vitest/config';

// Keep the browser origin in Google's redirect URI and in development email links.
const apiProxy = { target: 'http://localhost:5080', changeOrigin: false };

const tokens = readFileSync(new URL('./src/styles/tokens.css', import.meta.url), 'utf8');
const backgroundColor = tokens.match(/--color-bg:\s*(#[\da-f]+);/i)?.[1];
const themeColor = tokens.match(/--color-accent-button:\s*(#[\da-f]+);/i)?.[1];
if (!backgroundColor || !themeColor) throw new Error('Missing PWA colors in tokens.css');

export default defineConfig({
  plugins: [react(), VitePWA({
    strategies: 'injectManifest',
    srcDir: 'src/pwa',
    filename: 'sw.ts',
    registerType: 'prompt',
    injectRegister: false,
    injectManifest: { globPatterns: ['**/*.{html,js,mjs,css,woff2,png,webmanifest}'] },
    manifest: {
      id: '/',
      name: 'Lekplatskartan',
      short_name: 'Lekplatskartan',
      lang: 'sv',
      description: 'Hitta och spara lekplatser i Sverige.',
      start_url: '/',
      scope: '/',
      display: 'standalone',
      theme_color: themeColor,
      background_color: backgroundColor,
      icons: [
        { src: '/icon-192.png', sizes: '192x192', type: 'image/png', purpose: 'any' },
        { src: '/icon-512.png', sizes: '512x512', type: 'image/png', purpose: 'any' },
        { src: '/icon-512-maskable.png', sizes: '512x512', type: 'image/png', purpose: 'maskable' },
      ],
    },
  })],
  build: {
    rolldownOptions: {
      preserveEntrySignatures: false,
      output: {
        strictExecutionOrder: true,
        codeSplitting: {
          groups: [
            { name: 'react', test: /\/node_modules\/(react|react-dom|react-router|scheduler)\//, priority: 2 },
            { name: 'query-i18n', test: /\/node_modules\/(@tanstack|i18next|react-i18next)\//, priority: 1 },
            {
              name: 'maplibre',
              test: /\/node_modules\/(maplibre-gl|react-map-gl|pmtiles|@protomaps|@maplibre|@vis\.gl)\//,
              includeDependenciesRecursively: false,
            },
          ],
        },
      },
    },
  },
  server: {
    proxy: {
      '/api': apiProxy,
      '/media': apiProxy,
      '/signin-google': apiProxy,
      '/health': apiProxy,
    },
  },
  test: {
    include: ['src/**/*.test.{ts,tsx}'],
    environment: 'jsdom',
    setupFiles: './src/test/setup.ts',
  },
});
