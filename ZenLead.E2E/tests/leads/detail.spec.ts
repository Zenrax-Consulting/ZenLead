import { test, expect } from '../../fixtures/test';

test.describe('lead detail @F12', () => {
  test('shows company, source and generates a draft with the fake composer @regression @P1 @F12', async ({ pages, seed, loggedInAs }) => {
    const s = await seed('gate2');
    await loggedInAs({ email: s.workspaces.main.adminEmail, password: s.workspaces.main.adminPassword });
    await pages.leads.open('Alice Tester');
    const d = pages.leadDetail;
    await d.expectLoaded('Alice Tester');
    await expect(d.field('Company')).toContainText('Acme');
    await expect(d.field('Company')).toContainText('Software');
    await expect(d.field('Source')).toContainText('Manual');

    await d.generateDraft.click();
    await expect(d.draftSubject).not.toHaveValue('');
    await expect(d.draftBody).toHaveValue(/Alice/);
  });

  test('a discovered lead links back to its run @regression @F14', async ({ page, pages, workspace, loggedInAs, api }) => {
    const user = await api.loginAs(workspace.admin);
    const profile = await user.ok<{ id: string }>(user.post('/target-profiles', {
      name: 'Software CTOs', criteria: { jobTitles: ['CTO'], industries: ['Software'], countries: [], companySizeMin: null, companySizeMax: null, companyDomains: [] }
    }));
    const run = await user.ok<{ id: string }>(user.post(`/target-profiles/${profile.id}/runs`, { maxLeads: 3 }));
    await api.test.runPendingJobs('discovery');

    await loggedInAs(workspace.admin, `/leads?sourceRunId=${run.id}`);
    await pages.leads.waitLoaded();
    const first = pages.leads.rows.first();
    const name = (await first.getByRole('link').textContent())!.trim();
    await pages.leads.open(name);
    await expect(pages.leadDetail.field('Source')).toContainText('Discovery run');
    await pages.leadDetail.field('Source').getByRole('link', { name: 'View leads from this run' }).click();
    await expect(page).toHaveURL(new RegExp(`sourceRunId=${run.id}`));
  });

  // The cap is process-wide config (AiBudget:MonthlyCostCapUsd); the banner's rendering is checked against the real usage
  // endpoint's shape, with the state answered by the test.
  test('AI budget banner shows when the cap is reached and a refused draft disables Generate @regression @F29', async ({ page, pages, seed, loggedInAs }) => {
    const s = await seed('gate2');
    await page.route('**/api/v1/ai/token-usage**', route => route.fulfill({
      json: { calls: 40, totalTokens: 900000, estimatedCostUsd: 25, budget: { state: 'Exceeded', resetsOn: '2027-01-01', spentUsd: 25, capUsd: 20 } }
    }));
    await loggedInAs({ email: s.workspaces.main.adminEmail, password: s.workspaces.main.adminPassword });
    await expect(pages.shell.aiBudgetBanner).toContainText('AI drafts are paused until 1 January 2027');
    // the server refuses the compose with the budget code: the page explains and disables drafts
    await page.route('**/api/v1/ai/compose-email', route => route.fulfill({
      status: 429, json: { code: 'ai_budget_exceeded', message: "This workspace's monthly AI budget has been used." }
    }));
    await pages.leads.open('Alice Tester');
    await pages.leadDetail.generateDraft.click();
    await expect(page.getByText("This workspace's monthly AI budget has been used.")).toBeVisible();
    await expect(pages.leadDetail.generateDraft).toBeDisabled();
  });
});
