import { test, expect, data } from '../../fixtures/test';

test('create, edit, status rules, duplicate email and soft delete @regression @F12', async ({ page, pages, workspace, loggedInAs }) => {
  await loggedInAs(workspace.admin);
  const leads = pages.leads;
  await leads.waitLoaded();

  const email = data.email('crud');
  await leads.createLead({ name: 'Jane Doe', email, title: 'CTO', companyName: 'Doe Industries', companyDomain: 'doe.example.test' });
  await expect(leads.dialog()).toHaveCount(0);
  await expect(leads.row('Jane Doe')).toContainText('Doe Industries');

  // duplicate email
  await leads.createLead({ name: 'Jane Again', email: email.toUpperCase() });
  await expect(leads.dialog().getByRole('alert')).toBeVisible();
  await leads.dialog().getByRole('button', { name: 'Cancel' }).click();
  await expect(leads.row('Jane Again')).toHaveCount(0);

  // edit name + title + status (New → Contacted is allowed)
  await leads.open('Jane Doe');
  const detail = pages.leadDetail;
  await detail.expectLoaded('Jane Doe');
  await detail.saveEdit({ name: 'Jane Q. Doe', title: 'Chief Technology Officer', status: 'Contacted' });
  await detail.expectLoaded('Jane Q. Doe');
  await expect(detail.statusChip).toHaveText('Contacted');
  await expect(detail.field('Title')).toHaveText('Chief Technology Officer');

  // invalid transitions are not offered: Contacted can never go back to New
  await detail.edit.click();
  await page.locator('form.edit-form').getByRole('combobox', { name: 'Status' }).click();
  await expect(page.getByRole('option', { name: 'New', exact: true })).toHaveCount(0);
  await expect(page.getByRole('option', { name: 'Replied' })).toBeVisible();
  await page.keyboard.press('Escape');
  await page.locator('form.edit-form').getByRole('button', { name: 'Cancel' }).click();

  // soft delete
  await detail.confirmDelete();
  await expect(page).toHaveURL(/\/leads(\?.*)?$/);
  await leads.waitLoaded();
  await expect(leads.row('Jane Q. Doe')).toHaveCount(0);
});

test('a suppressed lead is terminal: no other status is offered @regression @F12', async ({ page, pages, seed, loggedInAs }) => {
  const s = await seed('gate2');
  await loggedInAs({ email: s.workspaces.main.adminEmail, password: s.workspaces.main.adminPassword });
  await pages.leads.open('Hugo Tester');                         // Unsubscribed in the seed
  await pages.leadDetail.edit.click();
  await page.locator('form.edit-form').getByRole('combobox', { name: 'Status' }).click();
  await expect(page.getByRole('option')).toHaveText(['Unsubscribed']);
});
