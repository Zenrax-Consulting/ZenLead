import { test, expect } from '../../fixtures/test';
import { env } from '../../e2e-env';

// Every PR, < 3 min. One workspace per test (seeded), so they run in parallel.
test.describe('smoke', () => {
  test('app loads and a user logs in through the form, sees leads, logs out @smoke @critical @F19', async ({ page, pages, seed }) => {
    const s = await seed('gate2');
    const admin = s.workspaces.main;

    await pages.login.goto();
    await pages.login.login(admin.adminEmail, admin.adminPassword);

    await expect(page).toHaveURL(/\/leads$/);
    await pages.leads.waitLoaded();
    await expect(pages.leads.rows).toHaveCount(25);
    await expect(pages.shell.workspaceName).toHaveText(admin.name);

    await pages.shell.logout();
    await expect(pages.shell.accountMenu).toHaveCount(0);
  });

  test('super admin lands on /admin/workspaces @smoke @critical @F21', async ({ page, pages }) => {
    await pages.login.goto();
    await pages.login.login(env.superAdminEmail, env.superAdminPassword);
    await expect(page).toHaveURL(/\/admin\/workspaces$/);
    await expect(pages.adminWorkspaces.heading).toBeVisible();
    await expect(pages.shell.workspaceName).toHaveText('Platform admin');
  });

  test('signed-out deep link goes to /login @smoke @critical @F19', async ({ page }) => {
    await page.goto('/campaigns');
    await expect(page).toHaveURL(/\/login$/);
    await page.goto('/leads/00000000-0000-0000-0000-000000000001');
    await expect(page).toHaveURL(/\/login$/);
  });
});
