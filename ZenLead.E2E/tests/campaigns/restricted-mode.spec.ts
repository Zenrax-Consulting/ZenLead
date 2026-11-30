import { test, expect } from '../../fixtures/test';
import { activate, createCampaign, enroll } from '../../support/campaigns';

test('a lead outside the allow-list is never mailed and the enrollment says why @regression @critical @F23', async ({ pages, seed, loggedInAs, api, mailbox }) => {
  const s = await seed('gate2');
  const creds = { email: s.workspaces.main.adminEmail, password: s.workspaces.main.adminPassword };
  const user = await api.loginAs(creds);
  const outsider = `prospect-${s.runId}@realdomain.invalid`;
  const lead = await user.ok<{ id: string }>(user.post('/leads', { name: 'Real Prospect', email: outsider, title: 'CEO' }));
  const campaign = await createCampaign(user, 'Restricted check');
  await enroll(user, campaign.id, [lead.id]);
  await activate(user, campaign.id);

  await api.test.runSender();

  mailbox.expectNone({ to: outsider });
  await loggedInAs(creds, `/campaigns/${campaign.id}?tab=leads`);
  await pages.campaign.tab('Leads');
  const row = pages.enrollment.row('Real Prospect');
  await expect(row).toContainText('Failed');
  await expect(row).toContainText('Blocked by the recipient allow-list');
});
