import { readFileSync } from 'node:fs';
import { test, expect } from '../../fixtures/test';
import { generateLeadsCsv } from '../../support/csv';
import { clickAndWait } from '../../support/ui';

test.describe('CSV import wizard @F16', () => {
  test('2k-row messy ;-delimited file: mapping, review, progress, exact counts, issues CSV, re-upload imports 0 @regression @critical @F16', async ({ page, pages, workspace, loggedInAs, api }, info) => {
    test.setTimeout(180_000);
    const csv = generateLeadsCsv({ rows: 2000, delimiter: ';', duplicateEvery: 50, invalidEvery: 97, dir: info.outputPath('csv') });
    await loggedInAs(workspace.admin, '/leads/import');
    const w = pages.importWizard;
    await expect(w.heading).toBeVisible();

    await w.upload(csv.path);

    // the server's guess fills the mapping; removing Email blocks Continue
    await expect(w.mappingSelect('email')).toContainText('Work Email');
    await expect(w.mappingSelect('firstName')).toContainText('First Name');
    await w.map('email', null);
    await expect(w.mappingErrors).toContainText("Map a column to Email");
    await expect(w.continue).toBeDisabled();
    await w.map('email', 'Work Email');
    await expect(w.continue).toBeEnabled();
    await w.continue.click();

    await expect(page.getByText(`${(2000).toLocaleString('en-GB')} rows in`)).toBeVisible();
    await clickAndWait(page, w.start, /\/leads\/import\/.+\/start/);

    // Hangfire is off in E2E: the import waits in the recorded queue until the test runs it
    await expect(w.progressText()).toBeVisible();
    await api.test.runPendingJobs('csv');

    await expect(w.resultCount('Imported')).toHaveText(csv.expectedImported.toLocaleString('en-GB'), { timeout: 30_000 });
    await expect(w.resultCount('Duplicates')).toHaveText(String(csv.expectedDuplicates));
    await expect(w.resultCount('Invalid')).toHaveText(String(csv.expectedInvalid));

    // issues file lists the invalid rows
    const download = page.waitForEvent('download');
    await w.downloadIssues.click();
    const file = await (await download).path();
    const issues = readFileSync(file, 'utf8');
    expect(issues.split(/\r?\n/).filter(l => l.trim()).length).toBeGreaterThanOrEqual(csv.expectedInvalid);
    expect(issues).toContain(csv.invalidValues.find(v => v) ?? 'not-an-email');

    await w.viewImported.click();
    await expect(page).toHaveURL(/source=Csv&sourceRunId=|sourceRunId=.*source=Csv/);
    await pages.leads.waitLoaded();
    await expect(pages.leads.rangeLabel()).toContainText(`of ${csv.expectedImported}`);

    // same file again: everything is a duplicate
    await w.goto();
    await w.upload(csv.path);
    await w.continue.click();
    await clickAndWait(page, w.start, /\/leads\/import\/.+\/start/);
    await api.test.runPendingJobs('csv');
    await expect(w.resultCount('Imported')).toHaveText('0', { timeout: 30_000 });
  });

  test('drag-and-drop upload of a Latin-1 file keeps accented names @regression @F16', async ({ page, pages, workspace, loggedInAs, api }, info) => {
    const csv = generateLeadsCsv({ rows: 12, latin1: true, dir: info.outputPath('csv') });
    await loggedInAs(workspace.admin, '/leads/import');
    const w = pages.importWizard;
    await w.dropFile(csv.fileName, readFileSync(csv.path));
    await expect(w.page.locator('table.preview')).toContainText('Zoë');
    await w.continue.click();
    await clickAndWait(page, w.start, /\/leads\/import\/.+\/start/);
    await api.test.runPendingJobs('csv');
    await expect(w.resultCount('Imported')).toHaveText('12', { timeout: 30_000 });
    await w.viewImported.click();
    await pages.leads.waitLoaded();
    await expect(pages.leads.rows.filter({ hasText: 'José' }).first()).toBeVisible();
  });
});
