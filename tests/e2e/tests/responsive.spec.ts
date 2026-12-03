import { expect, test } from '@playwright/test';

test.describe('responsive layout', () => {
  test('fits 375px without horizontal overflow', async ({ page }, testInfo) => {
    await page.setViewportSize({ width: 375, height: 812 });
    await page.goto('/');
    await expect(page.locator('.meter-card').first()).toBeVisible();

    const overflow = await page.evaluate(
      () => document.documentElement.scrollWidth - window.innerWidth,
    );
    expect(overflow).toBeLessThanOrEqual(0);

    await expect(page.locator('.sidebar')).toBeVisible();
    await expect(page.locator('.anomaly-panel')).toBeVisible();
    await expect(page.locator('.meter-card')).toHaveCount(2);

    const anomalyTextWrap = await page
      .locator('.anomaly-body span')
      .first()
      .evaluate((element) => getComputedStyle(element).whiteSpace);
    expect(anomalyTextWrap).toBe('normal');

    await page.screenshot({
      path: testInfo.outputPath('meter-watch-375.png'),
      fullPage: true,
    });
  });

  test('keeps the write form usable at 375px', async ({ page, request }, testInfo) => {
    const config = await (await request.get('/api/config')).json();
    test.skip(!config.writesEnabled, 'writes are disabled in the public demo');

    await page.setViewportSize({ width: 375, height: 812 });
    await page.goto('/');

    const card = page.locator('.meter-card').filter({ hasText: 'E-1003' });
    await card.getByRole('button', { name: 'Add reading' }).click();

    await expect(card.locator('input[type="date"]')).toBeVisible();
    await expect(card.locator('input[type="number"]')).toBeVisible();
    await expect(card.getByRole('button', { name: 'Preview reading' })).toBeVisible();

    await card.locator('input[type="date"]').fill('2024-02-02');
    await card.locator('input[type="number"]').fill('100');
    await card.getByRole('button', { name: 'Preview reading' }).click();
    await expect(card.getByRole('group', { name: 'Confirm reading' })).toBeVisible();

    const overflow = await page.evaluate(
      () => document.documentElement.scrollWidth - window.innerWidth,
    );
    expect(overflow).toBeLessThanOrEqual(0);

    await page.screenshot({
      path: testInfo.outputPath('meter-watch-375-form.png'),
      fullPage: true,
    });
  });
});
