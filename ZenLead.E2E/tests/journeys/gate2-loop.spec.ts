import { resolve } from 'node:path';
import { test, expect, data } from '../../fixtures/test';
import { env } from '../../e2e-env';
import { ApprovePage } from '../../pages';
import { createCampaign } from '../../support/campaigns';
import { generateLeadsCsv } from '../../support/csv';
import { DAY_MS } from '../../support/data';
import { postEvents, postInboundReply } from '../../support/sendgrid';
import { clickAndWait } from '../../support/ui';

const iso = (d: Date) => d.toISOString().slice(0, 10);

/**
 * The F31.1 UAT script as one test, through the UI except for the webhook simulation and job triggers. Screenshots of every
 * step go to test-results/gate2/<run>/ so they can be attached as UAT evidence.
 */
test.describe.configure({ mode: 'serial' });

test('Gate 2 loop: workspace → register → approve → reset → discovery + CSV → AI campaign → send → reply → inbox answer → events → analytics @regression @critical @F20 @F21 @F14 @F16 @F24 @F23 @F25 @F26 @F27 @F28', async ({ page, pages, api, mailbox }, info) => {
  test.setTimeout(300_000);
  const evidence = resolve(__dirname, '../../test-results/gate2', data.RUN_ID);
  let n = 0;
  const shot = async (name: string, p = page) => {
    n += 1;
    await p.screenshot({ path: resolve(evidence, `${String(n).padStart(2, '0')}-${name}.png`), fullPage: true });
  };

  const wsName = data.workspaceName('Zenrax E2E');
  const admin = { name: 'Gina Gate', email: data.email('gate2-admin'), password: data.password() };

  // 1. super admin creates the workspace
  await test.step('super admin creates the workspace', async () => {
    await pages.login.goto();
    await pages.login.login(env.superAdminEmail, env.superAdminPassword);
    await expect(page).toHaveURL(/\/admin\/workspaces$/);
    await pages.adminWorkspaces.createWorkspace({ name: wsName, adminEmail: admin.email, timeZone: 'Europe/London' });
    await pages.adminWorkspaces.expectListed(wsName, admin.email);
    await shot('workspace-created');
    await pages.shell.logout();
  });

  // 2–3. the admin registers and approves their own request from the email
  await test.step('admin registers and approves from the email', async () => {
    await pages.register.goto();
    await pages.register.register({ workspace: wsName, ...admin });
    await pages.register.expectPending(wsName);
    await shot('registration-pending');
    const request = await mailbox.waitForEmail({ to: admin.email, bodyContains: '/approve?token=' });
    const approve = new ApprovePage(page);
    await approve.open(mailbox.link(request, /\/approve\?token=/));
    await approve.approve.click();
    await approve.expectTitle('Approved');
    await shot('approved');
  });

  // 4. forgot / reset once
  await test.step('forgot and reset the password', async () => {
    await pages.forgotPassword.goto();
    await pages.forgotPassword.request(admin.email);
    const reset = await mailbox.waitForEmail({ to: admin.email, bodyContains: '/reset-password?token=' });
    await pages.resetPassword.open(mailbox.link(reset, /\/reset-password\?token=/));
    admin.password = data.password();
    await pages.resetPassword.choose(admin.password);
    await pages.resetPassword.expectDone();
    await pages.login.goto();
    await pages.login.login(admin.email, admin.password);
    await expect(page).toHaveURL(/\/leads$/);
    await shot('signed-in-empty');
  });

  // 5. target profile + discovery
  await test.step('target profile and discovery run', async () => {
    await page.goto('/leads/profiles/new');
    await pages.targetProfileEdit.name.fill('Software buyers');
    await pages.targetProfileEdit.addChips('Industries', ['Software']);
    await pages.targetProfileEdit.saveAndReturn();
    await pages.targetProfiles.goto();
    const dialog = await pages.targetProfiles.run('Software buyers');
    await dialog.max.fill('5');
    await clickAndWait(page, dialog.start, /\/target-profiles\/.+\/runs/);
    await api.test.runPendingJobs('discovery');
    await expect(dialog.status).toHaveText('Completed', { timeout: 15_000 });
    await shot('discovery-completed');
    await dialog.close();
  });

  // 6. CSV import (allow-listed addresses, so campaign mail can be sent to them)
  const csv = generateLeadsCsv({ rows: 3, dir: info.outputPath('csv') });
  await test.step('CSV import', async () => {
    await pages.importWizard.goto();
    await pages.importWizard.upload(csv.path);
    await pages.importWizard.continue.click();
    await clickAndWait(page, pages.importWizard.start, /\/leads\/import\/.+\/start/);
    await api.test.runPendingJobs('csv');
    await expect(pages.importWizard.resultCount('Imported')).toHaveText('3', { timeout: 30_000 });
    await shot('csv-imported');
  });

  // 7. campaign with an AI-personalised step; created through the API because the New campaign dialog is broken
  //    (campaigns/new-campaign.spec.ts), then built, enrolled and activated in the UI.
  const user = await api.loginAs({ email: admin.email, password: admin.password });
  const campaign = await createCampaign(user, 'Gate 2 outreach', [], { start: '09:00', end: '17:00', days: 'Weekdays' });
  await test.step('build, enroll and activate the campaign', async () => {
    await pages.campaign.goto(campaign.id);
    await pages.campaign.addAndFillStep({ delay: 0, subject: 'Quick question for {{company|your team}}', body: 'Hi {{firstName|there}},\n\nWould a short call help?', ai: true });
    await pages.campaign.addAndFillStep({ delay: 3, subject: 'Following up', body: 'Hi {{firstName|there}}, any thoughts?' });
    await shot('campaign-built');

    await page.goto('/leads?source=Csv');
    await pages.leads.waitLoaded();
    await pages.leads.selectAllOnPage();
    await pages.leads.selectionBar.getByRole('button', { name: 'Add to campaign' }).click();
    await page.getByRole('dialog').getByRole('navigation', { name: 'Campaigns' }).getByText('Gate 2 outreach', { exact: true }).click();
    await expect(pages.enrollDialog.willAdd).toHaveText('Will be added: 3');
    await pages.enrollDialog.confirm.click();
    await expect(pages.enrollDialog.root).toHaveCount(0);

    await pages.campaign.goto(campaign.id);
    await pages.campaign.activate.click();
    const confirm = page.getByRole('dialog');
    await expect(confirm.locator('.ai-estimate')).toBeVisible();
    await shot('activation-confirm');
    await confirm.getByRole('button', { name: 'Activate' }).click();
    await expect(pages.campaign.statusChip).toContainText('Active');
  });

  // 8. send
  const target = csv.emails[0];
  const sent = await test.step('sender run: email in the mailbox', async () => {
    await api.test.runSender();
    const email = await mailbox.waitForEmail({ to: target });
    expect(email.headers['List-Unsubscribe']).toBeTruthy();
    await pages.campaign.tab('Leads');
    await expect(pages.enrollment.tableRows()).toHaveCount(3);
    await shot('step1-sent');
    return email;
  });

  // 9. reply → classified thread → answer from the inbox
  await test.step('reply arrives, is classified, answered from the inbox', async () => {
    await postInboundReply(api.http, sent, { text: 'Yes please, send me some times.' });
    await api.test.runPendingJobs('classify');
    await pages.inbox.goto();
    const row = pages.inbox.threads().first();
    await expect(row).toContainText('Interested');
    await pages.shell.expectUnread(1);
    await shot('inbox-thread');
    await row.click();
    await pages.thread.reply('Great — how about Thursday at 10:00?');
    await mailbox.waitForEmail({ to: target, bodyContains: 'Thursday at 10:00' });
    await shot('inbox-answered');
  });

  // 10. events → analytics
  await test.step('event batch shows up in analytics', async () => {
    const now = await api.test.serverNow();
    await postEvents(api.http, now, [{ type: 'delivered', email: sent }, { type: 'open', email: sent }]);
    await page.goto(`/analytics?from=${iso(new Date(now.getTime() - DAY_MS))}&to=${iso(now)}`);
    await pages.analytics.waitLoaded();
    await expect(pages.analytics.tileValue('sent')).toHaveText('3');
    await expect(pages.analytics.tileValue('delivered')).toHaveText('1');
    await expect(pages.analytics.tileValue('opened')).toHaveText('1');
    await expect(pages.analytics.tileValue('replied')).toHaveText('1');
    await shot('analytics');
  });

});
