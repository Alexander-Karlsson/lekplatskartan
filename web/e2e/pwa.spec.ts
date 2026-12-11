import { randomUUID } from 'node:crypto';
import { expect, test, type Page } from '@playwright/test';
import { favoritesCache, favoritesCacheKey, favoritesPath } from '../src/pwa/cache';
import { login, registerUser } from './accountHelpers';

const placePath = '/lekplats/vanersborg/plaskdammen-vanersborg';
const placeName = 'Plaskdammen';
const primaryName = 'Offlinetestare';

async function saveAndViewFavorite(page: Page) {
  const me = await page.request.get('/api/me');
  expect(me.ok()).toBe(true);
  const { id } = await me.json() as { id: string };
  await page.goto(placePath);
  await expect.poll(() => page.evaluate(() => !!navigator.serviceWorker.controller)).toBe(true);
  await expect(page.getByRole('heading', { name: placeName })).toBeVisible();
  await page.getByRole('button', { name: 'Spara som favorit' }).click();
  await expect(page.getByRole('button', { name: 'Ta bort favorit' })).toBeEnabled();

  await page.goto('/favoriter');
  await expect(page.getByRole('link', { name: /Plaskdammen/ })).toBeVisible();
  return id;
}

function cachedFavorites(page: Page, accountId: string) {
  const key = favoritesCacheKey(new URL(favoritesPath, page.url()).href, accountId);
  return page.evaluate(async ({ key, cacheName }) => {
    const response = await caches.match(key, { cacheName });
    return response ? await response.json() as { name: string }[] : null;
  }, { key, cacheName: favoritesCache });
}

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
  await registerUser(page, `pwa-${randomUUID()}@example.test`, primaryName);
  const accountId = await saveAndViewFavorite(page);
  await expect.poll(() => cachedFavorites(page, accountId)).toEqual([expect.objectContaining({ name: placeName })]);
  const favorite = page.getByRole('link', { name: /Plaskdammen/ });
  await context.setOffline(true);
  await page.reload();
  await expect(page.getByText('Du är offline – visar sparade platser')).toBeVisible();
  await expect(favorite).toBeVisible();
  await favorite.click();
  await expect(page.getByRole('heading', { name: 'Plaskdammen' })).toBeVisible();
  await page.reload();
  await expect(page.getByRole('heading', { name: 'Plaskdammen' })).toBeVisible();
});

test('deletes the previous favorites cache entry on logout and hides its favorites offline', async ({ page, context }) => {
  await registerUser(page, `pwa-${randomUUID()}@example.test`, primaryName);
  const accountId = await saveAndViewFavorite(page);
  await expect.poll(() => cachedFavorites(page, accountId)).toEqual([expect.objectContaining({ name: placeName })]);

  await page.getByLabel(`Kontomeny för ${primaryName}`).click();
  await page.getByRole('button', { name: 'Logga ut' }).click();
  await expect(page.getByRole('banner').getByRole('link', { name: 'Logga in' })).toBeVisible();
  await expect.poll(() => cachedFavorites(page, accountId)).toBeNull();

  await context.setOffline(true);
  await page.goto('/favoriter');
  await expect(page.getByText('Du är offline – visar sparade platser')).toBeVisible();
  await expect(page.getByText('Det finns ingen sparad favoritlista på den här enheten.')).toBeVisible();
  await expect(page.getByRole('link', { name: /Plaskdammen/ })).toHaveCount(0);
  expect(await cachedFavorites(page, accountId)).toBeNull();
});

test('deletes the previous favorites cache entry when signing directly into another account', async ({ page, context }) => {
  const secondEmail = `pwa-${randomUUID()}@example.test`;
  const secondName = 'Andra offlinetestaren';
  await registerUser(page, secondEmail, secondName);
  await registerUser(page, `pwa-${randomUUID()}@example.test`, primaryName);
  const previousAccountId = await saveAndViewFavorite(page);
  await expect.poll(() => cachedFavorites(page, previousAccountId)).toEqual([expect.objectContaining({ name: placeName })]);

  await page.goto('/logga-in?returnUrl=%2Ffavoriter');
  await expect(page.getByLabel(`Kontomeny för ${primaryName}`)).toBeVisible();
  await login(page, secondEmail);
  await expect(page.getByLabel(`Kontomeny för ${secondName}`)).toBeVisible();
  const emptyList = page.getByText('Du har inga sparade favoriter än.', { exact: false });
  await expect(emptyList).toBeVisible();
  const me = await page.request.get('/api/me');
  expect(me.ok()).toBe(true);
  const { id } = await me.json() as { id: string };
  await expect.poll(() => cachedFavorites(page, id)).toEqual([]);
  await expect.poll(() => cachedFavorites(page, previousAccountId)).toBeNull();

  await context.setOffline(true);
  await page.reload();
  await expect(page.getByText('Du är offline – visar sparade platser')).toBeVisible();
  await expect(emptyList).toBeVisible();
  await expect(page.getByRole('link', { name: /Plaskdammen/ })).toHaveCount(0);
  expect(await cachedFavorites(page, previousAccountId)).toBeNull();
});
