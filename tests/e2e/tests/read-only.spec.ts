import { expect, test } from '@playwright/test';

test.describe('public demo read-only boundary', () => {
  test.beforeEach(async ({ request }) => {
    const config = await (await request.get('/api/config')).json();
    test.skip(Boolean(config.writesEnabled), 'writes are enabled in this environment');
  });

  test('reports writes disabled and hides write controls', async ({ page, request }) => {
    const configResponse = await request.get('/api/config');
    expect(configResponse.ok()).toBeTruthy();
    expect(await configResponse.json()).toMatchObject({ writesEnabled: false });

    await page.goto('/');
    await expect(page.locator('.meter-card').first()).toBeVisible();
    await expect(page.getByText('Read-only demo')).toBeVisible();
    await expect(page.getByRole('button', { name: 'Add reading' })).toHaveCount(0);
    await expect(page.getByText('Local writes on')).toHaveCount(0);
  });

  test('rejects a direct write with 403', async ({ request }) => {
    const propertiesResponse = await request.get('/api/properties');
    expect(propertiesResponse.ok()).toBeTruthy();
    const properties = (await propertiesResponse.json()) as Array<{ id: string }>;

    const detailResponse = await request.get(`/api/properties/${properties[0].id}`);
    expect(detailResponse.ok()).toBeTruthy();
    const detail = (await detailResponse.json()) as { meters: Array<{ id: string }> };

    const response = await request.post(`/api/meters/${detail.meters[0].id}/readings`, {
      data: { readingDate: '2026-01-15', value: 10 },
    });

    expect(response.status()).toBe(403);
  });
});
