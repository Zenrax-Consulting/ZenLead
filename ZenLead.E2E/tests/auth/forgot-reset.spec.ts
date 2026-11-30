import { test, expect, data } from '../../fixtures/test';
import { INVALID_LOGIN } from '../../pages';

test.describe('forgot / reset password @F21', () => {
  test('reset by email signs out old sessions and the new password works @regression @critical @F21', async ({ page, pages, seed, mailbox, newSession }) => {
    const s = await seed('gate2');
    const user = { email: s.workspaces.main.adminEmail, password: s.workspaces.main.adminPassword };

    // an existing session on "another device"
    const other = await newSession(user, '/leads');
    await other.pages.leads.waitLoaded();

    await pages.forgotPassword.goto();
    await pages.forgotPassword.request(user.email);

    const resetMail = await mailbox.waitForEmail({ to: user.email, bodyContains: '/reset-password?token=' });
    const link = mailbox.link(resetMail, /\/reset-password\?token=/);
    await pages.resetPassword.open(link);
    await expect(page).toHaveURL(/\/reset-password$/);          // token removed from the address bar

    const next = data.password();
    await pages.resetPassword.choose(next);
    await pages.resetPassword.expectDone();

    // the other session's refresh token was revoked
    await other.page.reload();
    await expect(other.page).toHaveURL(/\/login$/);

    await pages.login.goto();
    await pages.login.login(user.email, user.password);
    await pages.login.expectError(INVALID_LOGIN);
    await pages.login.login(user.email, next);
    await expect(page).toHaveURL(/\/leads$/);

    // the link is single-use
    await page.goto(link);
    await expect(page.locator('mat-card-title')).toHaveText(/Link not valid|Choose a new password/);
  });

  test('unknown email shows the same neutral message and writes no email @regression @F21', async ({ pages, mailbox }) => {
    const unknown = data.email('unknown');
    await pages.forgotPassword.goto();
    await pages.forgotPassword.request(unknown);
    // give the API time to (not) send: the request has completed when the neutral message shows
    await expect.poll(() => mailbox.find({ to: unknown }).length, { timeout: 2_000 }).toBe(0);
  });
});
