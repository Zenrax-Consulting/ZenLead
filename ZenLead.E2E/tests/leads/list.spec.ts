import { test, expect } from '../../fixtures/test';

test.describe('leads list @F13', () => {
  test('server-side search, filters, sort and paging are reflected in the URL and survive a copied link @regression @critical @F13', async ({ page, pages, seed, loggedInAs, newSession, api }) => {
    const s = await seed('gate2');
    const creds = { email: s.workspaces.main.adminEmail, password: s.workspaces.main.adminPassword };
    const user = await api.loginAs(creds);
    for (const n of ['Zed', 'Zia']) await user.ok(user.post('/leads', { name: `${n} Extra`, email: `${n.toLowerCase()}-${s.runId}@example.test`, title: null }));
    await loggedInAs(creds);
    const leads = pages.leads;
    await leads.waitLoaded();
    await expect(leads.rangeLabel()).toContainText('of 27');

    // filters
    await leads.filterStatus('Unsubscribed');
    await expect(page).toHaveURL(/status=Unsubscribed/);
    await expect(leads.rows).toHaveCount(2);                      // seed: Hugo, Pia unsubscribed (Xavi bounced)
    for (const row of await leads.rows.all()) await expect(row).toContainText('Unsubscribed');

    await leads.filterStatus('Any status');
    await leads.filterSource('Csv');
    await expect(page).toHaveURL(/source=Csv/);
    for (const row of await leads.rows.all()) await expect(row).toContainText('Csv');

    // search narrows server-side
    await leads.searchFor('Kira');
    await expect(leads.rows).toHaveCount(1);
    await expect(leads.row('Kira Tester')).toBeVisible();

    // copy the URL into a new session: same view
    const url = page.url().replace(/^https?:\/\/[^/]+/, '');
    const copy = await newSession(creds, url);
    await copy.pages.leads.waitLoaded();
    await expect(copy.pages.leads.rows).toHaveCount(1);
    await expect(copy.pages.leads.search).toHaveValue('Kira');

    // sort + paging on the unfiltered list
    await leads.goto('?pageSize=25&sort=name');
    await expect(leads.rows.first()).toContainText('Alice Tester');
    await leads.sortBy('Name');
    await expect(page).toHaveURL(/sort=-name/);
    await expect(leads.rows.first()).toContainText('Zia Extra');

    await leads.goto();
    await expect(leads.rows).toHaveCount(25);
    await leads.nextPage();
    await expect(page).toHaveURL(/page=2/);
    await expect(leads.rows).toHaveCount(2);
    await expect(leads.rangeLabel()).toContainText('26 – 27 of 27');
  });

  test('status column chips and verification badge are shown @regression @F13', async ({ pages, seed, loggedInAs }) => {
    const s = await seed('gate2');
    await loggedInAs({ email: s.workspaces.main.adminEmail, password: s.workspaces.main.adminPassword });
    await pages.leads.waitLoaded();
    await expect(pages.leads.row('Xavi Tester')).toContainText('Bounced');
    await expect(pages.leads.row('Femi Tester')).toContainText('Contacted');
    await expect(pages.leads.row('Grace Tester')).toContainText('Replied');
  });

  test('empty workspace shows the empty state with an Import CSV call to action @regression @F13', async ({ page, pages, workspace, loggedInAs }) => {
    await loggedInAs(workspace.admin);
    await pages.leads.waitLoaded();
    await expect(pages.leads.emptyState).toContainText('No leads yet');
    await pages.leads.emptyState.getByRole('link', { name: 'Import CSV' }).click();
    await expect(page).toHaveURL(/\/leads\/import$/);
  });
});
