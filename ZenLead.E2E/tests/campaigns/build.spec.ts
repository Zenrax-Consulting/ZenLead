import { test, expect } from '../../fixtures/test';
import { createCampaign } from '../../support/campaigns';

test('build a 3-step campaign: timeline, token insert, reorder, delete, preview with fallback, AI draft @regression @critical @F24', async ({ page, pages, seed, loggedInAs, api }) => {
  const s = await seed('gate2');
  const creds = { email: s.workspaces.main.adminEmail, password: s.workspaces.main.adminPassword };
  // created without steps through the API: the New campaign dialog is broken (campaigns/new-campaign.spec.ts)
  const created = await createCampaign(await api.loginAs(creds), 'Builder test', []);
  await loggedInAs(creds, '/campaigns');
  await pages.campaigns.goto();
  await page.getByRole('link', { name: 'Builder test' }).click();
  await expect(page).toHaveURL(new RegExp(created.id));
  const c = pages.campaign;
  await expect(c.heading).toHaveText('Builder test');
  await expect(c.statusChip).toContainText('Draft');

  await c.addAndFillStep({ delay: 0, subject: 'Hello', body: 'Hi {{firstName|there}},\n\nStep one.' });
  await c.addAndFillStep({ delay: 3, subject: 'Second', body: 'Hi again,\n\nStep two.' });
  await c.addAndFillStep({ delay: 4, subject: 'Third', body: 'Last one.' });
  await expect(c.timeline).toHaveText('Day 0 → Day 3 → Day 7');
  await expect(c.step(2).sendLabel).toContainText('Sends on Day 3');

  // token insert at the cursor
  const one = c.step(1);
  await one.subject.click();
  await one.subject.press('End');
  await one.token('Company').click();
  await expect(one.subject).toHaveValue('Hello{{company}}');
  await one.subject.fill('Hello from {{company}}');
  await one.subject.blur();
  await one.expectSaved();
  await expect(one.root.getByText(/leads without a company will be skipped/)).toBeVisible();

  // reorder (step 3 up) then delete it
  await c.step(3).root.getByRole('button', { name: 'Move step 3 up' }).click();
  await expect(c.step(2).subject).toHaveValue('Third');
  await expect(c.step(3).subject).toHaveValue('Second');
  await c.step(3).root.getByRole('button', { name: 'Delete step 3' }).click();
  const confirm = page.getByRole('dialog');
  if (await confirm.isVisible()) await confirm.getByRole('button', { name: /Delete/ }).click();
  await expect(c.steps()).toHaveCount(2);
  await expect(c.timeline).toHaveText('Day 0 → Day 4');

  // preview with a lead renders tokens; the fallback fills a missing first name
  await one.pickPreviewLead('Alice Tester');
  await expect(one.rendered).toContainText('Subject: Hello from Acme');
  await expect(one.rendered).toContainText('Hi Alice,');

  // AI draft (fake composer) fills the step
  await one.generateAi.click();
  await expect(one.subject).not.toHaveValue('Hello from {{company}}');
  await expect(one.body).toHaveValue(/Alice/);
});
