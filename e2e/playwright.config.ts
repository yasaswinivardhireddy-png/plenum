import { defineConfig, devices } from '@playwright/test';

export default defineConfig({
  testDir: '.',
  timeout: 120_000,
  expect: { timeout: 15_000 },
  workers: 1,
  reporter: [['list'], ['html', { open: 'never' }]],
  use: {
    ...devices['Desktop Chrome'],
    baseURL: process.env.PLENUM_URL ?? 'http://localhost:5080',
    viewport: { width: 1280, height: 800 },
    trace: 'retain-on-failure',
  },
});
