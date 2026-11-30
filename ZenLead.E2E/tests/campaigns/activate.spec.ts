import { test, expect, data } from '../../fixtures/test';
import { activate, createCampaign, enroll, seededLead } from '../../support/campaigns';
import { DAY_MS } from '../../support/data';

const anchor = () => new Date(process.env.E2E_CLOCK_ANCHOR!);

test.describe('activation and sending @F23 @F24', () => {
  test('activation lists every problem; fixed campaign activates, sends step 1 with unsubscribe, step 2 after 3 days @regression @critical @F23 @F24', async ({ page, pages, seed, loggedInAs, api, mailbox }) => {
    const s = await seed('gate2');
    const creds = { email: s.workspaces.main.adminEmail, password: s.workspaces.main.adminPassword };
    // created with the default window (weekdays 09:00–17:00) and no steps; the shared clock sits on a Monday 10:00
    const user = await api.loginAs(creds);
    const created = await createCampaign(user, `Activate ${data.uid()}`, [], { start: '09:00', end: '17:00', days: 'Weekdays' });
    const campaignId = created.id;
    await loggedInAs(creds, `/campaigns/${campaignId}`);
    const c = pages.campaign;

    // an empty campaign can't be activated: the problems dialog lists why and offers a fix
    // the confirm step is shown first; the server's validation answers when Activate is pressed
    await c.activate.click();
    await page.getByRole('dialog').getByRole('button', { name: 'Activate' }).click();
    const problems = page.getByRole('dialog');
    await expect(problems.getByRole('heading')).toHaveText("This campaign can't be activated yet");
    await expect(problems.locator('li')).not.toHaveCount(0);
    await expect(problems.locator('li').first()).toContainText(/step/i);
    await problems.getByRole('button', { name: 'Close' }).click();

    // unknown tokens are refused when the step saves, with the list of known ones
    await c.addStep.click();
    const one = c.step(1);
    await one.subject.fill('Hi {{favouriteColour}}');
    await one.subject.blur();
    await expect(one.saveState).toContainText("Couldn't save — Unknown token(s): {{favouriteColour}}");
    await expect(one.root.getByText(/Unknown token \{\{favouriteColour\}\}/)).toBeVisible();
    const two = await c.addAndFillStep({ delay: 3, subject: 'Following up', body: 'Hi {{firstName|there}}, any thoughts?' });

    await one.fill({ delay: 0, subject: 'Quick question for {{company|your team}}', body: 'Hi {{firstName|there}},\n\nWorth a chat?', ai: true });
    await two.fill({ delay: 3, subject: 'Following up', body: 'Hi {{firstName|there}}, any thoughts?' });

    const lead = seededLead(s, 0);
    await enroll(user, campaignId, [lead.id]);

    await c.activate.click();
    const confirm = page.getByRole('dialog');
    await expect(confirm.getByRole('heading')).toContainText('Activate');
    await expect(confirm).toContainText('1 lead enrolled');
    await expect(confirm.locator('.ai-estimate')).toContainText(/~1 AI calls?/);
    await confirm.getByRole('button', { name: 'Activate' }).click();
    await expect(c.statusChip).toContainText('Active');
    await expect(c.senderChip).toContainText('Sending domain verified');

    // step 1
    await api.test.runSender();
    const first = await mailbox.waitForEmail({ to: lead.email });
    expect(first.headers['List-Unsubscribe']).toMatch(/\/api\/v1\/unsubscribe\//);
    expect(first.headers['List-Unsubscribe-Post']).toBe('List-Unsubscribe=One-Click');
    expect(mailbox.link(first, /\/unsubscribe\//)).toMatch(/^\/unsubscribe\//);
    await c.tab('Leads');
    await pages.enrollment.expectRow(lead.name, 'Active', 'Step 2 of 2');

    // step 2: three days later (absolute time, so a retry lands on the same Thursday)
    await api.test.setClock(new Date(anchor().getTime() + 3 * DAY_MS + 2 * 60 * 60 * 1000));
    await api.test.runSender();
    await expect.poll(() => mailbox.find({ to: lead.email }).length).toBe(2);
    await page.reload();
    await c.tab('Leads');
    await pages.enrollment.expectRow(lead.name, 'Completed', 'All 2 sent');
  });

  // Race-free against other tests' sender runs: lead B is enrolled only after the pause, so nothing but the pause decides
  // whether B is mailed.
  test('pausing stops further sends and resuming restarts them @regression @F23 @F24', async ({ page, pages, seed, loggedInAs, api, mailbox }) => {
    const s = await seed('gate2');
    const creds = { email: s.workspaces.main.adminEmail, password: s.workspaces.main.adminPassword };
    const user = await api.loginAs(creds);
    // step 2 is ten days out (beyond any clock move in the run), so A keeps the campaign Active after step 1
    const campaign = await createCampaign(user, 'Pause me', [
      { delayDays: 0, subject: 'One', body: 'Hi {{firstName|there}}' },
      { delayDays: 10, subject: 'Two', body: 'Again {{firstName|there}}' }
    ]);
    const a = seededLead(s, 1);
    const b = seededLead(s, 2);
    await enroll(user, campaign.id, [a.id]);
    await activate(user, campaign.id);
    await api.test.runSender();
    await mailbox.waitForEmail({ to: a.email, subjectContains: 'One' });

    await loggedInAs(creds, `/campaigns/${campaign.id}`);
    await pages.campaign.pause.click();
    await expect(pages.campaign.statusChip).toContainText('Paused');

    await enroll(user, campaign.id, [b.id]);
    await api.test.runSender();
    await api.test.runSender();
    mailbox.expectNone({ to: b.email });
    await pages.campaign.tab('Leads');
    await expect(pages.enrollment.row(b.name)).toContainText('Paused');

    // resume
    await pages.campaign.activate.click();
    await page.getByRole('dialog').getByRole('button', { name: 'Activate' }).click();
    await expect(pages.campaign.statusChip).toContainText('Active');
    await api.test.runSender();
    await mailbox.waitForEmail({ to: b.email, subjectContains: 'One' });
  });
});
