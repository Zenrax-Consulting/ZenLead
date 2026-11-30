import { test, expect } from '../../fixtures/test';
import { sendFirstStep } from '../../support/campaigns';
import { postInboundReply } from '../../support/sendgrid';

test('a reply to step 1 is threaded, classified Interested, badges the nav, marks the lead Replied and stops the sequence @regression @critical @F25 @F26 @F27', async ({ pages, seed, api, loggedInAs }) => {
  const s = await seed('gate2');
  const sent = await sendFirstStep(api, s, [0], undefined, 'Reply campaign');
  const lead = sent.leads[0];

  await postInboundReply(api.http, sent.emails[0], { text: 'Sounds good, can we talk on Thursday?', fromName: lead.name });
  await api.test.runPendingJobs('classify');

  await loggedInAs({ email: s.workspaces.main.adminEmail, password: s.workspaces.main.adminPassword }, '/inbox');
  await pages.inbox.goto();
  const row = pages.inbox.thread(lead.name);
  await expect(row).toBeVisible();
  await expect(row).toHaveClass(/unread/);
  await expect(row).toContainText('Interested');
  await expect(row).toContainText('Reply campaign');
  await pages.shell.expectUnread(1);

  const thread = await pages.inbox.open(lead.name);
  await expect(thread.leadName).toHaveText(lead.name);
  await expect(thread.leadStatus).toContainText('Replied');
  await expect(thread.messages).toHaveCount(2);
  await expect(thread.messages.last()).toContainText('can we talk on Thursday');

  const enrollments = await sent.user.ok<{ items: { leadId: string; status: string }[] }>(sent.user.get(`/campaigns/${sent.campaign.id}/enrollments`));
  expect(enrollments.items.find(e => e.leadId === lead.id)?.status).toBe('Replied');
});
