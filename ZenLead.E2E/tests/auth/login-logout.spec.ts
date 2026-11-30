import { test, expect } from '../../fixtures/test';
import { INVALID_LOGIN } from '../../pages';

test.describe('login and logout @F19', () => {
  test('valid login opens the shell; wrong password shows the generic error @regression @critical @F19', async ({ page, pages, seed }) => {
    const s = await seed('gate2');
    const admin = s.workspaces.main;

    await pages.login.goto();
    await pages.login.login(admin.adminEmail, `${admin.adminPassword}x`);
    await pages.login.expectError(INVALID_LOGIN);
    await expect(page).toHaveURL(/\/login$/);

    // unknown account: same message, nothing to tell accounts apart
    await pages.login.login(`nobody-${s.runId}@example.test`, admin.adminPassword);
    await pages.login.expectError(INVALID_LOGIN);

    await pages.login.login(admin.adminEmail, admin.adminPassword);
    await expect(page).toHaveURL(/\/leads$/);
    await expect(pages.shell.accountMenu).toBeVisible();
  });

  test('logout clears the session; Back does not show data @regression @critical @F19', async ({ page, pages, seed, loggedInAs }) => {
    const s = await seed('gate2');
    await loggedInAs({ email: s.workspaces.main.adminEmail, password: s.workspaces.main.adminPassword });
    await pages.leads.waitLoaded();
    await expect(pages.leads.rows.first()).toBeVisible();

    await pages.shell.logout();
    expect(await page.evaluate(() => localStorage.getItem('zenlead_refresh_token'))).toBeNull();

    await page.goBack();
    await expect(page).toHaveURL(/\/login$/);
    await expect(page.locator('tr.mat-mdc-row')).toHaveCount(0);

    await page.reload();
    await expect(page).toHaveURL(/\/login$/);
  });
});
