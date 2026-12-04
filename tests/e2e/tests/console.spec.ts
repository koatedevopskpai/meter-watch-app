import { expect, test } from '@playwright/test';

test.describe('console', () => {
  test('loads the portfolio and flags the seeded spikes', async ({ page, request }) => {
    await page.goto('/');

    await expect(page.getByRole('heading', { name: 'Meter Watch', level: 1 })).toBeVisible();
    await expect(page.getByRole('heading', { name: /2 meters need a look/ })).toBeVisible();
    await expect(page.locator('.anomaly-row')).toHaveCount(2);
    await expect(page.locator('.anomaly-row').first()).toContainText('E-1001');
    await expect(page.locator('.anomaly-row').nth(1)).toContainText('W-3002');

    const config = await (await request.get('/api/config')).json();
    await expect(
      page.getByText(new RegExp(`threshold \\+${config.anomalyThresholdPercent}%`, 'i')),
    ).toBeVisible();

    await expect(page.locator('.property-list .property-item')).toHaveCount(3);
    await expect(page.locator('.meter-card')).toHaveCount(2);
  });

  test('selecting a property shows its meters', async ({ page }) => {
    await page.goto('/');
    await expect(page.locator('.meter-card')).toHaveCount(2);

    await page
      .locator('.property-list')
      .getByRole('button', { name: /Northgate Court/ })
      .click();

    await expect(page.locator('.property-panel h2')).toHaveText('Northgate Court');
    await expect(page.locator('.meter-card')).toHaveCount(3);
    await expect(page.locator('.meter-card').filter({ hasText: 'E-1001' })).toBeVisible();
    await expect(page.locator('.meter-card').filter({ hasText: 'W-3001' })).toBeVisible();
  });

  test('expands readings newest first', async ({ page }) => {
    await page.goto('/');

    const card = page.locator('.meter-card').filter({ hasText: 'E-1003' });
    const latestDate = (await card.locator('.meter-date').innerText()).replace('Reading ', '');

    await card.getByRole('button', { name: 'View readings' }).click();

    const rows = card.locator('.readings-table tbody tr');
    await expect(rows).toHaveCount(12);
    await expect(rows.first().locator('td').first()).toHaveText(latestDate);

    await card.getByRole('button', { name: 'Hide readings' }).click();
    await expect(rows).toHaveCount(0);
  });

  test('an anomaly row jumps to its property', async ({ page }) => {
    await page.goto('/');

    await page.locator('.anomaly-row').filter({ hasText: 'E-1001' }).click();

    await expect(page.locator('.property-panel h2')).toHaveText('Northgate Court');
    await expect(page.locator('.meter-card')).toHaveCount(3);
  });
});
