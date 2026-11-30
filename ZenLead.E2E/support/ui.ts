import { expect, type Locator, type Page, type Response } from '@playwright/test';

/**
 * Clicks and waits for the API call the click makes, asserting it succeeded. Use it before draining recorded jobs: the job is
 * enqueued inside that request, so once it has answered, `runPendingJobs` will find it.
 */
export async function clickAndWait(page: Page, target: Locator, url: string | RegExp, method = 'POST'): Promise<Response> {
  const matches = (r: Response) =>
    r.request().method() === method && (typeof url === 'string' ? r.url().includes(url) : url.test(r.url()));
  const [response] = await Promise.all([page.waitForResponse(matches), target.click()]);
  expect(response.ok(), `${method} ${response.url()} → ${response.status()}`).toBe(true);
  return response;
}
