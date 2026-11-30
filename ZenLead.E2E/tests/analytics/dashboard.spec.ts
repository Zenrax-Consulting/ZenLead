import { test, expect } from '../../fixtures/test';
import { DAY_MS } from '../../support/data';

const iso = (d: Date) => d.toISOString().slice(0, 10);

// Presets ("Last 30 days") end today in the browser's calendar, while the app clock is parked on the run's Monday anchor, so
// these tests pass an explicit range built from the server clock.
test.describe('analytics dashboard @F28', () => {
  test('workspace tiles, opens caveat, trend table fallback and campaign drill-down @regression @critical @F28', async ({ page, pages, seed, loggedInAs, api }) => {
    const s = await seed('analytics');
    const now = await api.test.serverNow();
    // ends yesterday: the seeded inbox enrollments become due for step 2 and any test's sender run may send them "today"
    const range = `?from=${iso(new Date(now.getTime() - 35 * DAY_MS))}&to=${iso(new Date(now.getTime() - DAY_MS))}`;
    await loggedInAs({ email: s.workspaces.main.adminEmail, password: s.workspaces.main.adminPassword }, `/analytics${range}`);
    const a = pages.analytics;
    await a.waitLoaded();

    // analytics campaign: 20 sent, 2 bounced, 10 opened; inbox campaign: 5 sent, all delivered, 3 opened, 3 replied
    await expect(a.tileValue('sent')).toHaveText('25');
    await expect(a.tileValue('delivered')).toHaveText('23');
    await expect(a.tileValue('opened')).toHaveText('13');
    await expect(a.tileValue('bounced')).toHaveText('2');
    await expect(a.tile('opened').getByRole('button', { name: /Opened ≈: / })).toBeVisible();   // MPP caveat
    await expect(page.getByText(/Days in Europe\/London/)).toBeVisible();

    await page.getByRole('button', { name: 'View as table' }).first().click();
    await expect(page.locator('table.data-table').first()).toBeVisible();

    const row = a.campaignsTable.locator('tr').filter({ hasText: 'Analytics outreach' });
    await expect(row).toContainText('20');
    await row.getByRole('link', { name: 'Analytics outreach' }).click();
    await expect(page).toHaveURL(new RegExp(`/analytics/campaigns/${s.analyticsCampaignId}\\?from=`));
    await expect(page.getByRole('heading', { name: 'Analytics outreach' })).toBeVisible();
    await expect(a.tileValue('sent')).toHaveText('20');
    await expect(a.tileValue('bounced')).toHaveText('2');
  });

  test('changing the range updates the figures; a start after the end is refused @regression @F28', async ({ page, pages, seed, loggedInAs, api }) => {
    const s = await seed('analytics');
    const now = await api.test.serverNow();
    // the analytics campaign sends every 36 h; its last three sends fall in the last five days (its enrollments are finished,
    // so no other test's sender run can add to it)
    const recent = `?from=${iso(new Date(now.getTime() - 5 * DAY_MS))}&to=${iso(now)}`;
    await loggedInAs({ email: s.workspaces.main.adminEmail, password: s.workspaces.main.adminPassword }, `/analytics/campaigns/${s.analyticsCampaignId}${recent}`);
    const a = pages.analytics;
    await a.waitLoaded();
    await expect(a.tileValue('sent')).toHaveText('3');

    const old = `?from=${iso(new Date(now.getTime() - 60 * DAY_MS))}&to=${iso(new Date(now.getTime() - 40 * DAY_MS))}`;
    await page.goto(`/analytics/campaigns/${s.analyticsCampaignId}${old}`);
    await a.waitLoaded();
    await expect(a.tileValue('sent')).toHaveText('0');

    // custom range with from > to
    await page.locator('mat-button-toggle').filter({ hasText: 'Custom' }).locator('button').click();
    await page.getByPlaceholder('Start date').fill('12/20/2026');
    await page.getByPlaceholder('End date').fill('12/01/2026');
    await page.getByPlaceholder('End date').blur();
    await expect(page.locator('.range-bar .error')).toHaveText(/start date must be on or before the end date/);
  });
});
