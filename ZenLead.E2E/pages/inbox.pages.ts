import { expect, type Locator } from '@playwright/test';
import { BasePage } from './base.page';

export class InboxPage extends BasePage {
  readonly heading = this.page.getByRole('heading', { name: 'Inbox' });
  readonly list = this.page.getByRole('region', { name: 'Conversations' });
  readonly search = this.page.getByLabel('Search lead or subject');
  readonly newToast = this.page.locator('.new-toast');

  async goto(query = ''): Promise<void> {
    await this.page.goto(`/inbox${query}`);
    await expect(this.heading).toBeVisible();
    await expect(this.page.locator('mat-progress-bar[aria-label="Loading conversations"]')).toHaveCount(0);
  }

  threads(): Locator { return this.list.locator('a.thread'); }

  thread(leadName: string | RegExp): Locator { return this.threads().filter({ hasText: leadName }); }

  async filter(label: string): Promise<void> {
    await this.page.getByRole('listbox', { name: 'Filter conversations' }).getByRole('option', { name: label, exact: true }).click();
  }

  /** The campaign mat-select. Its outlined label overlaps the trigger, so the field is clicked. */
  async filterCampaign(name: string): Promise<void> {
    await this.page.locator('mat-form-field.campaign .mat-mdc-text-field-wrapper').click();   // the floating label overlaps the select
    await this.page.getByRole('option', { name, exact: true }).click();
    await expect(this.page.getByRole('listbox', { name: /campaign/i })).toHaveCount(0);
  }

  async open(leadName: string | RegExp): Promise<ThreadPage> {
    await this.thread(leadName).click();
    const thread = new ThreadPage(this.page);
    await expect(thread.root.locator('.conv-header')).toBeVisible();
    return thread;
  }
}

export class ThreadPage extends BasePage {
  readonly root = this.page.getByRole('region', { name: 'Conversation' });
  readonly leadName = this.root.locator('.who h2');
  readonly labelButton = this.root.locator('button.label-button');
  readonly reviewBanner = this.root.locator('.review-banner');
  readonly messages = this.root.getByRole('list', { name: 'Messages' }).locator('li.message');
  readonly replyBox = this.root.getByLabel('Write a reply');
  readonly send = this.root.getByRole('button', { name: 'Send' });
  readonly cannotReply = this.root.locator('.cannot-reply');
  readonly leadStatus = this.root.locator('.meta .chip');

  async reclassify(label: string): Promise<void> {
    await this.labelButton.click();
    await this.page.getByRole('menuitemradio', { name: label }).click();
    await expect(this.labelButton).toContainText(label);
  }

  async reply(text: string): Promise<void> {
    await this.replyBox.fill(text);
    await this.send.click();
    await expect(this.messages.filter({ hasText: text })).toBeVisible();
  }
}

export class AnalyticsPage extends BasePage {
  readonly heading = this.page.getByRole('heading', { name: 'Analytics', exact: true });
  readonly range = this.page.getByRole('group', { name: 'Date range' }).or(this.page.locator('mat-button-toggle-group[aria-label="Date range"]'));
  readonly campaignsTable = this.page.locator('table.campaign-table');

  async goto(query = ''): Promise<void> {
    await this.page.goto(`/analytics${query}`);
    await expect(this.heading).toBeVisible();
    await this.waitLoaded();
  }

  async waitLoaded(): Promise<void> {
    await expect(this.page.locator('mat-progress-bar[aria-label^="Loading"]')).toHaveCount(0);
  }

  tile(key: string): Locator { return this.page.locator(`[data-tile="${key}"]`); }
  tileValue(key: string): Locator { return this.tile(key).locator('.value'); }

  async pickRange(label: string): Promise<void> {
    await this.page.locator('mat-button-toggle').filter({ hasText: label }).locator('button').click();
    await this.waitLoaded();
  }
}
