import { test, expect } from '../../fixtures/test';
import { sendFirstStep } from '../../support/campaigns';

test('unsubscribe link: landing page changes nothing until confirmed; then lead and enrollment stop; revisit is idempotent @regression @critical @F23', async ({ page, pages, seed, api, mailbox }) => {
  const s = await seed('gate2');
  const sent = await sendFirstStep(api, s, [2]);
  const lead = sent.leads[0];
  const link = mailbox.link(sent.emails[0], /\/unsubscribe\//);

  // a prefetch / first open shows the page only
  await pages.unsubscribe.open(link);
  // the address is masked on the public page (first letter + domain)
  await expect(page.locator('mat-card')).toContainText(`${lead.email[0]}***@example.test`);
  const before = await sent.user.ok<{ status: string }>(sent.user.get(`/leads/${lead.id}`));
  expect(before.status).toBe('Contacted');

  await pages.unsubscribe.confirm.click();
  await expect(pages.unsubscribe.title).toHaveText("You've been unsubscribed");

  const after = await sent.user.ok<{ status: string }>(sent.user.get(`/leads/${lead.id}`));
  expect(after.status).toBe('Unsubscribed');
  const enrollments = await sent.user.ok<{ items: { leadId: string; status: string }[] }>(sent.user.get(`/campaigns/${sent.campaign.id}/enrollments`));
  expect(enrollments.items.find(e => e.leadId === lead.id)?.status).toBe('Unsubscribed');

  await pages.unsubscribe.open(link);
  await expect(pages.unsubscribe.title).toHaveText('Already unsubscribed');

  await pages.unsubscribe.open('/unsubscribe/not-a-token');
  await expect(pages.unsubscribe.title).toHaveText('Link not valid');
});
