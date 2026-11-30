import { test } from '../../fixtures/test';

// Hangfire is off in the E2E environment (T00-1: jobs are recorded and run through /test/jobs), so neither the dashboard nor the
// "Job dashboard" menu entry exists there. The cookie flow is covered by the API tests (OpsController) and T10's Development check.
test.describe('Hangfire dashboard access @F14', () => {
  test.fixme('admin-email user opens the job dashboard from the account menu @regression @F14', async () => {});
  test.fixme('other users are denied /hangfire @regression @F14', async () => {});
});
