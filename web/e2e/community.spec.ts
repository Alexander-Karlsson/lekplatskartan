import { randomUUID } from 'node:crypto';
import { expect, test, type Locator, type Page } from '@playwright/test';
import { expandPlaceList, registerUser, signInAsModerator } from './accountHelpers';

async function decide(page: Page, row: Locator, action: string, reason: string, statement?: string) {
  await row.getByRole('button', { name: action, exact: true }).click();
  const dialog = page.getByRole('dialog', { name: action });
  await dialog.getByLabel('Motivering (minst 10 tecken)').fill(reason);
  if (statement) await dialog.getByLabel('Motivering till användaren (valfri)').fill(statement);
  await dialog.getByRole('button', { name: 'Spara beslut' }).click();
  await expect(page.getByText('Beslutet har sparats.')).toBeVisible();
  await expect(dialog).toBeHidden();
}

test('moderates a new place, a correction and a review reported by three users', async ({ page, browser, baseURL, isMobile }) => {
  test.slow();
  const run = randomUUID().slice(0, 8);
  const ownerName = 'Platsskapare';
  const placeName = 'Ängslek ' + run;
  const correctedName = 'Ängsparkens lekplats ' + run;
  const review = `Besök vår webbshop och använd rabattkoden ${run}.`;
  const visitor = await browser.newContext({ baseURL });
  const moderator = await browser.newContext({ baseURL });
  try {
    await registerUser(page, `community-${run}@example.test`, ownerName);
    await page.goto('/moderering');
    await expect(page.getByText('Du har inte behörighet att moderera innehåll.')).toBeVisible();
    await expect(page.getByRole('link', { name: 'Kö', exact: true })).toHaveCount(0);

    await page.goto('/');
    await expect(page.getByLabel(`Kontomeny för ${ownerName}`)).toBeVisible();
    await page.getByRole('button', { name: 'Lägg till plats' }).click();
    await page.getByLabel('Latitud').fill('58.3802');
    await page.getByLabel('Longitud').fill('12.32');
    await page.getByRole('button', { name: 'Fortsätt' }).click();
    const warning = page.getByRole('group', { name: 'Det finns redan platser inom 40 meter' });
    await expect(warning.getByRole('link', { name: 'Plaskdammen' })).toBeVisible();
    await page.getByLabel('Namn', { exact: true }).fill(placeName);
    await page.getByRole('button', { name: 'Skicka plats' }).click();
    await expect(warning.getByText('Bekräfta att det är en ny plats.')).toBeVisible();
    await warning.getByRole('checkbox', { name: 'Det är en ny plats' }).check();

    const creation = page.waitForResponse(response => response.url().endsWith('/api/places') && response.request().method() === 'POST');
    await page.getByRole('button', { name: 'Skicka plats' }).click();
    const created = await creation;
    expect(created.status()).toBe(201);
    const { id, status } = await created.json() as { id: string; status: string };
    expect(status).toBe('pending');
    await expect(page.getByText('Tack! Platsen granskas innan den visas')).toBeVisible();

    const publicPage = await visitor.newPage();
    await publicPage.goto('/?place=' + id);
    await expect(publicPage.getByRole('heading', { name: 'Lekplatsen hittades inte' })).toBeVisible();
    expect((await visitor.request.get('/api/places/' + id)).status()).toBe(404);

    const adminPage = await moderator.newPage();
    await signInAsModerator(adminPage);
    const approvalReason = `Kontrollerade ${placeName} mot beskrivningen och kartan.`;
    const pending = adminPage.getByRole('listitem').filter({ has: adminPage.getByRole('heading', { name: placeName, exact: true }) });
    await decide(adminPage, pending, 'Godkänn', approvalReason);
    await adminPage.getByRole('link', { name: 'Logg', exact: true }).click();
    const approval = adminPage.getByRole('listitem').filter({ hasText: approvalReason });
    await expect(approval.getByRole('heading', { name: 'Godkänn · Plats' })).toBeVisible();
    await expect(approval.getByText(id, { exact: true })).toBeVisible();

    await publicPage.reload();
    await expect(publicPage.getByRole('heading', { name: placeName, exact: true })).toBeVisible();
    await publicPage.goto('/');
    await expandPlaceList(publicPage, isMobile);
    await publicPage.getByRole('button', { name: new RegExp(placeName) }).click();
    await expect(publicPage.getByRole('heading', { name: placeName, exact: true })).toBeVisible();
    const placeUrl = publicPage.url();

    await page.goto(placeUrl);
    await page.getByRole('button', { name: 'Föreslå ändring' }).click();
    const correction = page.getByRole('dialog', { name: 'Föreslå ändring' });
    await correction.getByLabel('Nytt namn').fill(correctedName);
    await correction.getByRole('button', { name: 'Skicka förslag' }).click();
    await expect(correction.getByText('Ändringsförslaget har skickats.')).toBeVisible();
    await correction.getByRole('button', { name: 'Stäng' }).click();

    await adminPage.getByRole('link', { name: 'Kö', exact: true }).click();
    await adminPage.getByRole('button', { name: 'Ändringsförslag', exact: true }).click();
    const suggestion = adminPage.getByRole('listitem').filter({ hasText: correctedName });
    await decide(adminPage, suggestion, 'Godkänn', 'Namnet stämmer med skylten på platsen.');
    await publicPage.reload();
    await expect(publicPage.getByRole('heading', { name: correctedName, exact: true })).toBeVisible();

    await page.reload();
    const userReviews = page.getByRole('region', { name: 'Recensioner' });
    await userReviews.getByRole('button', { name: 'Skriv recension' }).click();
    const stars = userReviews.getByRole('radio', { name: '4 stjärnor' });
    await stars.press('Space');
    await expect(stars).toBeChecked();
    await userReviews.getByLabel('Din recension').fill(review);
    await userReviews.getByRole('button', { name: 'Spara recension' }).click();
    await expect(userReviews.getByText(review, { exact: true })).toBeVisible();

    const publicReview = publicPage.getByRole('region', { name: 'Recensioner' }).getByText(review, { exact: true });
    for (let index = 1; index <= 3; index++) {
      const reporter = await browser.newContext({ baseURL });
      try {
        const reporterPage = await reporter.newPage();
        await registerUser(reporterPage, `report-${index}-${run}@example.test`, `Rapportör ${index}`);
        await reporterPage.goto(placeUrl);
        const reviews = reporterPage.getByRole('region', { name: 'Recensioner' });
        await reviews.getByRole('button', { name: 'Rapportera recension' }).click();
        const report = reporterPage.getByRole('dialog', { name: 'Rapportera recension' });
        await report.getByLabel('Anledning').selectOption('spam');
        const submission = reporterPage.waitForResponse(response => response.url().endsWith('/api/reports') && response.request().method() === 'POST');
        await report.getByRole('button', { name: 'Skicka rapport' }).click();
        expect((await submission).status()).toBe(204);
        if (index < 3) await expect(report.getByText('Rapporten skickades.')).toBeVisible();
      } finally {
        await reporter.close();
      }
      await publicPage.reload();
      if (index < 3) await expect(publicReview).toBeVisible();
    }
    await expect(publicPage.getByText('Ingen har skrivit en recension ännu.')).toBeVisible();
    await expect(publicReview).toHaveCount(0);

    await adminPage.getByRole('button', { name: 'Recension', exact: true }).click();
    const reported = adminPage.getByRole('listitem').filter({ hasText: review });
    await expect(reported.getByText('3 öppna rapporter')).toBeVisible();
    await expect(reported.getByText(/Tillfälligt dold/)).toBeVisible();
    const statement = 'Recensionen har dolts eftersom den innehöll reklam för en webbshop.';
    await decide(adminPage, reported, 'Dölj', 'Recensionen marknadsför en butik och beskriver inte lekplatsen.', statement);

    await page.goto('/notiser');
    await expect(page.getByRole('heading', { name: 'Ditt innehåll har dolts', exact: true })).toBeVisible();
    await expect(page.getByText(statement, { exact: false })).toBeVisible();
  } finally {
    await Promise.all([visitor.close(), moderator.close()]);
  }
});
