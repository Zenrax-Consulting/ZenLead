import type { FullConfig } from '@playwright/test';

/**
 * Nothing to clean up: every test works in its own workspace and the next run's global setup resets the database. The E2E
 * database and the pickup mail are kept after a run on purpose, so a failure can be inspected.
 */
export default async function globalTeardown(_config: FullConfig): Promise<void> {}
