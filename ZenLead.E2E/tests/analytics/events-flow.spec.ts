import { test, expect } from '../../fixtures/test';
import { sendFirstStep } from '../../support/campaigns';
import { DAY_MS } from '../../support/data';
import { postEvents } from '../../support/sendgrid';

const iso = (d: Date) => d.toISOString().slice(0, 10);

test('signed delivered/open/bounce events update the campaign view; the bounced lead is suppressed @regression @F28', async ({ page, pages, seed, loggedInAs, api }) => {
  const s = await seed('gate2');
  const sent = await sendFirstStep(api, s, [0, 1], undefined, 'Events campaign');
  const [opener, bouncer] = sent.leads;
  const now = await api.test.serverNow();

  await postEvents(api.http, now, [
    { type: 'delivered', email: sent.emails[0] },
    { type: 'open', email: sent.emails[0] },
    { type: 'bounce', email: sent.emails[1] }
  ]);

  const range = `?from=${iso(new Date(now.getTime() - DAY_MS))}&to=${iso(now)}`;
  await loggedInAs({ email: s.workspaces.main.adminEmail, password: s.workspaces.main.adminPassword }, `/analytics/campaigns/${sent.campaign.id}${range}`);
  const a = pages.analytics;
  await a.waitLoaded();
  await expect(a.tileValue('sent')).toHaveText('2');
  await expect(a.tileValue('delivered')).toHaveText('1');
  await expect(a.tileValue('opened')).toHaveText('1');
  await expect(a.tileValue('bounced')).toHaveText('1');

  const lead = await sent.user.ok<{ status: string }>(sent.user.get(`/leads/${bouncer.id}`));
  expect(lead.status).toBe('Bounced');
  await page.goto(`/campaigns/${sent.campaign.id}?tab=leads`);
  await pages.campaign.tab('Leads');
  await expect(pages.enrollment.row(bouncer.name)).toContainText('Bounced');
  await expect(pages.enrollment.row(opener.name)).toContainText('Active');

  // a second open of the same message (new sg_event_id) counts the message once
  await postEvents(api.http, await api.test.serverNow(), [{ type: 'open', email: sent.emails[0] }]);
  await page.goto(`/analytics/campaigns/${sent.campaign.id}${range}`);
  await a.waitLoaded();
  await expect(a.tileValue('opened')).toHaveText('1');
});
