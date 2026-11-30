import { resolve } from 'node:path';
import { test, expect, data } from '../../fixtures/test';
import { ApprovePage } from '../../pages';

/**
 * Port of tools/gate1-rehearsal/rehearsal.mjs, adapted to the F20 flow (registration needs approval instead of landing signed
 * in). Same steps and screenshots, so the rehearsal script can be retired.
 */
test('Gate 1 rehearsal, ported: register → approve → empty state → duplicate → logout/login → add lead → reload → draft → back → signed-out redirect @regression @critical @F19 @F20 @P1', async ({ page, pages, workspace, mailbox, newSession }) => {
  const out = resolve(__dirname, '../../test-results/gate1', data.RUN_ID);
  const shot = (name: string) => page.screenshot({ path: resolve(out, `${name}.png`), fullPage: true });
  const user = { name: 'Rita Rehearsal', email: data.email('rehearsal'), password: data.password() };

  // 1. register (pending) and get approved by the workspace admin
  await pages.register.goto();
  await pages.register.register({ workspace: workspace.name, ...user });
  await pages.register.expectPending(workspace.name);
  await shot('01-register-pending');
  const request = await mailbox.waitForEmail({ to: workspace.admin.email, bodyContains: user.email });
  const adminSession = await newSession(workspace.admin, '/leads');
  const approve = new ApprovePage(adminSession.page);
  await approve.open(mailbox.link(request, /\/approve\?token=/));
  await approve.approve.click();
  await approve.expectTitle('Approved');

  await pages.login.goto();
  await pages.login.login(user.email, user.password);
  await expect(page).toHaveURL(/\/leads$/);

  // 2. empty state + toolbar
  await expect(pages.leads.emptyState).toBeVisible();
  await expect(pages.shell.accountMenu).toBeVisible();
  await shot('02-leads-empty-state');

  // 3. duplicate registration: the same neutral answer (no account enumeration), the original login keeps working
  const dup = await newSession(workspace.admin, '/leads');
  await dup.context.clearCookies();
  await dup.page.evaluate(() => localStorage.clear());
  await dup.pages.register.goto();
  await dup.pages.register.register({ workspace: workspace.name, name: 'Dup', email: user.email, password: data.password() });
  await dup.pages.register.expectPending(workspace.name);

  // 4. logout, then log back in
  await pages.shell.logout();
  await expect(pages.shell.accountMenu).toHaveCount(0);
  await pages.login.login(user.email, user.password);
  await expect(page).toHaveURL(/\/leads$/);
  await shot('04-logged-in-again');

  // 5. add a lead
  await pages.leads.createLead({ name: 'Jane Doe', email: data.email('jane'), title: 'CTO', companyName: 'Doe Ltd' });
  await expect(pages.leads.row('Jane Doe')).toBeVisible();
  await shot('05-lead-added');

  // 6. reload keeps the session through a silent refresh
  const refresh = page.waitForResponse(r => r.url().includes('/api/v1/auth/refresh') && r.ok());
  await page.reload();
  await refresh;
  await expect(pages.leads.row('Jane Doe')).toBeVisible();
  await expect(page).toHaveURL(/\/leads$/);
  await shot('06-after-reload');

  // 7. generate a draft (fake composer) quickly
  await pages.leads.open('Jane Doe');
  const started = Date.now();
  await pages.leadDetail.generateDraft.click();
  await expect(pages.leadDetail.draftBody).toHaveValue(/Jane/);
  expect(Date.now() - started).toBeLessThan(5_000);
  await expect(pages.leadDetail.draftSubject).not.toHaveValue('');
  await shot('08-draft-generated');

  // 8. back link, then no refresh token → protected page redirects to /login
  await pages.leadDetail.back.click();
  await expect(page).toHaveURL(/\/leads$/);
  await page.evaluate(() => localStorage.removeItem('zenlead_refresh_token'));
  await page.reload();
  await expect(page).toHaveURL(/\/login$/);
  await shot('09-signed-out-redirect');
});
