import { AxeBuilder } from '@axe-core/playwright';
import { randomUUID } from 'node:crypto';
import { expect, test, type Locator, type Page } from '@playwright/test';
import { expandPlaceList, registerUser, signInAsModerator } from './accountHelpers';

const placePath = '/lekplats/vanersborg/plaskdammen-vanersborg';

async function checkAccessibility(page: Page) {
  const { violations } = await new AxeBuilder({ page }).analyze();
  const blocking = violations.filter(({ impact }) => impact === 'serious' || impact === 'critical');
  expect(blocking.map(({ id, impact, nodes }) => ({
    id, impact, nodes: nodes.map(({ target, failureSummary }) => ({ target, failureSummary })),
  }))).toEqual([]);
}

async function chipContrast(chip: Locator) {
  return chip.evaluate(async element => {
    function luminance(color: string) {
      const [r, g, b] = color.match(/\d+(?:\.\d+)?/g)!.slice(0, 3).map(value => {
        const channel = Number(value) / 255;
        return channel <= 0.04045 ? channel / 12.92 : ((channel + 0.055) / 1.055) ** 2.4;
      });
      return 0.2126 * r + 0.7152 * g + 0.0722 * b;
    }

    function ratio(first: string, second: string) {
      const a = luminance(first);
      const b = luminance(second);
      return (Math.max(a, b) + 0.05) / (Math.min(a, b) + 0.05);
    }

    await Promise.all(element.getAnimations().map(animation => animation.finished));
    const style = getComputedStyle(element);
    return {
      text: ratio(style.color, style.backgroundColor),
      border: ratio(style.borderTopColor, style.backgroundColor),
    };
  });
}

for (const colorScheme of ['light', 'dark'] as const) {
  test.describe(colorScheme, () => {
    test.use({ colorScheme, reducedMotion: 'reduce' });

    test('map and filters', async ({ page, isMobile }, testInfo) => {
      await page.goto('/');
      await expect(page.locator('canvas.maplibregl-canvas')).toBeVisible();
      await expandPlaceList(page, isMobile);
      await expect(page.getByRole('button', { name: /Plaskdammen/ })).toBeVisible();
      const filters = page.getByRole('group', { name: 'Filtrera lekplatser' });
      const chip = filters.getByRole('button', { name: 'Plaskdamm', exact: true });
      await expect(chip).toHaveAttribute('aria-pressed', 'false');
      await checkAccessibility(page);

      const unselected = await chipContrast(chip);
      await chip.click();
      await expect(chip).toHaveAttribute('aria-pressed', 'true');
      const selected = await chipContrast(chip);
      await testInfo.attach('Filter chip contrast', { body: JSON.stringify({ unselected, selected }), contentType: 'application/json' });
      for (const { text, border } of [unselected, selected]) {
        expect(text).toBeGreaterThanOrEqual(4.5);
        expect(border).toBeGreaterThanOrEqual(3);
      }
      await checkAccessibility(page);
      await page.getByRole('button', { name: /^Fler filter/ }).click();
      await expect(page.getByRole('dialog', { name: 'Fler filter' })).toBeVisible();
      await checkAccessibility(page);
    });

    test('place page', async ({ page }) => {
      await page.goto(placePath);
      await expect(page.getByRole('heading', { name: 'Plaskdammen' })).toBeVisible();
      await expect(page.getByRole('region', { name: 'Recensioner' })).toBeVisible();
      await checkAccessibility(page);
    });

    test('add place dialog and form', async ({ page }) => {
      await page.goto('/');
      const add = page.getByRole('button', { name: 'Lägg till plats' });
      await add.click();
      await expect(page.getByRole('dialog', { name: 'Lägg till plats' })).toBeVisible();
      await checkAccessibility(page);

      await registerUser(page, `axe-${randomUUID()}@example.test`, 'Testförälder');
      await page.goto('/');
      await expect(page.getByLabel('Kontomeny för Testförälder')).toBeVisible();
      await add.click();
      await expect(page.getByRole('heading', { name: 'Välj plats på kartan' })).toBeVisible();
      await checkAccessibility(page);
      await page.getByLabel('Latitud').fill('58.3802');
      await page.getByLabel('Longitud').fill('12.32');
      await page.getByRole('button', { name: 'Fortsätt' }).click();
      await expect(page.getByRole('group', { name: 'Det finns redan platser inom 40 meter' })).toBeVisible();
      await checkAccessibility(page);
    });

    test('moderation queue', async ({ page }) => {
      const queue = page.waitForResponse(response => new URL(response.url()).pathname === '/api/moderation/queue');
      await signInAsModerator(page);
      expect((await queue).ok()).toBe(true);
      await expect(page.getByRole('heading', { name: 'Moderering' })).toBeVisible();
      await expect(page.getByRole('combobox', { name: 'Status', exact: true })).toBeVisible();
      await expect(page.getByText('Hämtar uppgifter…')).toBeHidden();
      await checkAccessibility(page);
    });

    test('login', async ({ page }) => {
      await page.goto('/logga-in');
      await expect(page.getByLabel('E-postadress')).toBeVisible();
      await expect(page.getByRole('button', { name: 'Fortsätt med Google' })).toBeDisabled();
      await checkAccessibility(page);
    });
  });
}
