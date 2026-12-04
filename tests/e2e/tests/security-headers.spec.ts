import { expect, test } from '@playwright/test';

// The compose stack serves the web tier through nginx, so this runs in both the CI suite and the
// demo suite. The vite dev server used by `npm run dev` sets none of these headers.
test.describe('security headers', () => {
  test('the web tier sends the baseline browser protections', async ({ request }) => {
    const response = await request.get('/');
    expect(response.status()).toBe(200);

    const headers = response.headers();
    const csp = headers['content-security-policy'];

    expect(csp).toBeDefined();
    expect(csp).toContain("default-src 'self'");
    expect(csp).toContain("script-src 'self'");
    expect(csp).toContain("frame-ancestors 'none'");
    expect(csp).not.toContain("'unsafe-inline'");
    expect(csp).not.toContain("'unsafe-eval'");

    expect(headers['x-content-type-options']).toBe('nosniff');
    expect(headers['x-frame-options']).toBe('DENY');
    expect(headers['referrer-policy']).toBe('no-referrer');
    expect(headers['strict-transport-security']).toContain('max-age=');
    expect(headers['permissions-policy']).toContain('camera=()');
  });

  test('the server version banner is hidden', async ({ request }) => {
    const response = await request.get('/');
    expect(response.headers()['server']).not.toMatch(/nginx\/\d/);
  });
});
