import { test, expect } from '../../fixtures/test';
import type { Page, Response } from '@playwright/test';

/** Records every tenant API answer the page gets, so a test can prove no foreign data came back (not just that none is shown). */
function apiAnswers(page: Page): { url: string; status: number }[] {
  const seen: { url: string; status: number }[] = [];
  page.on('response', (r: Response) => { if (/\/api\/v1\/(leads|campaigns|inbox)\//.test(r.url())) seen.push({ url: r.url(), status: r.status() }); });
  return seen;
}

test.describe('tenant isolation (Gate 2 internal criterion) @regression @critical @F11', () => {
  test('workspace B pasting A\'s lead, campaign and thread URLs gets not-found pages and no data', async ({ seed, newSession }) => {
    const s = await seed('inbox');
    const leadId = s.leadIds[0];
    const threadId = s.threadIds.interested;
    const campaignId = s.inboxCampaignId!;
    const b = await newSession({ email: s.workspaces.other.adminEmail, password: s.workspaces.other.adminPassword }, '/leads');
    await b.pages.leads.waitLoaded();
    await expect(b.pages.leads.rows).toHaveCount(1);                 // only "Outsider Lead"
    const answers = apiAnswers(b.page);

    await b.page.goto(`/leads/${leadId}`);
    await expect(b.pages.leadDetail.notFound).toBeVisible();
    await expect(b.page.getByText('Alice Tester')).toHaveCount(0);

    await b.page.goto(`/campaigns/${campaignId}`);
    await expect(b.page.getByText("Couldn't load this campaign.")).toBeVisible();
    await expect(b.page.getByText('Inbox outreach')).toHaveCount(0);

    await b.page.goto(`/inbox/${threadId}`);
    await expect(b.page.getByText('This conversation was not found.')).toBeVisible();

    await b.page.goto(`/analytics/campaigns/${campaignId}`);
    await expect(b.page.getByRole('heading', { name: 'Campaign not found' })).toBeVisible();

    const foreign = answers.filter(a => a.url.includes(leadId) || a.url.includes(campaignId) || a.url.includes(threadId));
    expect(foreign.length).toBeGreaterThan(0);
    for (const a of foreign) expect(a.status, a.url).toBe(404);
  });

  test('the super admin pasting tenant URLs lands in the admin area', async ({ page, seed, loggedInAs }) => {
    const s = await seed('inbox');
    await loggedInAs('superAdmin');
    for (const path of [`/leads/${s.leadIds[0]}`, `/campaigns/${s.inboxCampaignId}`, `/inbox/${s.threadIds.interested}`]) {
      await page.goto(path);
      await expect(page).toHaveURL(/\/admin\/workspaces$/);
    }
  });
});
