import { readdir, readFile } from 'node:fs/promises';
import { join } from 'node:path';
import { expect, type Page } from '@playwright/test';

export const password = 'Lekplats!2026';

export async function login(page: Page, email: string) {
  await page.getByLabel('E-postadress').fill(email);
  await page.getByLabel('Lösenord', { exact: true }).fill(password);
  await page.getByRole('button', { name: 'Logga in', exact: true }).click();
}

export async function confirmEmail(page: Page, email: string) {
  const pickup = process.env.Email__PickupDirectory;
  if (!pickup) throw new Error('Set Email__PickupDirectory to the pickup folder used by the API.');
  let link: string | undefined;
  await expect.poll(async () => {
    for (const file of await readdir(pickup)) {
      if (!file.endsWith('.json')) continue;
      const mail = JSON.parse(await readFile(join(pickup, file), 'utf8')) as { email: string; link: string };
      if (mail.email === email) link = mail.link;
    }
    return link;
  }).toBeTruthy();
  await page.goto(link!);
  await expect(page.getByText('Din e-postadress är bekräftad.')).toBeVisible();
}

export async function registerUser(page: Page, email: string, name: string) {
  await page.goto('/registrera');
  await page.getByLabel('Visningsnamn').fill(name);
  await page.getByLabel('E-postadress').fill(email);
  await page.getByLabel('Nytt lösenord').fill(password);
  await page.getByLabel('Jag har fyllt 18 år').check();
  await page.getByLabel('Jag godkänner villkoren').check();
  await page.getByRole('button', { name: 'Skapa konto' }).click();
  await expect(page.getByText('Öppna länken i mejlet')).toBeVisible();
  await confirmEmail(page, email);
  await page.goto('/logga-in');
  await login(page, email);
  await expect(page.getByLabel(`Kontomeny för ${name}`)).toBeVisible();
}

export async function signInAsModerator(page: Page) {
  const email = process.env.Auth__AdminEmails__0;
  if (!email) throw new Error('Set Auth__AdminEmails__0 to the email used by the E2E administrator.');
  const name = 'Testmoderator';
  await page.goto('/logga-in');
  const response = page.waitForResponse(response => response.url().endsWith('/api/auth/login') && response.request().method() === 'POST');
  await login(page, email);
  const result = await response;
  if (result.status() === 401) {
    await registerUser(page, email, name);
  } else {
    expect(result.ok()).toBe(true);
    await expect(page.getByLabel(`Kontomeny för ${name}`)).toBeVisible();
  }
  await page.getByLabel(`Kontomeny för ${name}`).click();
  await page.getByRole('link', { name: 'Moderering', exact: true }).click();
}

export async function expandPlaceList(page: Page, isMobile: boolean | undefined) {
  if (isMobile) await page.getByRole('button', { name: 'Visa fler/färre lekplatser', expanded: false }).click();
}
