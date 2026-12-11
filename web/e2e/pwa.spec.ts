import { randomUUID } from 'node:crypto';
import { expect, test } from '@playwright/test';
import { registerUser } from './accountHelpers';

const placePath = '/lekplats/vanersborg/plaskdammen-vanersborg';

test('serves an installable manifest and activates the service worker', async ({ page }) => {
  await page.goto('/');
  const manifestLink = page.locator('link[rel="manifest"]');
  await expect(manifestLink).toHaveCount(1);
  const manifestUrl = new URL((await manifestLink.getAttribute('href'))!, page.url());
  expect(manifestUrl.origin).toBe(new URL(page.url()).origin);
  const response = await page.request.get(manifestUrl.href);
  expect(response.ok()).toBe(true);
  expect(response.headers()['content-type']).toMatch(/application\/(manifest\+)?json/);
  const manifest = await response.json();
  expect(manifest).toMatchObject({
    name: 'Lekplatskartan', short_name: 'Lekplatskartan', lang: 'sv', start_url: '/', scope: '/',
    display: 'standalone', theme_color: expect.stringMatching(/^#[0-9a-f]{6}$/i),
    background_color: expect.stringMatching(/^#[0-9a-f]{6}$/i),
    icons: expect.arrayContaining([
      expect.objectContaining({ sizes: '192x192', purpose: 'any', type: 'image/png' }),
      expect.objectContaining({ sizes: '512x512', purpose: 'any', type: 'image/png' }),
      expect.objectContaining({ sizes: '512x512', purpose: 'maskable', type: 'image/png' }),
    ]),
  });
  for (const { src, sizes } of manifest.icons as { src: string; sizes: string }[]) {
    const iconUrl = new URL(src, manifestUrl);
    expect(iconUrl.origin).toBe(manifestUrl.origin);
    const icon = await page.request.get(iconUrl.href);
    expect(icon.ok()).toBe(true);
    expect(icon.headers()['content-type']).toBe('image/png');
    const png = await icon.body();
    expect(`${png.readUInt32BE(16)}x${png.readUInt32BE(20)}`).toBe(sizes);
  }
  await expect.poll(() => page.evaluate(() => navigator.serviceWorker.controller?.scriptURL)).toBe(
    new URL('/sw.js', page.url()).href,
  );
  const start = await page.request.get(new URL(manifest.start_url, manifestUrl).href);
  expect(start.ok()).toBe(true);
});

test('shows a viewed favorite and its place details after going offline', async ({ page, context }) => {
  await registerUser(page, `pwa-${randomUUID()}@example.test`, 'Offlinetestare');
  await page.goto(placePath);
  await expect.poll(() => page.evaluate(() => !!navigator.serviceWorker.controller)).toBe(true);
  await expect(page.getByRole('heading', { name: 'Plaskdammen' })).toBeVisible();
  await page.getByRole('button', { name: 'Spara som favorit' }).click();
  await expect(page.getByRole('button', { name: 'Ta bort favorit' })).toBeEnabled();

  await page.goto('/favoriter');
  const favorite = page.getByRole('link', { name: /Plaskdammen/ });
  await expect(favorite).toBeVisible();
  await context.setOffline(true);
  await page.reload();
  await expect(page.getByText('Du är offline – visar sparade platser')).toBeVisible();
  await expect(favorite).toBeVisible();
  await favorite.click();
  await expect(page.getByRole('heading', { name: 'Plaskdammen' })).toBeVisible();
  await page.reload();
  await expect(page.getByRole('heading', { name: 'Plaskdammen' })).toBeVisible();
});
