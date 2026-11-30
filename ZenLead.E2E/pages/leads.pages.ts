import { expect, type Locator } from '@playwright/test';
import { BasePage } from './base.page';

export class LeadsListPage extends BasePage {
  readonly heading = this.page.getByRole('heading', { name: 'Leads', exact: true });
  readonly search = this.page.getByLabel('Search name, email or company');
  readonly companyFilter = this.page.getByRole('combobox', { name: 'Company' });
  readonly addLead = this.page.getByRole('button', { name: 'Add lead' }).first();
  readonly importCsv = this.page.getByRole('link', { name: 'Import CSV' }).first();
  readonly emptyState = this.page.locator('.empty-state');
  readonly selectionBar = this.page.locator('.selection-bar');
  readonly enrollBar = this.page.getByRole('region', { name: 'Add leads to campaign' });
  readonly paginator = this.page.locator('mat-paginator');
  readonly rows = this.tableRows();

  async goto(query = ''): Promise<void> {
    await this.page.goto(`/leads${query}`);
    await this.waitLoaded();
  }

  async waitLoaded(): Promise<void> {
    await expect(this.heading).toBeVisible();
    await expect(this.page.locator('mat-progress-bar')).toHaveCount(0);
  }

  row(name: string | RegExp): Locator { return this.rowFor(name); }

  async open(name: string): Promise<void> {
    await this.row(name).getByRole('link', { name }).click();
    await expect(this.page).toHaveURL(/\/leads\/[0-9a-f-]{36}/);
  }

  async filterStatus(status: string): Promise<void> { await this.selectOption('Status', status); await this.waitLoaded(); }
  async filterSource(source: string): Promise<void> { await this.selectOption('Source', source); await this.waitLoaded(); }

  async searchFor(text: string): Promise<void> {
    await this.search.fill(text);
    await expect(this.page).toHaveURL(new RegExp(`[?&]q=${encodeURIComponent(text).replace(/%20/g, '(%20|\\+)')}`));
    await this.waitLoaded();
  }

  async sortBy(column: 'Name' | 'Email' | 'Company' | 'Status' | 'Created'): Promise<void> {
    await this.page.getByRole('columnheader', { name: column }).locator('.mat-sort-header-container, [role=button]').first().click();
    await this.waitLoaded();
  }

  async select(name: string): Promise<void> {
    await this.checkbox(name).check();
  }

  /** The row's checkbox (the per-row aria-label is bound on the mat-checkbox host and does not reach the input). */
  checkbox(name: string): Locator {
    return this.row(name).getByRole('checkbox');
  }

  async selectAllOnPage(): Promise<void> {
    await this.page.getByRole('checkbox', { name: 'Select all leads on this page' }).check();
  }

  async nextPage(): Promise<void> {
    await this.paginator.getByRole('button', { name: 'Next page' }).click();
    await this.waitLoaded();
  }

  /** "1 – 25 of 26" etc. */
  rangeLabel(): Locator { return this.paginator.locator('.mat-mdc-paginator-range-label'); }

  async createLead(o: { name: string; email: string; title?: string; companyName?: string; companyDomain?: string }): Promise<void> {
    await this.addLead.click();
    const d = this.dialog();
    await d.getByLabel('Name', { exact: true }).fill(o.name);
    await d.getByLabel('Email').fill(o.email);
    if (o.title) await d.getByLabel('Title').fill(o.title);
    if (o.companyName) await d.getByLabel('Company name').fill(o.companyName);
    if (o.companyDomain) await d.getByLabel('Company domain').fill(o.companyDomain);
    await d.getByRole('button', { name: 'Add lead' }).click();
  }
}

export class LeadDetailPage extends BasePage {
  readonly heading = this.page.locator('.detail-header h1');
  readonly info = this.page.locator('mat-card.info-card').first();
  readonly back = this.page.getByRole('button', { name: '← Back to leads' });
  readonly edit = this.page.getByRole('button', { name: 'Edit', exact: true });
  readonly delete = this.page.getByRole('button', { name: 'Delete', exact: true });
  readonly generateDraft = this.page.getByRole('button', { name: 'Generate draft' });
  readonly createProfile = this.page.getByRole('button', { name: 'Create target profile from this lead' });
  readonly draftSubject = this.page.locator('mat-card.draft-card').getByLabel('Subject');
  readonly draftBody = this.page.locator('mat-card.draft-card').getByLabel('Body');
  readonly statusChip = this.page.locator('.detail-header .chip').first();
  readonly notFound = this.page.getByText('Lead not found.');

  async goto(id: string): Promise<void> {
    await this.page.goto(`/leads/${id}`);
  }

  async expectLoaded(name: string): Promise<void> {
    await expect(this.heading).toHaveText(name);
  }

  field(term: string): Locator { return this.info.locator(`dt:text-is("${term}") + dd`); }

  async saveEdit(o: { name?: string; title?: string; status?: string }): Promise<void> {
    await this.edit.click();
    const form = this.page.locator('form.edit-form');
    if (o.name !== undefined) await form.getByLabel('Name', { exact: true }).fill(o.name);
    if (o.title !== undefined) await form.getByLabel('Title').fill(o.title);
    if (o.status) await this.selectOption('Status', o.status, form);
    await form.getByRole('button', { name: 'Save' }).click();
    await expect(form).toHaveCount(0);
  }

  async confirmDelete(): Promise<void> {
    await this.delete.click();
    await this.dialog().getByRole('button', { name: 'Delete' }).click();
  }
}

