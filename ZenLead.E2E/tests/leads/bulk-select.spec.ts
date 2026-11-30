import { test, expect } from '../../fixtures/test';

test('selection survives paging and a round-trip to a lead; bulk "Create target profile" opens a suggested profile @regression @F13 @F14', async ({ page, pages, seed, loggedInAs, api }) => {
  const s = await seed('gate2');
  const creds = { email: s.workspaces.main.adminEmail, password: s.workspaces.main.adminPassword };
  const user = await api.loginAs(creds);
  for (const n of ['Zed', 'Zia']) await user.ok(user.post('/leads', { name: `${n} Extra`, email: `${n.toLowerCase()}-${s.runId}@example.test`, title: null }));
  await loggedInAs(creds, '/leads?sort=name');
  const leads = pages.leads;
  await leads.waitLoaded();

  await leads.select('Alice Tester');
  await leads.select('Ben Tester');
  await leads.nextPage();
  await leads.select('Zia Extra');
  await expect(leads.selectionBar).toContainText('3 selected');

  await leads.open('Zia Extra');
  await pages.leadDetail.back.click();
  await expect(page).toHaveURL(/page=2/);
  await leads.waitLoaded();
  await expect(leads.selectionBar).toContainText('3 selected');
  await expect(leads.checkbox('Zia Extra')).toBeChecked();

  await leads.selectionBar.getByRole('button', { name: 'Create target profile' }).click();
  await expect(page).toHaveURL(/\/leads\/profiles\/new$/);
  await expect(pages.targetProfileEdit.banner).toBeVisible();
  await expect(pages.targetProfileEdit.name).not.toHaveValue('');
});
