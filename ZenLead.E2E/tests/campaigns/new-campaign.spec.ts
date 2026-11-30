import { test, expect } from '../../fixtures/test';

test('New campaign dialog creates the campaign and opens it @regression @critical @F24', async ({ page, pages, workspace, loggedInAs }) => {
  await loggedInAs(workspace.admin, '/campaigns');
  await pages.campaigns.goto();
  await pages.campaigns.create('From the dialog');
  await expect(pages.campaign.heading).toHaveText('From the dialog');
  await expect(page).toHaveURL(/\/campaigns\/[0-9a-f-]{36}/);
});

test('the campaign picker can create a new campaign by name @regression @F24', async ({ page, pages, seed, loggedInAs }) => {
  const s = await seed('gate2');
  await loggedInAs({ email: s.workspaces.main.adminEmail, password: s.workspaces.main.adminPassword }, '/leads?sort=name');
  await pages.leads.waitLoaded();
  await pages.leads.select('Alice Tester');
  await pages.leads.selectionBar.getByRole('button', { name: 'Add to campaign' }).click();
  const dialog = page.getByRole('dialog');
  await dialog.getByLabel('New campaign name').fill('Picked new');
  await dialog.getByRole('button', { name: 'New campaign' }).click();
  await expect(pages.enrollDialog.root).toContainText('Add leads to Picked new');
});
