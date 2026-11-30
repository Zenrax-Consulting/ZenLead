import { test, expect } from '../../fixtures/test';

test.describe('reclassify and filters @F27', () => {
  test('confirming a needs-review thread clears the flag; manual relabel changes the chip @regression @F27', async ({ page, pages, seed, loggedInAs }) => {
    const s = await seed('inbox');
    await loggedInAs({ email: s.workspaces.main.adminEmail, password: s.workspaces.main.adminPassword }, `/inbox/${s.threadIds.needsReview}`);
    const thread = pages.thread;
    await expect(thread.reviewBanner).toBeVisible();
    await expect(thread.reviewBanner).toContainText('Unsubscribe');
    await thread.reclassify('Not interested');
    await expect(thread.reviewBanner).toHaveCount(0);

    await page.reload();
    await expect(thread.labelButton).toContainText('Not interested');
    await pages.inbox.filter('Needs review');
    await expect(page).toHaveURL(/filter=needsReview/);
    await expect(pages.inbox.threads()).toHaveCount(0);
  });

  test('filters by classification, unread and campaign map to the URL @regression @F27', async ({ page, pages, seed, loggedInAs }) => {
    const s = await seed('inbox');
    await loggedInAs({ email: s.workspaces.main.adminEmail, password: s.workspaces.main.adminPassword }, '/inbox');
    const inbox = pages.inbox;
    await inbox.goto();
    await expect(inbox.threads()).toHaveCount(3);                // threads with a reply (sent-only threads are not listed)

    await inbox.filter('Interested');
    await expect(page).toHaveURL(/filter=Interested/);
    await expect(inbox.threads()).toHaveCount(1);

    await inbox.filter('Unread');
    await expect(page).toHaveURL(/filter=unread/);
    await expect(inbox.threads()).toHaveCount(3);

    await inbox.filter('Needs review');
    await expect(inbox.threads()).toHaveCount(1);

    await inbox.filter('All');
    await inbox.filterCampaign('Inbox outreach');
    await expect(page).toHaveURL(new RegExp(`campaignId=${s.inboxCampaignId}`));
    await expect(inbox.threads()).toHaveCount(3);

    // the URL alone restores the view
    await inbox.goto('?filter=Unsubscribe');
    await expect(inbox.threads()).toHaveCount(2);                // the confident one and the needs-review one
  });
});
