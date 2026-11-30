import { test, expect } from '../../fixtures/test';
import { sendFirstStep } from '../../support/campaigns';
import { postInboundReply } from '../../support/sendgrid';

test('opening a thread marks it read; a reply from the composer is emailed in-thread and shows in the conversation @regression @critical @F27', async ({ pages, seed, api, loggedInAs, mailbox }) => {
  const s = await seed('gate2');
  const sent = await sendFirstStep(api, s, [4]);
  const lead = sent.leads[0];
  const inboundId = await postInboundReply(api.http, sent.emails[0], { text: 'Interesting. What does it cost?' });
  await api.test.runPendingJobs('classify');

  await loggedInAs({ email: s.workspaces.main.adminEmail, password: s.workspaces.main.adminPassword }, '/inbox');
  await pages.inbox.goto();
  await pages.shell.expectUnread(1);
  const thread = await pages.inbox.open(lead.name);
  await expect(pages.inbox.thread(lead.name)).not.toHaveClass(/unread/);
  await pages.shell.expectUnread(0);

  const text = `Thanks ${lead.name.split(' ')[0]}, pricing starts at £100 a month.`;
  await thread.reply(text);

  const reply = await mailbox.waitForEmail({ to: lead.email, bodyContains: 'pricing starts at' });
  expect(reply.subject).toMatch(/^Re: /);
  expect(reply.headers['In-Reply-To']).toBe(inboundId);
  expect(reply.headers['References']).toContain(inboundId);
  await expect(thread.messages.last()).toContainText(text);
  await expect(thread.messages.last()).toHaveClass(/outbound/);
});
