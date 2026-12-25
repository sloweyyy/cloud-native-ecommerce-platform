import { defineConfig, devices } from '@playwright/test';

// Checks the production builds in dist. Run "npm run build:prod" first.
export default defineConfig({
  testDir: './e2e/smoke',
  testMatch: '*.smoke.ts',
  forbidOnly: !!process.env.CI,
  retries: process.env.CI ? 1 : 0,
  workers: 2,
  reporter: 'list',
  use: {
    baseURL: 'http://localhost:4200',
    screenshot: 'only-on-failure',
  },
  projects: [{ name: 'chromium', use: { ...devices['Desktop Chrome'] } }],
  webServer: {
    command: 'node e2e/smoke/serve-builds.mjs',
    url: 'http://localhost:4200',
    // A dev server on this port would hide a broken production build.
    reuseExistingServer: false,
    timeout: 30_000,
  },
});
