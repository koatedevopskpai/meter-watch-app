import { expect, test } from '@playwright/test';

test.describe('MCP Explorer', () => {
  test('runs a read-only tool and shows the JSON-RPC transcript', async ({ page }) => {
    await page.goto('/#mcp');

    await expect(page.getByRole('heading', { name: 'MCP Explorer' })).toBeVisible();
    await expect(page.getByRole('button', { name: /find_abnormal_use/ })).toBeVisible();

    await page.getByRole('button', { name: 'Run tool' }).click();

    await expect(page.getByText('E-1001')).toBeVisible();
    await expect(page.getByText(/tool error|ok/).first()).toBeVisible();

    await page.getByRole('button', { name: /JSON-RPC transcript/ }).click();
    await expect(page.getByText('"method": "tools/call"')).toBeVisible();
    await expect(page.getByText('"jsonrpc": "2.0"').first()).toBeVisible();
  });

  test('clicking a read tool runs it and shows a visible result', async ({ page }) => {
    await page.goto('/#mcp');

    await page.getByRole('button', { name: /get_meter_readings/ }).click();

    await expect(page.getByRole('heading', { name: 'Result' })).toBeVisible();
    await expect(page.getByText(/result\(s\) returned/)).toBeVisible();
    await expect(page.locator('pre.mcp-code').first()).toContainText('"meterId"');
  });

  test('shows the private-chat boundary without asking for a key', async ({ page, request }) => {
    const catalogue = await (await request.get('/api/mcp/tools')).json();
    test.skip(catalogue.chatEnabled, 'chat is enabled in this environment');

    await page.goto('/#mcp');

    await page.getByRole('button', { name: 'Run tool' }).click();

    await expect(page.getByText(/Chat runs only in private mode/)).toBeVisible();
    await expect(page.getByText(/never asks you for a key/)).toBeVisible();
  });

  test('fits 375px without horizontal overflow', async ({ page }) => {
    await page.setViewportSize({ width: 375, height: 812 });
    await page.goto('/#mcp');

    await expect(page.getByRole('heading', { name: 'MCP Explorer' })).toBeVisible();

    const overflow = await page.evaluate(
      () => document.documentElement.scrollWidth - window.innerWidth,
    );
    expect(overflow).toBeLessThanOrEqual(0);
  });
});
