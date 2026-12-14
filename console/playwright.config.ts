import { defineConfig, devices } from '@playwright/test'

// Port 7392 keeps clear of the Vite dev server (4173) and the BFF default (7184).
const port = Number(process.env.CERTAEL_E2E_PORT ?? 7392)

/**
 * Smoke tests run the production build (`dist/`) behind qa/fixture-server.mjs,
 * which answers the BFF endpoints with sample data and sends the same
 * Content-Security-Policy as Certael.Console.Bff. No backend is needed.
 * `corepack pnpm run test:e2e` builds first.
 */
export default defineConfig({
  testDir: './e2e',
  timeout: 30_000,
  fullyParallel: true,
  forbidOnly: Boolean(process.env.CI),
  retries: process.env.CI ? 1 : 0,
  reporter: process.env.CI ? 'github' : 'list',
  use: {
    baseURL: `http://127.0.0.1:${port}`,
    colorScheme: 'dark',
    reducedMotion: 'reduce',
    trace: 'retain-on-failure',
  },
  projects: [{ name: 'chromium', use: { ...devices['Desktop Chrome'], viewport: { width: 1440, height: 900 } } }],
  webServer: {
    command: 'node qa/fixture-server.mjs',
    url: `http://127.0.0.1:${port}/bff/session`,
    reuseExistingServer: false,
    env: { CERTAEL_FIXTURE_PORT: String(port), CERTAEL_FIXTURE_DIST: 'dist' },
  },
})
