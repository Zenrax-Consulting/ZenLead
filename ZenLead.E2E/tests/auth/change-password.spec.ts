import { test, expect, data } from '../../fixtures/test';

test('change password from the account menu: wrong current rejected, success sends a notice @regression @F21', async ({ page, pages, workspace, loggedInAs, mailbox, api }) => {
  await loggedInAs(workspace.admin);
  await pages.shell.openChangePassword();

  const next = data.password();
  await pages.changePassword.change(`${workspace.admin.password}wrong`, next);
  await expect(pages.changePassword.error).toHaveText('The current password is incorrect.');

  await pages.changePassword.current.fill(workspace.admin.password);
  await pages.changePassword.submit.click();
  await pages.changePassword.expectSuccess();

  await mailbox.waitForEmail({ to: workspace.admin.email, subjectContains: /password/i, bodyContains: /changed/i });

  // this session continues; the new password works for a fresh login
  await page.reload();
  await expect(page).toHaveURL(/\/account\/password$/);
  await api.login({ email: workspace.admin.email, password: next });
});
