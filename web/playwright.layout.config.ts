import { defineConfig, devices } from '@playwright/test'

/**
 * Responsive layout checks (e2e/layout): the web app on its own with the API stubbed, so they need neither a server nor BlueID
 * and run in CI. `npm run build` then `npx playwright test -c playwright.layout.config.ts` (the built app, served by `vite preview`);
 * LAYOUT_SERVER=dev serves the sources instead (no build while fixing), LAYOUT_AUDIT=1 writes findings and screenshots to layout-report/.
 */
const port = Number(process.env.LAYOUT_PORT ?? 5310)
const server = process.env.LAYOUT_SERVER === 'dev' ? 'npx vite' : 'npx vite preview'

export default defineConfig({
  testDir: './e2e/layout',
  testMatch: /\.layout\.ts$/,
  timeout: 180_000,
  // One test per screen and eight sizes each: 69 screens take about 6 minutes on four workers (CI runners have four cores).
  workers: process.env.CI ? 4 : 2,
  retries: 0,
  reporter: [['list']],
  use: {
    ...devices['Desktop Chrome'],
    baseURL: `http://127.0.0.1:${port}`,
    locale: 'en-GB',
    timezoneId: 'Asia/Ho_Chi_Minh',
    serviceWorkers: 'block',
  },
  webServer: {
    command: `${server} --port ${port} --strictPort --host 127.0.0.1`,
    url: `http://127.0.0.1:${port}`,
    reuseExistingServer: !process.env.CI,
    timeout: 120_000,
  },
})
