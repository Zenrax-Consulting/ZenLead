import { test, expect } from '../../fixtures/test';
import { sendFirstStep } from '../../support/campaigns';
import { postInboundReply } from '../../support/sendgrid';

test('a reply asking to unsubscribe stops the enrollment and unsubscribes the lead @regression @F26', async ({ pages, seed, api, loggedInAs }) => {
  const s = await seed('gate2');
  const sent = await sendFirstStep(api, s, [1]);
  const lead = sent.leads[0];

  await postInboundReply(api.http, sent.emails[0], { text: 'Please take me off your list. [[unsubscribe]]' });
  await api.test.runPendingJobs('classify');

  const leadNow = await sent.user.ok<{ status: string }>(sent.user.get(`/leads/${lead.id}`));
  expect(leadNow.status).toBe('Unsubscribed');
  const enrollments = await sent.user.ok<{ items: { leadId: string; status: string }[] }>(sent.user.get(`/campaigns/${sent.campaign.id}/enrollments`));
  // the enrollment stops (a human replied); the suppression itself is on the lead
  expect(['Replied', 'Unsubscribed']).toContain(enrollments.items.find(e => e.leadId === lead.id)?.status);

  await loggedInAs({ email: s.workspaces.main.adminEmail, password: s.workspaces.main.adminPassword }, '/inbox');
  await pages.inbox.goto();
  await expect(pages.inbox.thread(lead.name)).toContainText('Unsubscribe');
});
