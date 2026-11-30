import { test, data } from '../../fixtures/test';
import { NOT_APPROVED } from '../../pages';

test('rejected registration cannot sign in; the used link shows a clear page @regression @F20', async ({ pages, seed, mailbox, api }) => {
  const s = await seed('gate2');
  const main = s.workspaces.main;
  const email = data.email('rejected');
  const password = data.password();
  const ws = await api.findWorkspace(main.name);
  await api.register(ws!.id, email, password, 'Rex Rejected');

  const request = await mailbox.waitForEmail({ to: main.adminEmail, bodyContains: email });
  const link = mailbox.link(request, /\/approve\?token=/);

  // the approval page is public: the token is the credential
  await pages.approve.open(link);
  await pages.approve.reject.click();
  await pages.approve.expectTitle('Rejected');

  await pages.login.goto();
  await pages.login.login(email, password);
  await pages.login.expectError(NOT_APPROVED);

  await pages.approve.open(link);
  await pages.approve.expectTitle('Link already used');

  await pages.approve.open('/approve?token=not-a-real-token');
  await pages.approve.expectTitle(/Link not valid|Something went wrong/);
});
