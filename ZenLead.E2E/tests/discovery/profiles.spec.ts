import { test, expect } from '../../fixtures/test';

test.describe('target profiles @F14', () => {
  test('create with criteria chips, edit, delete @regression @F14', async ({ page, pages, workspace, loggedInAs }) => {
    await loggedInAs(workspace.admin, '/leads/profiles');
    await pages.targetProfiles.goto();
    await expect(pages.targetProfiles.page.locator('.empty-state')).toBeVisible();

    await pages.targetProfiles.newProfile.click();
    const edit = pages.targetProfileEdit;
    await edit.name.fill('Software CTOs');
    await edit.addChips('Job titles', ['CTO', 'VP Sales']);
    await edit.addChips('Industries', ['Software']);
    await expect(edit.chips('Job titles')).toHaveText([/CTO/, /VP Sales/]);
    await edit.removeChip('VP Sales');
    await edit.saveAndReturn();

    const row = pages.targetProfiles.row('Software CTOs');
    await expect(row).toContainText('CTO');
    await expect(row).toContainText('Software');

    await row.getByRole('button', { name: 'Edit' }).click();
    await expect(edit.name).toHaveValue('Software CTOs');
    await edit.name.fill('Software leaders');
    await edit.addChips('Countries', ['GB']);
    await edit.saveAndReturn();
    await expect(pages.targetProfiles.row('Software leaders')).toContainText('GB');

    await pages.targetProfiles.deleteProfile('Software leaders');
    await expect(page.locator('.empty-state')).toBeVisible();
  });

  test('suggested from a lead: unsaved until edited and saved @regression @F14', async ({ page, pages, seed, loggedInAs }) => {
    const s = await seed('gate2');
    await loggedInAs({ email: s.workspaces.main.adminEmail, password: s.workspaces.main.adminPassword });
    await pages.leads.open('Alice Tester');
    await pages.leadDetail.createProfile.click();
    await expect(page).toHaveURL(/\/leads\/profiles\/new$/);
    const edit = pages.targetProfileEdit;
    await expect(edit.banner).toBeVisible();
    await expect(edit.chips('Industries')).toContainText(['Software']);

    // not saved yet: leaving through Cancel keeps only the seeded profile
    await page.getByRole('button', { name: 'Cancel' }).click();
    await expect(page).toHaveURL(/\/leads\/profiles$/);
    await expect(pages.targetProfiles.heading).toBeVisible();
    await expect(pages.targetProfiles.tableRows()).toHaveCount(1);

    await pages.leads.goto();
    await pages.leads.open('Alice Tester');
    await pages.leadDetail.createProfile.click();
    await edit.name.fill('Like Alice');
    await edit.saveAndReturn();
    await expect(pages.targetProfiles.row('Like Alice')).toBeVisible();
  });
});
