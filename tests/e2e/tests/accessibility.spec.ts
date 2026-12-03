import AxeBuilder from '@axe-core/playwright';
import { expect, test } from '@playwright/test';

test.describe('accessibility', () => {
  test('console has no serious or critical violations', async ({ page }) => {
    await page.goto('/');
    await expect(page.locator('.meter-card').first()).toBeVisible();

    const results = await new AxeBuilder({ page })
      .withTags(['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa'])
      .analyze();

    const serious = results.violations.filter(
      (violation) => violation.impact === 'serious' || violation.impact === 'critical',
    );

    expect(
      serious,
      serious.map((violation) => `${violation.id}: ${violation.help}`).join('\n'),
    ).toEqual([]);
  });

  test('write form has no serious or critical violations', async ({ page, request }) => {
    const config = await (await request.get('/api/config')).json();
    test.skip(!config.writesEnabled, 'writes are disabled in the public demo');

    await page.goto('/');

    const card = page.locator('.meter-card').filter({ hasText: 'E-1003' });
    await card.getByRole('button', { name: 'Add reading' }).click();
    await expect(card.getByRole('button', { name: 'Preview reading' })).toBeVisible();

    await card.locator('input[type="date"]').fill('2024-02-02');
    await card.locator('input[type="number"]').fill('100');
    await card.getByRole('button', { name: 'Preview reading' }).click();
    await expect(card.getByRole('group', { name: 'Confirm reading' })).toBeVisible();

    const results = await new AxeBuilder({ page })
      .withTags(['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa'])
      .analyze();

    const serious = results.violations.filter(
      (violation) => violation.impact === 'serious' || violation.impact === 'critical',
    );

    expect(
      serious,
      serious.map((violation) => `${violation.id}: ${violation.help}`).join('\n'),
    ).toEqual([]);
  });
});
