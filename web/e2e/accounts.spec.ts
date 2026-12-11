import { randomUUID } from 'node:crypto';
import { readdir, readFile } from 'node:fs/promises';
import { join } from 'node:path';
import { expect, test, type Page } from '@playwright/test';

const password = 'Lekplats!2026';

async function login(page: Page, email: string) {
  await page.getByLabel('E-postadress').fill(email);
  await page.getByLabel('Lösenord', { exact: true }).fill(password);
  await page.getByRole('button', { name: 'Logga in', exact: true }).click();
}

async function confirmEmail(page: Page, email: string) {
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

test('registers, saves a favorite, votes, reviews, exports data and deletes the account', async ({ page }) => {
  const email = `e2e-${randomUUID()}@example.test`;
  await page.goto('/registrera');
  await page.getByLabel('Visningsnamn').fill('Testförälder');
  await page.getByLabel('E-postadress').fill(email);
  await page.getByLabel('Nytt lösenord').fill(password);
  await page.getByLabel('Jag har fyllt 18 år').check();
  await page.getByLabel('Jag godkänner villkoren').check();
  await page.getByRole('button', { name: 'Skapa konto' }).click();
  await expect(page.getByText('Öppna länken i mejlet')).toBeVisible();
  await confirmEmail(page, email);

  await page.goto('/logga-in');
  await expect(page.getByRole('button', { name: 'Fortsätt med Google' })).toBeDisabled();
  await expect(page.getByText('Google-inloggning är inte konfigurerad ännu')).toBeVisible();
  await login(page, email);
  const menu = page.getByLabel('Kontomeny för Testförälder');
  await expect(menu).toBeVisible();
  await page.getByRole('button', { name: /Plaskdammen/ }).click();
  await page.getByRole('button', { name: 'Spara som favorit' }).click();
  await expect(page.getByRole('button', { name: 'Ta bort favorit' })).toHaveAttribute('aria-pressed', 'true');
  await expect(page.getByRole('button', { name: 'Ta bort favorit' })).toBeEnabled();

  await menu.click();
  await page.getByRole('link', { name: 'Mina favoriter' }).click();
  await expect(page.getByRole('link', { name: /Plaskdammen/ })).toBeVisible();
  await menu.click();
  await page.getByRole('button', { name: 'Logga ut' }).click();
  await expect(page.getByRole('navigation', { name: 'Profil' }).getByRole('link', { name: 'Logga in', exact: true }))
    .toBeVisible();

  await page.goto('/logga-in?returnUrl=%2Ffavoriter');
  await login(page, email);
  await expect(page).toHaveURL(/\/favoriter$/);
  await page.getByRole('link', { name: /Plaskdammen/ }).click();
  await expect(page).toHaveURL(/\/lekplats\/[^/]+\/plaskdammen/);
  await expect(page.getByRole('heading', { name: 'Plaskdammen' })).toBeVisible();

  const votes = page.getByRole('group', { name: 'Inhägnad' });
  const row = page.getByRole('listitem').filter({ has: votes });
  const consensus = row.getByText(/^Enligt användare:/);
  await expect(consensus).toHaveText(/Enligt användare: \d+ av \d+ bekräftar/u);
  const [, yes, answered] = (await consensus.innerText()).match(/(\d+) av (\d+)/u)!;
  await votes.getByRole('button', { name: 'Ja' }).click();
  await expect(votes.getByRole('button', { name: 'Ja' })).toHaveAttribute('aria-pressed', 'true');
  await expect(consensus).toHaveText(`Enligt användare: ${Number(yes) + 1} av ${Number(answered) + 1} bekräftar`);

  const reviews = page.getByRole('region', { name: 'Recensioner' });
  const review = 'Bra vattenlek för hela familjen.';
  await reviews.getByRole('button', { name: 'Skriv recension' }).click();
  await reviews.getByRole('radio', { name: '3 stjärnor' }).press('ArrowRight');
  await expect(reviews.getByRole('radio', { name: '4 stjärnor' })).toBeChecked();
  await reviews.getByLabel('Din recension').fill(review);
  await reviews.getByRole('button', { name: 'Spara recension' }).click();
  await expect(reviews.getByText(review, { exact: true })).toBeVisible();
  await expect(reviews.getByRole('button', { name: 'Redigera din recension' })).toBeVisible();
  await expect(reviews.getByRole('button', { name: 'Skriv recension' })).toHaveCount(0);
  await page.reload();
  await expect(reviews.getByText(review, { exact: true })).toBeVisible();
  await reviews.getByRole('button', { name: 'Redigera din recension' }).click();
  await expect(reviews.getByLabel('Din recension')).toHaveValue(review);
  await reviews.getByRole('button', { name: 'Avbryt' }).click();

  await menu.click();
  await page.getByRole('link', { name: 'Profil', exact: true }).click();
  const download = page.waitForEvent('download');
  await page.getByRole('link', { name: 'Ladda ner mina data' }).click();
  const file = await download;
  expect(file.suggestedFilename()).toBe('lekplatskartan-mina-data.json');
  const data = JSON.parse(await readFile(await file.path(), 'utf8'));
  expect(data.profile.email).toBe(email);
  expect(data.favorites).toContainEqual(expect.objectContaining({ name: 'Plaskdammen' }));
  expect(data.tagVotes).toContainEqual(expect.objectContaining({ tagKey: 'fenced', value: 'yes' }));
  expect(data.reviews).toContainEqual(expect.objectContaining({ text: review, rating: 4 }));

  await page.getByRole('button', { name: 'Radera konto' }).click();
  const dialog = page.getByRole('dialog', { name: 'Radera konto' });
  await dialog.getByLabel('Nuvarande lösenord').fill(password);
  await dialog.getByRole('button', { name: 'Radera konto' }).click();
  await expect(page.getByText('Ditt konto har raderats.')).toBeVisible();
  expect((await page.request.get('/api/me')).status()).toBe(401);
  await login(page, email);
  await expect(page.getByRole('alert')).toHaveText('E-postadressen eller lösenordet är fel.');
});

test.describe('server-rendered place metadata', () => {
  test.use({ javaScriptEnabled: false });

  test('serves the title and absolute canonical on direct navigation', async ({ page }) => {
    const path = '/lekplats/vanersborg/plaskdammen-vanersborg';
    const origin = process.env.Site__BaseUrl ?? 'http://localhost:8080';
    const response = await page.goto(path + '?tags=fenced');
    expect(response?.status()).toBe(200);
    await expect(page).toHaveTitle('Plaskdammen i Vänersborg | Lekplatskartan');
    await expect(page.locator('link[rel="canonical"]')).toHaveAttribute('href', new URL(path, origin).href);
    await expect(page.getByRole('heading', { name: 'Plaskdammen' })).toBeVisible();
  });
});

test('renders OpenFreeMap tiles under the production SPA CSP', async ({ page }) => {
  const violations: string[] = [];
  await page.exposeFunction('reportCspViolation', (violation: string) => violations.push(violation));
  await page.addInitScript(() => {
    const report = (window as Window & { reportCspViolation?: (message: string) => void }).reportCspViolation;
    document.addEventListener('securitypolicyviolation', event => report?.(`${event.effectiveDirective} ${event.blockedURI}`));
  });
  const tile = page.waitForResponse(response => response.ok() && response.url().startsWith('https://') &&
    new URL(response.url()).hostname.endsWith('.openfreemap.org') && /\/(?:\d+\/){2}\d+\.pbf(?:\?|$)/u.test(response.url()));
  const navigation = await page.goto('/');
  const csp = navigation?.headers()['content-security-policy'];
  expect(csp).toMatch(/script-src 'self' 'sha256-[^']+';/);
  expect(csp).toContain("frame-ancestors 'none'");
  await expect(page.locator('canvas.maplibregl-canvas')).toBeVisible();
  await expect(page.getByRole('link', { name: '© OpenStreetMap contributors' })).toBeVisible();
  await tile;
  expect(violations).toEqual([]);
});

test('switches map themes in place and keeps the place panel usable', async ({ page }) => {
  await page.emulateMedia({ colorScheme: 'light', reducedMotion: 'reduce' });
  await page.goto('/');
  const place = page.getByRole('button', { name: /Plaskdammen/ });
  await expect(place).toBeVisible();
  const canvas = page.locator('canvas.maplibregl-canvas');
  await canvas.waitFor();
  const originalCanvas = await canvas.elementHandle();

  const darkStyle = page.waitForResponse(response => response.ok() &&
    response.url() === 'https://tiles.openfreemap.org/styles/dark');
  await page.emulateMedia({ colorScheme: 'dark', reducedMotion: 'reduce' });
  await darkStyle;
  expect(await canvas.evaluate((current, result) => current === result, originalCanvas)).toBe(true);
  await expect(page.getByRole('link', { name: '© OpenStreetMap contributors' })).toBeVisible();

  await place.click();
  await expect(page.getByRole('heading', { name: 'Plaskdammen' })).toBeVisible();
  await page.getByRole('button', { name: 'Stäng platskort' }).click();
  const zoomRequest = page.waitForRequest(request => new URL(request.url()).pathname === '/api/places' &&
    new URL(request.url()).searchParams.has('bbox'));
  await page.getByRole('button', { name: 'Zooma ut' }).click();
  await zoomRequest;
});

test.describe('mobile', () => {
  test.use({ viewport: { width: 390, height: 844 }, isMobile: true, hasTouch: true });

  test('opens the map and login form at a mobile viewport', async ({ page }) => {
    await page.goto('/');
    await expect(page.getByRole('region', { name: 'Karta över Trollhättan och Vänersborg' })).toBeVisible();
    const sheet = page.getByTestId('sheet-handle');
    await expect(sheet).toHaveAttribute('aria-expanded', 'false');
    await expect(page.getByRole('button', { name: /Plaskdammen/ })).toBeHidden();
    await sheet.click();
    await expect(sheet).toHaveAttribute('aria-expanded', 'true');
    await expect(page.getByRole('button', { name: /Plaskdammen/ })).toBeVisible();
    const frame = page.getByRole('region', { name: 'Lekplatser' });
    await sheet.press('ArrowUp');
    await expect(frame).toHaveAttribute('data-snap', 'full');
    await expect(page.getByRole('link', { name: '© OpenStreetMap contributors' })).toBeVisible();
    await sheet.press('ArrowDown');
    await sheet.press('ArrowDown');
    await expect(frame).toHaveAttribute('data-snap', 'peek');

    await expect.poll(async () => Math.round((await frame.boundingBox())!.height)).toBe(132);
    const handle = (await sheet.boundingBox())!;
    const start = { x: handle.x + handle.width / 2, y: handle.y + 20 };
    await page.mouse.move(start.x, start.y);
    await page.mouse.down();
    await page.mouse.move(start.x, start.y - 270, { steps: 20 });
    await page.mouse.up();
    await expect(frame).toHaveAttribute('data-snap', 'half');
    await page.getByRole('button', { name: /Plaskdammen/ }).click();
    await expect(page.getByRole('heading', { name: 'Plaskdammen' })).toBeVisible();
    await expect(page.getByRole('region', { name: 'Platsuppgifter' })).toHaveAttribute('data-snap', 'half');
    await page.getByRole('link', { name: 'Logga in', exact: true }).click();
    await expect(page.getByLabel('E-postadress')).toBeVisible();
    await expect(page.getByLabel('Lösenord', { exact: true })).toBeVisible();
    expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(390);
  });
});

test('completes Google OAuth and signs in again through the real application callback', async ({ page }) => {
  const subject = randomUUID();
  const email = `google-browser-${subject}@example.test`;
  // Serve consent on 127.0.0.1 so the flow still crosses sites before returning to localhost.
  await page.context().addCookies([{
    url: 'http://127.0.0.1:5081',
    name: 'test-google-subject',
    value: subject,
    sameSite: 'Lax',
  }]);
  await page.goto('http://localhost:5081/logga-in?returnUrl=%2Fprofil');
  await page.getByRole('link', { name: 'Fortsätt med Google' }).click();
  await page.getByRole('link', { name: 'Authorize test account' }).click();
  await expect(page.getByRole('heading', { name: 'Slutför registrering med Google' })).toBeVisible();
  await page.getByLabel('Visningsnamn').fill('Google Testkonto');
  await page.getByLabel('Jag har fyllt 18 år').check();
  await page.getByLabel('Jag godkänner villkoren').check();
  await page.getByRole('button', { name: 'Skapa konto' }).click();
  await expect(page.getByText(email)).toBeVisible();
  const menu = page.getByLabel('Kontomeny för Google Testkonto');
  await menu.click();
  await page.getByRole('button', { name: 'Logga ut' }).click();
  await expect(page).toHaveURL('http://localhost:5081/');
  await page.goto('http://localhost:5081/logga-in?returnUrl=%2Fprofil');
  await page.getByRole('link', { name: 'Fortsätt med Google' }).click();
  await page.getByRole('link', { name: 'Authorize test account' }).click();
  await expect(page).toHaveURL(/\/profil$/);
  await expect(page.getByText(email)).toBeVisible();
  await page.getByRole('button', { name: 'Radera konto' }).click();
  const dialog = page.getByRole('dialog', { name: 'Radera konto' });
  await dialog.getByLabel('Skriv RADERA för att bekräfta').fill('RADERA');
  await dialog.getByRole('button', { name: 'Radera konto' }).click();
  await expect(page.getByText('Ditt konto har raderats.')).toBeVisible();
});
