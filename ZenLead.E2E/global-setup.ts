import type { FullConfig } from '@playwright/test';
import { mkdirSync } from 'node:fs';
import { resolve } from 'node:path';
import { env } from './e2e-env';
import { ApiClient } from './support/api-client';
import { RUN_ID, nextMondayTenLondon } from './support/data';

/**
 * Once per run: check the E2E host answers, reset the database (drop + migrate, clear pickup mail and recorded jobs, real-time
 * clock), create the super admin, and park the app clock on a Monday 10:00 Europe/London so default send windows are open.
 * The anchor is handed to the workers in E2E_CLOCK_ANCHOR (workers inherit the runner's environment).
 */
export default async function globalSetup(_config: FullConfig): Promise<void> {
  const api = await ApiClient.create();
  try {
    const probe = await api.http.get(`${env.apiUrl}/api/v1/test/clock`).catch(e => e as Error);
    if (probe instanceof Error || !probe.ok()) {
      throw new Error(
        `The E2E API isn't answering on ${env.apiUrl}/api/v1/test/* (${probe instanceof Error ? probe.message : probe.status()}). ` +
        'Start it with `npm run servers` (or run with E2E_START=1), using the secrets in ZenLead.E2E/.env.e2e. ' +
        'The test-support routes only exist when ASPNETCORE_ENVIRONMENT=E2E.');
    }

    const reset = await api.test.reset();
    await api.test.seed('empty');                 // the super admin, from SuperAdmin__* (must match .env.e2e)
    await api.superAdmin().catch(() => {
      throw new Error('The super admin from .env.e2e cannot sign in: the running API was started with other secrets. Restart it with `npm run servers` or E2E_START=1.');
    });

    const anchor = nextMondayTenLondon(new Date(reset.now));
    await api.test.setClock(anchor);
    process.env.E2E_CLOCK_ANCHOR = anchor.toISOString();
    process.env.E2E_RUN_ID = RUN_ID;

    mkdirSync(resolve(__dirname, 'test-results', 'gate2'), { recursive: true });
    console.log(`[e2e] run ${RUN_ID}: database reset, app clock at ${anchor.toISOString()}, mail in ${reset.pickupDirectory}`);
  } finally {
    await api.dispose();
  }
}
