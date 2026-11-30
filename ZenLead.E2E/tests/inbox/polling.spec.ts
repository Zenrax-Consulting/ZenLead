import { test, expect } from '../../fixtures/test';
import { sendFirstStep } from '../../support/campaigns';
import { postInboundReply } from '../../support/sendgrid';

// The inbox polls every 30 s while the tab is visible. Playwright's clock (browser-side fake timers) fast-forwards the poll
// instead of waiting for it; the app has no test-only code path.
test.describe('inbox polling @F27', () => {
  test('a new reply appears without reload and the selected thread stays selected @regression @F27', async ({ page, pages, seed, api, loggedInAs }) => {
    const s = await seed('gate2');
    const sent = await sendFirstStep(api, s, [0, 1], undefined, 'Polling campaign');
    const [first, second] = sent.leads;
    await postInboundReply(api.http, sent.emails[0], { text: 'First reply' });
    await api.test.runPendingJobs('classify');

    await page.clock.install();
    await loggedInAs({ email: s.workspaces.main.adminEmail, password: s.workspaces.main.adminPassword }, '/inbox');
    await pages.inbox.goto();
    await pages.inbox.open(first.name);
    await expect(page).toHaveURL(/\/inbox\/[0-9a-f-]{36}/);
    const selectedUrl = page.url();

    await postInboundReply(api.http, sent.emails[1], { text: 'Second reply' });
    await api.test.runPendingJobs('classify');

    const poll = page.waitForResponse(r => r.url().includes('/api/v1/inbox/threads?'));
    await page.clock.fastForward(31_000);
    await poll;
    await expect(pages.inbox.thread(second.name)).toBeVisible();
    expect(page.url()).toBe(selectedUrl);
    await expect(pages.inbox.thread(first.name)).toHaveAttribute('aria-current', 'true');
  });

  test('a hidden tab does not poll @regression @F27', async ({ page, pages, seed, loggedInAs }) => {
    const s = await seed('inbox');
    await page.clock.install();
    await loggedInAs({ email: s.workspaces.main.adminEmail, password: s.workspaces.main.adminPassword }, '/inbox');
    await pages.inbox.goto();

    await page.evaluate(() => {
      Object.defineProperty(document, 'visibilityState', { configurable: true, get: () => 'hidden' });
      document.dispatchEvent(new Event('visibilitychange'));
    });
    let polled = 0;
    page.on('request', r => { if (r.url().includes('/api/v1/inbox/threads?')) polled++; });
    await page.clock.fastForward(95_000);
    await page.evaluate(() => new Promise(r => setTimeout(r, 0)));
    expect(polled).toBe(0);

    await page.evaluate(() => {
      Object.defineProperty(document, 'visibilityState', { configurable: true, get: () => 'visible' });
      document.dispatchEvent(new Event('visibilitychange'));
    });
    const poll = page.waitForRequest(r => r.url().includes('/api/v1/inbox/threads?'));
    await page.clock.fastForward(31_000);
    await poll;
  });
});
