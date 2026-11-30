import { defineConfig, devices, type PlaywrightTestConfig, type Project } from '@playwright/test';
import { apiProcessEnv, env, spaProcessEnv } from './e2e-env';

/**
 * ZenLead E2E (T07). Run modes:
 *  - default: the API (E2E environment, port 5199) and `ng serve` (port 4300) are already running, e.g. via `npm run servers`.
 *  - E2E_START=1: Playwright starts Azurite, the API and `ng serve` itself, and reuses any that are already up.
 *  - E2E_TARGET=published: one server on the published build (SPA from wwwroot); BASE_URL = API_URL. Used by the T08 nightly run.
 *
 * Browser projects are built by `browserProjects()` so T08 can add Firefox, WebKit, Edge and mobile without touching the rest.
 */
const isCI = !!process.env.CI;
const published = process.env.E2E_TARGET === 'published';
const start = process.env.E2E_START === '1';
const baseURL = published ? env.apiUrl : env.baseUrl;

/** Specs that must not share the app with other running tests (they drive the whole flow or move the shared clock). */
const SERIAL_SPECS = ['tests/journeys/**'];
/** Browser-matrix specs (T08) only run in the projects T08 adds. */
const BROWSER_SPECS = ['tests/browser/**'];

function browserProjects(): Project[] {
  const chromium = { ...devices['Desktop Chrome'], viewport: { width: 1366, height: 900 } };
  return [
    { name: 'chromium', use: chromium, testIgnore: [...SERIAL_SPECS, ...BROWSER_SPECS] },
    // Journeys run one at a time, in the same browser, alongside the parallel project.
    { name: 'journeys', use: chromium, testMatch: SERIAL_SPECS, workers: 1 }
    // T08: firefox, webkit, msedge, mobile projects go here (testMatch @smoke + tests/browser/**).
  ];
}

function webServers(): PlaywrightTestConfig['webServer'] {
  if (!start) return undefined;
  const api = {
    command: published
      ? 'dotnet ZenLead.Api.dll'
      : 'dotnet run --project ../ZenLead.Api --no-launch-profile',
    cwd: published ? process.env.E2E_PUBLISH_DIR ?? '../.e2e/publish' : '.',
    url: `${env.apiUrl}/api/v1/test/clock`,
    env: apiProcessEnv(),
    reuseExistingServer: !isCI,
    timeout: 240_000,
    stdout: 'ignore' as const,
    stderr: 'pipe' as const
  };
  const azurite = {
    command: 'npx azurite --silent --skipApiVersionCheck --location ../.e2e/azurite',
    port: 10000,
    reuseExistingServer: true,
    timeout: 60_000
  };
  const spa = {
    command: 'npx ng serve --port 4300 --proxy-config src/proxy.conf.js',
    cwd: '../ZenLead.Client',
    url: env.baseUrl,
    env: spaProcessEnv(),
    reuseExistingServer: !isCI,
    timeout: 300_000,
    stdout: 'ignore' as const,
    stderr: 'pipe' as const
  };
  const servers = process.env.E2E_AZURITE === '0' ? [api] : [azurite, api];
  return published ? servers : [...servers, spa];
}

export default defineConfig({
  testDir: '.',
  testMatch: 'tests/**/*.spec.ts',
  globalSetup: './global-setup.ts',
  globalTeardown: './global-teardown.ts',
  outputDir: 'test-results/artifacts',
  timeout: 90_000,
  expect: { timeout: 15_000 },
  fullyParallel: true,
  forbidOnly: isCI,
  retries: isCI ? 1 : 0,
  workers: process.env.E2E_WORKERS ? Number(process.env.E2E_WORKERS) : 2,
  reporter: [
    ['list'],
    ['html', { open: 'never', outputFolder: 'playwright-report' }],
    ['junit', { outputFile: 'test-results/junit.xml' }]
  ],
  use: {
    baseURL,
    trace: 'retain-on-failure',
    screenshot: 'only-on-failure',
    video: 'retain-on-failure',
    testIdAttribute: 'data-testid',
    actionTimeout: 15_000,
    navigationTimeout: 30_000,
    locale: 'en-GB',
    timezoneId: 'Europe/London'
  },
  projects: browserProjects(),
  webServer: webServers()
});
