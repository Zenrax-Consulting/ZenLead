import { test, expect, data } from '../../fixtures/test';
import { AWAITING_APPROVAL } from '../../pages';

test('register → admin approves from the email → user signs in and shares the workspace @regression @critical @F20', async ({ page, pages, seed, mailbox, newSession }) => {
  const s = await seed('gate2');
  const main = s.workspaces.main;
  const user = { name: 'Rita Registrant', email: data.email('register'), password: data.password() };

  await pages.register.goto();
  await pages.register.register({ workspace: main.name, ...user });
  await pages.register.expectPending(main.name);

  // not approved yet
  await pages.login.goto();
  await pages.login.login(user.email, user.password);
  await pages.login.expectError(AWAITING_APPROVAL);

  // the workspace admin gets the request
  const request = await mailbox.waitForEmail({ to: main.adminEmail, bodyContains: user.email });
  const approveLink = mailbox.link(request, /\/approve\?token=/);

  const admin = await newSession({ email: main.adminEmail, password: main.adminPassword }, '/leads');
  await admin.pages.approve.open(approveLink);
  await expect(admin.page.locator('mat-card')).toContainText(user.email);
  await expect(admin.page.locator('mat-card')).toContainText(main.name);
  await admin.pages.approve.approve.click();
  await admin.pages.approve.expectTitle('Approved');

  // the requester is told
  await mailbox.waitForEmail({ to: user.email, subjectContains: /approved/i });

  await pages.login.goto();
  await pages.login.login(user.email, user.password);
  await expect(page).toHaveURL(/\/leads$/);
  await pages.leads.waitLoaded();
  await expect(pages.shell.workspaceName).toHaveText(main.name);
  await expect(pages.leads.rangeLabel()).toContainText('of 25');
  await expect(pages.leads.row('Alice Tester')).toBeVisible();
});
