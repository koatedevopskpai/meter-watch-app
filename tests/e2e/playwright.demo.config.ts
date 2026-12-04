import { defineConfig, devices } from '@playwright/test';

const baseURL = process.env.E2E_BASE_URL;

if (!baseURL) {
  throw new Error(
    'E2E_BASE_URL is required, for example https://ca-mw-demo-xxxxxx-web.<region>.azurecontainerapps.io',
  );
}

export default defineConfig({
  testDir: './tests',
  testMatch: [
    '**/console.spec.ts',
    '**/responsive.spec.ts',
    '**/accessibility.spec.ts',
    '**/read-only.spec.ts',
    '**/mcp.spec.ts',
    '**/security-headers.spec.ts',
  ],
  fullyParallel: false,
  workers: 1,
  retries: 1,
  timeout: 60_000,
  reporter: [['list'], ['html', { open: 'never', outputFolder: 'playwright-report-demo' }]],
  use: {
    baseURL,
    trace: 'on-first-retry',
    screenshot: 'only-on-failure',
    video: 'off',
  },
  projects: [
    {
      name: 'desktop-chromium',
      use: { ...devices['Desktop Chrome'] },
    },
    {
      name: 'mobile-375',
      use: {
        ...devices['Desktop Chrome'],
        viewport: { width: 375, height: 812 },
      },
    },
  ],
});
