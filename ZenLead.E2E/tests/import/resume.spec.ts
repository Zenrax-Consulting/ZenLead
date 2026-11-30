import { test, expect } from '../../fixtures/test';
import { generateLeadsCsv } from '../../support/csv';
import { clickAndWait } from '../../support/ui';

test('leaving mid-import and coming back with ?batch= resumes the progress view @regression @F16', async ({ page, pages, workspace, loggedInAs, api }, info) => {
  const csv = generateLeadsCsv({ rows: 40, dir: info.outputPath('csv') });
  await loggedInAs(workspace.admin, '/leads/import');
  const w = pages.importWizard;
  await w.upload(csv.path);
  await w.continue.click();
  await clickAndWait(page, w.start, /\/leads\/import\/.+\/start/);
  await expect(w.progressText()).toBeVisible();
  await expect(page).toHaveURL(/[?&]batch=/);
  const batchUrl = page.url().replace(/^https?:\/\/[^/]+/, '');

  // leave while the job is still queued
  await page.getByRole('link', { name: 'Back to leads' }).click();
  await pages.leads.waitLoaded();

  await page.goBack();
  await expect(page).toHaveURL(batchUrl);
  await expect(w.progressText()).toBeVisible();

  await api.test.runPendingJobs('csv');
  await expect(w.resultCount('Imported')).toHaveText('40', { timeout: 30_000 });
});
