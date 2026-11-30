import { expect, type Locator } from '@playwright/test';
import { BasePage } from './base.page';

export class ShellPage extends BasePage {
  readonly accountMenu = this.page.getByRole('button', { name: 'Account' });
  readonly nav: Locator = this.page.locator('mat-sidenav');
  readonly workspaceName = this.page.locator('.workspace-name');
  readonly aiBudgetBanner = this.page.locator('.ai-budget-banner');

  navLink(name: string | RegExp): Locator { return this.nav.getByRole('link', { name }); }

  /** The Inbox nav link is named "Inbox, N unread" while there are unread threads. */
  inboxLink(): Locator { return this.nav.locator('a[href="/inbox"]'); }

  async go(name: 'Leads' | 'Campaigns' | 'Inbox' | 'Analytics' | 'Workspaces'): Promise<void> {
    await this.navLink(new RegExp(`^${name}`)).click();
  }

  async logout(): Promise<void> {
    await this.accountMenu.click();
    await this.page.getByRole('menuitem', { name: 'Log out' }).click();
    await expect(this.page).toHaveURL(/\/login$/);
  }

  async openChangePassword(): Promise<void> {
    await this.accountMenu.click();
    await this.page.getByRole('menuitem', { name: 'Change password' }).click();
    await expect(this.page).toHaveURL(/\/account\/password$/);
  }

  async expectUnread(count: number): Promise<void> {
    if (count === 0) await expect(this.inboxLink()).not.toHaveAttribute('aria-label', /unread/);
    else await expect(this.inboxLink()).toHaveAttribute('aria-label', `Inbox, ${count} unread`);
  }
}

export class AdminWorkspacesPage extends BasePage {
  readonly heading = this.page.getByRole('heading', { name: 'Workspaces' });
  readonly create = this.page.getByRole('button', { name: 'Create workspace' });

  async goto(): Promise<void> {
    await this.page.goto('/admin/workspaces');
    await expect(this.heading).toBeVisible();
  }

  async createWorkspace(o: { name: string; adminEmail: string; timeZone?: string }): Promise<void> {
    await this.create.click();
    const d = this.dialog();
    await d.getByLabel('Workspace name').fill(o.name);
    await d.getByLabel('Admin email').fill(o.adminEmail);
    if (o.timeZone) await this.selectOption('Time zone', o.timeZone, d);
    await d.getByRole('button', { name: 'Create' }).click();
  }

  async expectListed(name: string, adminEmail?: string): Promise<void> {
    const row = this.rowFor(name);
    await expect(row).toBeVisible();
    if (adminEmail) await expect(row).toContainText(adminEmail);
  }
}

export class UnsubscribePage extends BasePage {
  readonly title = this.page.locator('mat-card-title');
  readonly confirm = this.page.getByRole('button', { name: 'Unsubscribe' });

  async open(path: string): Promise<void> {
    await this.page.goto(path);
    await expect(this.page.locator('mat-progress-bar')).toHaveCount(0);
  }
}
