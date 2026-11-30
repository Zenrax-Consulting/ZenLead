import { test, expect } from '../../fixtures/test';

// BUG (found by T07, docs/parking-lot.md): the campaigns feature imports only ReactiveFormsModule (via SharedModule), so the
// `<form (ngSubmit)>` in NewCampaignDialog (and the campaign picker's "New campaign" form) has no NgForm: pressing Create does a
// native form submit, the page reloads and no POST /campaigns is sent. Un-fixme when the campaigns module imports FormsModule
// (or the forms use [formGroup]).
test.fixme('New campaign dialog creates the campaign and opens it @regression @critical @F24', async ({ page, pages, workspace, loggedInAs }) => {
  await loggedInAs(workspace.admin, '/campaigns');
  await pages.campaigns.goto();
  await pages.campaigns.create('From the dialog');
  await expect(pages.campaign.heading).toHaveText('From the dialog');
  await expect(page).toHaveURL(/\/campaigns\/[0-9a-f-]{36}/);
});

test.fixme('the campaign picker can create a new campaign by name @regression @F24', async ({ page, pages, seed, loggedInAs }) => {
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
