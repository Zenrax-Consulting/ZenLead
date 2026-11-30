import { test, expect } from '../../fixtures/test';

test.describe('session refresh @F19', () => {
  test('reloading /leads stays signed in via silent refresh @regression @F19', async ({ page, pages, seed, loggedInAs }) => {
    const s = await seed('gate2');
    await loggedInAs({ email: s.workspaces.main.adminEmail, password: s.workspaces.main.adminPassword }, '/leads?status=New');
    await pages.leads.waitLoaded();

    const refresh = page.waitForResponse(r => r.url().includes('/api/v1/auth/refresh') && r.ok());
    await page.reload();
    await refresh;
    await expect(page).toHaveURL(/\/leads\?status=New$/);
    await pages.leads.waitLoaded();
    await expect(pages.leads.rows.first()).toBeVisible();
  });

  // The test clock does not move JWT expiry (T00 known limit), so an expired access token is simulated: the API answers 401 once
  // and the interceptor must refresh and retry transparently.
  test('an expired access token is refreshed transparently on the next call @regression @F19', async ({ page, pages, seed, loggedInAs }) => {
    const s = await seed('gate2');
    await loggedInAs({ email: s.workspaces.main.adminEmail, password: s.workspaces.main.adminPassword });
    await pages.leads.waitLoaded();

    let expiredOnce = false;
    await page.route('**/api/v1/leads?**', async route => {
      if (!expiredOnce) {
        expiredOnce = true;
        await route.fulfill({ status: 401, headers: { 'WWW-Authenticate': 'Bearer error="invalid_token", error_description="The token expired"' }, body: '' });
      } else await route.continue();
    });
    const refresh = page.waitForResponse(r => r.url().includes('/api/v1/auth/refresh'));
    await pages.leads.filterStatus('New');
    expect((await refresh).ok()).toBe(true);
    expect(expiredOnce).toBe(true);
    await expect(pages.leads.rows.first()).toBeVisible();
    await expect(page).toHaveURL(/status=New/);
  });

  test('a revoked refresh token sends the user back to login @regression @F19', async ({ page, pages, seed, loggedInAs, newSession }) => {
    const s = await seed('gate2');
    const creds = { email: s.workspaces.main.adminEmail, password: s.workspaces.main.adminPassword };
    await loggedInAs(creds);
    await pages.leads.waitLoaded();

    // changing the password elsewhere revokes every other refresh token
    const other = await newSession(creds, '/account/password');
    await other.pages.changePassword.change(creds.password, `${creds.password}N`);
    await other.pages.changePassword.expectSuccess();

    await page.reload();
    await expect(page).toHaveURL(/\/login$/);
  });

  test.fixme('expired session shows an explanatory message on the login page @regression @F29', async () => {
    // F29.6 (expired-session message) is not built yet: the app redirects to /login silently. See docs/parking-lot.md.
  });
});
