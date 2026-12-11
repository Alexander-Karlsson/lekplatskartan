import react from '@vitejs/plugin-react';
import { defineConfig } from 'vitest/config';

// Keep the browser origin in Google's redirect URI and in development email links.
const apiProxy = { target: 'http://localhost:5080', changeOrigin: false };

export default defineConfig({
  plugins: [react()],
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
