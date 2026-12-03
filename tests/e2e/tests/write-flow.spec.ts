import { expect, test } from '@playwright/test';
import { resetManualReadings } from '../support/db';

/**
 * A date that is in the past, after the meter installation date, and not already seeded.
 * Seeded readings are always on the first of a month, so yesterday is safe except on the 2nd.
 */
function availableReadingDate(): string {
  const date = new Date();
  date.setUTCDate(date.getUTCDate() - 1);

  if (date.getUTCDate() === 1) {
    date.setUTCDate(date.getUTCDate() - 1);
  }

  return date.toISOString().slice(0, 10);
}

test.describe('write flow', () => {
  test.afterEach(() => {
    resetManualReadings();
  });

  test('adds a reading and raises a new anomaly', async ({ page }) => {
    await page.goto('/');

    const card = page.locator('.meter-card').filter({ hasText: 'E-1003' });
    await expect(card.locator('.meter-value')).toContainText('1,880');

    await card.getByRole('button', { name: 'Add reading' }).click();
    await card.locator('input[type="date"]').fill(availableReadingDate());
    await card.locator('input[type="number"]').fill('5000');
    await card.getByRole('button', { name: 'Preview reading' }).click();
    await expect(card.getByRole('group', { name: 'Confirm reading' })).toBeVisible();
    await card.getByRole('button', { name: 'Confirm reading' }).click();

    await expect(card.locator('.meter-value')).toContainText('5,000');
    await expect(page.locator('.anomaly-row')).toHaveCount(3);
    await expect(page.locator('.anomaly-row').first()).toContainText('E-1003');
    await expect(page.getByRole('heading', { name: /3 meters need a look/ })).toBeVisible();
  });

  test('surfaces a duplicate-period error from the API', async ({ page }) => {
    await page.goto('/');

    const card = page.locator('.meter-card').filter({ hasText: 'E-1003' });
    const date = availableReadingDate();

    await card.getByRole('button', { name: 'Add reading' }).click();
    await card.locator('input[type="date"]').fill(date);
    await card.locator('input[type="number"]').fill('100');
    await card.getByRole('button', { name: 'Preview reading' }).click();
    await card.getByRole('button', { name: 'Confirm reading' }).click();
    await expect(card.locator('.meter-value')).toContainText('100');

    await card.getByRole('button', { name: 'Add reading' }).click();
    await card.locator('input[type="date"]').fill(date);
    await card.locator('input[type="number"]').fill('200');
    await card.getByRole('button', { name: 'Preview reading' }).click();

    await expect(card.getByRole('alert')).toContainText('already exists');
    await expect(card.locator('.meter-value')).toContainText('100');
  });
});
