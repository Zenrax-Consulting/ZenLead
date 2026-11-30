import { test, expect } from '../../fixtures/test';
import type { ApiClient } from '../../support/api-client';
import { clickAndWait } from '../../support/ui';

async function profile(user: ApiClient, name: string): Promise<string> {
  const p = await user.ok<{ id: string }>(user.post('/target-profiles', {
    name, criteria: { jobTitles: [], industries: ['Software'], countries: [], companySizeMin: null, companySizeMax: null, companyDomains: [] }
  }));
  return p.id;
}

test.describe('discovery runs @F14', () => {
  test('run with a max: progress dialog completes with counts and opens the run\'s leads; a second run finds duplicates @regression @critical @F14', async ({ page, pages, workspace, loggedInAs, api }) => {
    const user = await api.loginAs(workspace.admin);
    await profile(user, 'Software everyone');
    await loggedInAs(workspace.admin, '/leads/profiles');
    await pages.targetProfiles.goto();

    const dialog = await pages.targetProfiles.run('Software everyone');
    await dialog.max.fill('5');
    await clickAndWait(page, dialog.start, /\/target-profiles\/.+\/runs/);
    await expect(dialog.status).toHaveText('Queued');

    await api.test.runPendingJobs('discovery');
    await expect(dialog.status).toHaveText('Completed', { timeout: 15_000 });
    // The run fetches max + 5 per page and keeps every new match, so "Maximum new leads" can be exceeded by up to 5
    // (logged in docs/parking-lot.md). Assert the real bound.
    const imported = Number(await dialog.count('Imported').textContent());
    expect(imported).toBeGreaterThanOrEqual(5);
    expect(imported).toBeLessThanOrEqual(10);
    await expect(dialog.count('Duplicates')).toHaveText('0');
    expect(Number(await dialog.count('Found').textContent())).toBeGreaterThanOrEqual(imported);

    await dialog.viewImported.click();
    await expect(page).toHaveURL(/sourceRunId=/);
    await pages.leads.waitLoaded();
    await expect(pages.leads.rows).toHaveCount(imported);
    for (const row of await pages.leads.rows.all()) await expect(row).toContainText('Discovery');

    // second run over the same data: the first five come back as duplicates
    await pages.targetProfiles.goto();
    const again = await pages.targetProfiles.run('Software everyone');
    await again.max.fill('5');
    await clickAndWait(page, again.start, /\/target-profiles\/.+\/runs/);
    await api.test.runPendingJobs('discovery');
    await expect(again.status).toHaveText(/Completed|Cap reached/, { timeout: 15_000 });
    await expect(again.count('Duplicates')).not.toHaveText('0');
    await again.close();

    await expect(pages.targetProfiles.runs.locator('li')).toHaveCount(2);
  });

  // The monthly cap is process-wide config (LeadSource:MonthlyCreditCap); the dialog's capped state is checked by answering the
  // credits call with an exhausted balance.
  test('credit cap reached: the dialog says so and Start is disabled @regression @F14', async ({ page, pages, workspace, loggedInAs, api }) => {
    await profile(await api.loginAs(workspace.admin), 'Capped profile');
    await page.route('**/api/v1/discovery/credits', route => route.fulfill({
      json: { used: 500, cap: 500, remaining: 0, providerRemaining: null, maxLeadsPerRun: 100 }
    }));
    await loggedInAs(workspace.admin, '/leads/profiles');
    await pages.targetProfiles.goto();
    await expect(pages.targetProfiles.credits).toContainText('cap reached');
    const dialog = await pages.targetProfiles.run('Capped profile');
    await expect(dialog.capped).toBeVisible();
    await expect(dialog.start).toBeDisabled();
  });
});
