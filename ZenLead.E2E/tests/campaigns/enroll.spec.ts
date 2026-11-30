import { test, expect } from '../../fixtures/test';
import { createCampaign } from '../../support/campaigns';

test.describe('enrollment @F22 @F24', () => {
  test('enroll selected leads from the leads list through the campaign picker @regression @F24', async ({ page, pages, seed, loggedInAs, api }) => {
    const s = await seed('gate2');
    const creds = { email: s.workspaces.main.adminEmail, password: s.workspaces.main.adminPassword };
    const campaign = await createCampaign(await api.loginAs(creds), 'Picker campaign');
    await loggedInAs(creds, '/leads?sort=name');
    const leads = pages.leads;
    await leads.waitLoaded();
    await leads.select('Alice Tester');
    await leads.select('Ben Tester');
    await leads.select('Hugo Tester');                         // Unsubscribed: skipped
    await leads.selectionBar.getByRole('button', { name: 'Add to campaign' }).click();
    await page.getByRole('dialog').getByRole('navigation', { name: 'Campaigns' }).getByText('Picker campaign', { exact: true }).click();

    const d = pages.enrollDialog;
    await expect(d.willAdd).toHaveText('Will be added: 2');
    await expect(d.breakdown).toContainText('Skipped — unsubscribed or bounced: 1');
    await expect(d.warning).toContainText('unverified');
    await d.confirm.click();
    await expect(d.root).toHaveCount(0);

    await pages.campaign.goto(campaign.id, 'leads');
    await expect(pages.enrollment.row('Alice Tester')).toContainText('Active');
    await expect(pages.enrollment.row('Ben Tester')).toBeVisible();
    await expect(pages.enrollment.row('Hugo Tester')).toHaveCount(0);
  });

  test('"Add leads" from the campaign uses all leads matching the filter, with skipped counts @regression @F24', async ({ page, pages, seed, loggedInAs, api }) => {
    const s = await seed('gate2');
    const creds = { email: s.workspaces.main.adminEmail, password: s.workspaces.main.adminPassword };
    const campaign = await createCampaign(await api.loginAs(creds), 'Filter campaign');
    await loggedInAs(creds, `/campaigns/${campaign.id}?tab=leads`);
    await pages.campaign.tab('Leads');
    await pages.enrollment.addLeads.click();
    await expect(page).toHaveURL(new RegExp(`enrollIn=${campaign.id}`));
    await pages.leads.waitLoaded();
    await expect(pages.leads.enrollBar).toContainText('Filter campaign');

    await pages.leads.enrollBar.getByRole('button', { name: 'Add all 25 matching this filter' }).click();
    const d = pages.enrollDialog;
    await expect(d.root).toContainText('25 matching the current filter');
    await expect(d.willAdd).toHaveText('Will be added: 22');        // 25 − 2 unsubscribed − 1 bounced
    await expect(d.breakdown).toContainText('Skipped — unsubscribed or bounced: 3');
    await d.confirm.click();
    await expect(d.root).toHaveCount(0);
    await expect(pages.leads.snackBar()).toContainText('22 leads added');
    await expect(pages.leads.enrollBar).toHaveCount(0);              // enroll mode ends after a successful add

    // again: everything is already enrolled
    await page.goto(`/leads?enrollIn=${campaign.id}`);
    await pages.leads.waitLoaded();
    await pages.leads.enrollBar.getByRole('button', { name: 'Add all 25 matching this filter' }).click();
    await expect(d.breakdown).toContainText('Already in this campaign: 22');
    await expect(d.root.getByText('Nothing to add')).toBeVisible();
    await d.root.getByRole('button', { name: 'Cancel' }).click();

    await pages.campaign.goto(campaign.id, 'leads');
    await expect(pages.enrollment.counts).toContainText('22');
  });
});
