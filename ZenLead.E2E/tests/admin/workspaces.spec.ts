import { test, expect, data } from '../../fixtures/test';
import { RegisterPage } from '../../pages';

test.describe('super admin workspaces @F21', () => {
  test('creates a workspace that appears in the list and the public register picker; duplicates are refused @regression @critical @F21', async ({ browser, pages, loggedInAs }, info) => {
    const name = data.workspaceName('Zenrax E2E');
    const adminEmail = data.email('newws');
    await loggedInAs('superAdmin');

    await pages.adminWorkspaces.createWorkspace({ name, adminEmail, timeZone: 'Europe/London' });
    await expect(pages.adminWorkspaces.dialog()).toHaveCount(0);
    await pages.adminWorkspaces.expectListed(name, adminEmail);

    await pages.adminWorkspaces.createWorkspace({ name, adminEmail: data.email('dup') });
    await expect(pages.adminWorkspaces.dialog().getByRole('alert')).toContainText(/already exists/i);
    await pages.adminWorkspaces.dialog().getByRole('button', { name: 'Cancel' }).click();

    // the public picker on a signed-out browser
    const anonContext = await browser.newContext({ baseURL: info.project.use.baseURL });
    const anon = await anonContext.newPage();
    const register = new RegisterPage(anon);
    await register.goto();
    await register.pickWorkspace(name);
    await expect(register.workspace).toHaveValue(name);
    await anonContext.close();
  });

  test('super admin has no tenant navigation and tenant URLs lead back to the admin area @regression @critical @F21', async ({ page, pages, loggedInAs }) => {
    await loggedInAs('superAdmin');
    await expect(pages.shell.navLink(/^Workspaces/)).toBeVisible();
    for (const tenant of ['Leads', 'Campaigns', 'Inbox', 'Analytics']) await expect(pages.shell.navLink(new RegExp(`^${tenant}`))).toHaveCount(0);

    await page.goto('/leads');
    await expect(page).toHaveURL(/\/admin\/workspaces$/);
    await page.goto('/campaigns');
    await expect(page).toHaveURL(/\/admin\/workspaces$/);
  });
});
