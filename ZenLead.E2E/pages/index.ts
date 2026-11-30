import type { Page } from '@playwright/test';
import { ApprovePage, ChangePasswordPage, ForgotPasswordPage, LoginPage, RegisterPage, ResetPasswordPage } from './auth.pages';
import { CampaignBuilderPage, CampaignSettingsPage, CampaignsListPage, EnrollDialog, EnrollmentPage } from './campaigns.pages';
import { AnalyticsPage, InboxPage, ThreadPage } from './inbox.pages';
import { ImportWizardPage, LeadDetailPage, LeadsListPage, RunDiscoveryDialog, TargetProfileEditPage, TargetProfilesPage } from './leads.pages';
import { AdminWorkspacesPage, ShellPage, UnsubscribePage } from './shell.pages';

export * from './auth.pages';
export * from './campaigns.pages';
export * from './inbox.pages';
export * from './leads.pages';
export * from './shell.pages';

/** Page objects bound to one page, built on first use. */
export class Pages {
  private cache = new Map<string, unknown>();
  constructor(readonly page: Page) {}

  private get<T>(key: string, make: () => T): T {
    if (!this.cache.has(key)) this.cache.set(key, make());
    return this.cache.get(key) as T;
  }

  get login() { return this.get('login', () => new LoginPage(this.page)); }
  get register() { return this.get('register', () => new RegisterPage(this.page)); }
  get approve() { return this.get('approve', () => new ApprovePage(this.page)); }
  get forgotPassword() { return this.get('forgot', () => new ForgotPasswordPage(this.page)); }
  get resetPassword() { return this.get('reset', () => new ResetPasswordPage(this.page)); }
  get changePassword() { return this.get('change', () => new ChangePasswordPage(this.page)); }
  get shell() { return this.get('shell', () => new ShellPage(this.page)); }
  get adminWorkspaces() { return this.get('admin', () => new AdminWorkspacesPage(this.page)); }
  get leads() { return this.get('leads', () => new LeadsListPage(this.page)); }
  get leadDetail() { return this.get('leadDetail', () => new LeadDetailPage(this.page)); }
  get importWizard() { return this.get('import', () => new ImportWizardPage(this.page)); }
  get targetProfiles() { return this.get('profiles', () => new TargetProfilesPage(this.page)); }
  get targetProfileEdit() { return this.get('profileEdit', () => new TargetProfileEditPage(this.page)); }
  get runDiscovery() { return this.get('runDiscovery', () => new RunDiscoveryDialog(this.page)); }
  get campaigns() { return this.get('campaigns', () => new CampaignsListPage(this.page)); }
  get campaign() { return this.get('campaign', () => new CampaignBuilderPage(this.page)); }
  get campaignSettings() { return this.get('campaignSettings', () => new CampaignSettingsPage(this.page)); }
  get enrollment() { return this.get('enrollment', () => new EnrollmentPage(this.page)); }
  get enrollDialog() { return this.get('enrollDialog', () => new EnrollDialog(this.page)); }
  get inbox() { return this.get('inbox', () => new InboxPage(this.page)); }
  get thread() { return this.get('thread', () => new ThreadPage(this.page)); }
  get analytics() { return this.get('analytics', () => new AnalyticsPage(this.page)); }
  get unsubscribe() { return this.get('unsubscribe', () => new UnsubscribePage(this.page)); }
}