export class ImportWizardPage extends BasePage {
  readonly heading = this.page.getByRole('heading', { name: 'Import leads from CSV' });
  readonly fileInput = this.page.locator('input[type=file]');
  readonly dropZone = this.page.locator('.drop-zone');
  readonly continue = this.page.getByRole('button', { name: 'Continue' });
  readonly start = this.page.getByRole('button', { name: 'Start import' });
  readonly mappingErrors = this.page.locator('.mapping-errors');
  readonly downloadIssues = this.page.getByRole('button', { name: /Download issues CSV/ });
  readonly viewImported = this.page.getByRole('link', { name: 'View imported leads' });
  readonly importAnother = this.page.getByRole('button', { name: 'Import another file' });

  async goto(query = ''): Promise<void> {
    await this.page.goto(`/leads/import${query}`);
    await expect(this.heading).toBeVisible();
  }

  async upload(path: string): Promise<void> {
    await this.fileInput.setInputFiles(path);
    await expect(this.page.getByText('Choose which column in')).toBeVisible({ timeout: 30_000 });
  }

  /** Drag-and-drop: dispatches a real `drop` event with a DataTransfer holding the file's bytes. */
  async dropFile(fileName: string, bytes: Buffer): Promise<void> {
    const dataTransfer = await this.page.evaluateHandle(([name, b64]) => {
      const dt = new DataTransfer();
      const raw = Uint8Array.from(atob(b64), c => c.charCodeAt(0));
      dt.items.add(new File([raw], name, { type: 'text/csv' }));
      return dt;
    }, [fileName, bytes.toString('base64')] as const);
    await this.dropZone.dispatchEvent('dragover', { dataTransfer });
    await this.dropZone.dispatchEvent('drop', { dataTransfer });
    await expect(this.page.getByText('Choose which column in')).toBeVisible({ timeout: 30_000 });
  }

  /** Field keys: email, name, firstName, lastName, title, companyName, companyDomain, industry, country, companySize. */
  mappingSelect(key: string): Locator { return this.page.locator(`mat-select#map-${key}`); }

  async map(key: string, header: string | null): Promise<void> {
    await expect(this.page.getByRole('listbox')).toHaveCount(0);      // a closing panel swallows the next click
    await this.mappingSelect(key).click();
    await expect(this.page.getByRole('listbox')).toBeVisible();
    await this.page.getByRole('option', header ? { name: header, exact: true } : { name: /don.t import/ }).click();
    await expect(this.page.getByRole('listbox')).toHaveCount(0);
  }

  /** The value shown in the Result step for a count ("Imported", "Duplicates", "Invalid", …). */
  resultCount(label: string): Locator {
    return this.page.locator('.big').filter({ has: this.page.locator('.label', { hasText: new RegExp(`^${label}`) }) }).locator('.value');
  }

  progressText(): Locator { return this.page.getByText(/^Processed .* rows/); }
}

export class TargetProfilesPage extends BasePage {
  readonly heading = this.page.getByRole('heading', { name: 'Target profiles' });
  readonly newProfile = this.page.getByRole('button', { name: 'New profile' });
  readonly credits = this.page.getByRole('region', { name: 'Discovery credits' });
  readonly runs = this.page.locator('section.runs');

  async goto(): Promise<void> {
    await this.page.goto('/leads/profiles');
    await expect(this.heading).toBeVisible();
    await expect(this.page.locator('mat-progress-bar[mode=indeterminate]')).toHaveCount(0);
  }

  row(name: string): Locator { return this.rowFor(name); }

  async run(name: string): Promise<RunDiscoveryDialog> {
    await this.row(name).getByRole('button', { name: 'Run' }).click();
    const dialog = new RunDiscoveryDialog(this.page);
    await expect(dialog.root).toBeVisible();
    return dialog;
  }

  async deleteProfile(name: string): Promise<void> {
    await this.row(name).getByRole('button', { name: 'Delete' }).click();
    await this.dialog().getByRole('button', { name: 'Delete' }).click();
    await expect(this.row(name)).toHaveCount(0);
  }
}

export class TargetProfileEditPage extends BasePage {
  readonly name = this.page.getByLabel('Name', { exact: true });
  readonly save = this.page.getByRole('button', { name: 'Save' });
  readonly banner = this.page.locator('p.banner');

  chipInput(label: string): Locator {
    return this.page.locator('mat-form-field').filter({ has: this.page.locator('mat-label', { hasText: label }) }).locator('input');
  }

  chips(label: string): Locator {
    return this.page.getByRole('grid', { name: label }).locator('mat-chip-row');
  }

  async addChips(label: string, values: string[]): Promise<void> {
    const input = this.chipInput(label);
    for (const v of values) {
      await input.fill(v);
      await input.press('Enter');
    }
  }

  async removeChip(value: string): Promise<void> {
    await this.page.getByRole('button', { name: `Remove ${value}` }).click();
  }

  async saveAndReturn(): Promise<void> {
    await this.save.click();
    await expect(this.page).toHaveURL(/\/leads\/profiles$/);
  }
}

export class RunDiscoveryDialog extends BasePage {
  readonly root = this.dialog();
  readonly max = this.root.getByLabel('Maximum new leads');
  readonly start = this.root.getByRole('button', { name: 'Start' });
  readonly status = this.root.locator('.status-row .badge');
  readonly viewImported = this.root.getByRole('button', { name: 'View imported leads' });
  readonly capped = this.root.getByText('Monthly discovery credit cap reached');

  count(label: 'Found' | 'Imported' | 'Duplicates' | 'Suppressed' | 'No email' | 'Credits used'): Locator {
    return this.root.locator(`dl.counts dt:text-is("${label}") + dd`);
  }

  async close(): Promise<void> {
    await this.root.getByRole('button', { name: /^(Close|Cancel)/ }).click();
    await expect(this.root).toHaveCount(0);
  }
}
