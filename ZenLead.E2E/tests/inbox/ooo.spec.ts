import { test, expect } from '../../fixtures/test';
import { sendFirstStep } from '../../support/campaigns';
import { postInboundReply } from '../../support/sendgrid';

test('an out-of-office auto-reply is not a human reply: the sequence keeps going @regression @F26', async ({ pages, seed, api, loggedInAs }) => {
  const s = await seed('gate2');
  const sent = await sendFirstStep(api, s, [3]);
  const lead = sent.leads[0];

  await postInboundReply(api.http, sent.emails[0], { text: 'I am out of the office until next week. [[ooo]]', autoReply: true });
  await api.test.runPendingJobs('classify');

  const enrollments = await sent.user.ok<{ items: { leadId: string; status: string }[] }>(sent.user.get(`/campaigns/${sent.campaign.id}/enrollments`));
  expect(enrollments.items.find(e => e.leadId === lead.id)?.status).toBe('Active');
  const leadNow = await sent.user.ok<{ status: string }>(sent.user.get(`/leads/${lead.id}`));
  expect(leadNow.status).toBe('Contacted');

  await loggedInAs({ email: s.workspaces.main.adminEmail, password: s.workspaces.main.adminPassword }, '/inbox');
  await pages.inbox.goto();
  const thread = await pages.inbox.open(lead.name);
  await expect(thread.messages.last().locator('.auto-reply')).toHaveText(/Auto-reply/);
});
