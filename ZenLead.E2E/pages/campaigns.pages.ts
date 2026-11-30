import { expect, type Locator } from '@playwright/test';
import { BasePage } from './base.page';

export class CampaignsListPage extends BasePage {
  readonly heading = this.page.getByRole('heading', { name: 'Campaigns', exact: true });
  readonly newCampaign = this.page.getByRole('button', { name: 'New campaign' });

  async goto(): Promise<void> {
    await this.page.goto('/campaigns');
    await expect(this.heading).toBeVisible();
  }

  async create(name: string): Promise<void> {
    await this.newCampaign.click();
    await this.dialog().getByLabel('Campaign name').fill(name);
    await this.dialog().getByRole('button', { name: 'Create' }).click();
    await expect(this.page).toHaveURL(/\/campaigns\/[0-9a-f-]{36}/);
  }
}

/** Campaign detail: header, Steps / Leads / Settings tabs. */
export class CampaignBuilderPage extends BasePage {
  readonly heading = this.page.locator('header.header h1');
  readonly statusChip = this.page.locator('header.header .title .chip').first();
  readonly senderChip = this.page.locator('header.header button.sender');
  readonly activate = this.page.getByRole('button', { name: 'Activate' });
  readonly pause = this.page.getByRole('button', { name: 'Pause' });
  readonly timeline = this.page.locator('.summary .timeline');
  readonly addStep = this.page.getByRole('button', { name: 'Add step' });

  async goto(id: string, tab?: 'steps' | 'leads' | 'settings'): Promise<void> {
    await this.page.goto(`/campaigns/${id}${tab ? `?tab=${tab}` : ''}`);
    await expect(this.heading).toBeVisible();
  }

  async tab(name: 'Steps' | 'Leads' | 'Settings'): Promise<void> {
    await this.page.getByRole('tab', { name }).click();
  }

  step(order: number): StepEditor {
    return new StepEditor(this.page, this.page.locator(`[data-step-order="${order}"]`));
  }

  steps(): Locator { return this.page.locator('[data-step-order]'); }

  /** Adds a step and fills it; waits for the autosave. */
  async addAndFillStep(o: { delay: number; subject: string; body: string; ai?: boolean }): Promise<StepEditor> {
    const before = await this.steps().count();
    await this.addStep.click();
    await expect(this.steps()).toHaveCount(before + 1);
    const step = this.step(before + 1);
    await step.fill(o);
    return step;
  }
}

export class StepEditor {
  readonly delay: Locator;
  readonly subject: Locator;
  readonly body: Locator;
  readonly aiToggle: Locator;
  readonly saveState: Locator;
  readonly previewLead: Locator;
  readonly rendered: Locator;
  readonly generateAi: Locator;
  readonly sendLabel: Locator;

  constructor(readonly page: import('@playwright/test').Page, readonly root: Locator) {
    this.delay = root.getByLabel('Delay (days)');
    this.subject = root.getByLabel('Subject');
    this.body = root.getByLabel('Body');
    this.aiToggle = root.getByRole('switch', { name: 'Personalise each email with AI at send time' });
    this.saveState = root.locator('.save-state');
    this.previewLead = root.getByLabel('Preview with lead');
    this.rendered = root.locator('.rendered');
    this.generateAi = root.getByRole('button', { name: /Generate with AI|Generating/ });
    this.sendLabel = root.locator('.send-label');
  }

  token(label: string): Locator { return this.root.getByRole('toolbar', { name: 'Insert a merge token' }).getByText(label, { exact: true }); }

  async fill(o: { delay: number; subject: string; body: string; ai?: boolean }): Promise<void> {
    if (await this.delay.isEnabled()) await this.delay.fill(String(o.delay));   // step 1's delay is fixed at 0
    await this.subject.fill(o.subject);
    await this.body.fill(o.body);
    if (o.ai) {
      // mat-slide-toggle can miss a click while the step re-renders after autosave; click until it reports checked
      await expect(async () => {
        if (!(await this.aiToggle.isChecked())) await this.aiToggle.click();
        await expect(this.aiToggle).toBeChecked({ timeout: 2_000 });
      }).toPass({ timeout: 15_000 });
    }
    await this.body.blur();
    await this.expectSaved();
  }

  async expectSaved(): Promise<void> {
    await expect(this.saveState).toContainText('Saved', { timeout: 15_000 });
  }

  async pickPreviewLead(name: string): Promise<void> {
    await this.previewLead.fill(name.split(' ')[0]);
    await this.page.getByRole('option', { name: new RegExp(name) }).first().click();
    await expect(this.rendered).toBeVisible();
  }
}

export class EnrollmentPage extends BasePage {
  readonly addLeads = this.page.getByRole('button', { name: 'Add leads' }).first();
  readonly counts = this.page.getByRole('list', { name: 'Enrollment counts' });

  row(leadName: string | RegExp): Locator { return this.rowFor(leadName); }

  async expectRow(leadName: string | RegExp, status: string | RegExp, progress?: string | RegExp): Promise<void> {
    const row = this.row(leadName);
    await expect(row).toContainText(status);
    if (progress) await expect(row).toContainText(progress);
  }
}

export class EnrollDialog extends BasePage {
  readonly root = this.dialog();
  readonly willAdd = this.root.locator('.will-add');
  readonly breakdown = this.root.locator('.breakdown');
  readonly warning = this.root.locator('.warning');
  readonly confirm = this.root.getByRole('button', { name: /^Add \d+ leads?$/ });
}

export class CampaignSettingsPage extends BasePage {
  readonly name = this.page.getByLabel('Campaign name');
  readonly cap = this.page.getByLabel('Daily send cap');
  readonly windowStart = this.page.getByLabel('Window start');
  readonly windowEnd = this.page.getByLabel('Window end');
  readonly save = this.page.getByRole('button', { name: 'Save settings' });

  dayToggle(day: string): Locator { return this.page.getByRole('radio', { name: day }).or(this.page.getByRole('button', { name: day, exact: true })); }
}
