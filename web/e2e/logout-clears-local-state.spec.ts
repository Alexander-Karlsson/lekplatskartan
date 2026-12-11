import { randomUUID } from 'node:crypto';
import { expect, test, type BrowserContext, type Page } from '@playwright/test';
import { login, registerUser } from './accountHelpers';

const placePath = '/lekplats/vanersborg/plaskdammen-vanersborg';
const placeName = 'Plaskdammen';
const roundEmpty = 'Rundan är tom. Välj lekplatser från kartan eller bland dina favoriter.';

async function viewPlaceAndAddToRound(page: Page) {
  await page.goto(placePath);
  await expect.poll(() => page.evaluate(() => !!navigator.serviceWorker.controller)).toBe(true);
  await expect(page.getByRole('heading', { name: placeName })).toBeVisible();
  await expect.poll(() => page.evaluate(() => localStorage.getItem('lekplatskartan:recent-places'))).toContain(placeName);
  await page.getByRole('button', { name: 'Lägg till i runda' }).click();
  await page.getByRole('link', { name: 'Visa rundan' }).click();
  await expect(page.getByRole('heading', { name: 'Lekplatsrunda' })).toBeVisible();
  await expect(page.getByText(placeName)).toBeVisible();
}

async function expectPreviousAccountStateGone(page: Page, context: BrowserContext) {
  await expect(page.getByText(roundEmpty)).toBeVisible();
  await expect(page.getByText(placeName)).toHaveCount(0);
  await expect.poll(() => page.evaluate(() => ({
    recent: localStorage.getItem('lekplatskartan:recent-places'),
    round: localStorage.getItem('lekplatskartan:round'),
  }))).toEqual({ recent: null, round: null });

  await context.setOffline(true);
  await page.goto('/');
  await expect(page.getByText('Du är offline – visar sparade platser')).toBeVisible();
  await expect(page.getByRole('heading', { name: 'Senast visade' })).toBeVisible();
  await expect(page.getByText('Inga senast visade platser.')).toBeVisible();
  await expect(page.getByRole('link', { name: placeName })).toHaveCount(0);
}

test('hides the previous account recently viewed places and round after logout', async ({ page, context }) => {
  const name = 'Senasttestare';
  await registerUser(page, `local-${randomUUID()}@example.test`, name);
  await viewPlaceAndAddToRound(page);

  await page.getByLabel(`Kontomeny för ${name}`).click();
  await page.getByRole('button', { name: 'Logga ut' }).click();
  await expect(page.getByRole('banner').getByRole('link', { name: 'Logga in' })).toBeVisible();
  await page.goto('/runda');
  await expectPreviousAccountStateGone(page, context);
});

test('hides the previous account recently viewed places and round after an account switch', async ({ page, context }) => {
  const firstName = 'Senasttestare';
  const secondName = 'Andra senasttestaren';
  const secondEmail = `local-${randomUUID()}@example.test`;
  await registerUser(page, secondEmail, secondName);
  await registerUser(page, `local-${randomUUID()}@example.test`, firstName);
  await viewPlaceAndAddToRound(page);

  await page.goto('/logga-in?returnUrl=%2Frunda');
  await expect(page.getByLabel(`Kontomeny för ${firstName}`)).toBeVisible();
  await login(page, secondEmail);
  await expect(page.getByLabel(`Kontomeny för ${secondName}`)).toBeVisible();
  await expectPreviousAccountStateGone(page, context);
});
