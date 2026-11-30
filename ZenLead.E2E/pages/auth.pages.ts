import { expect } from '@playwright/test';
import { BasePage } from './base.page';

export const NEUTRAL_RESET_MESSAGE = /If an account exists for that address, we've emailed a reset link/;
export const INVALID_LOGIN = 'Invalid email or password.';
export const AWAITING_APPROVAL = 'Your account is awaiting approval by your workspace administrator.';
export const NOT_APPROVED = "Your registration wasn't approved. Contact your workspace administrator.";

export class LoginPage extends BasePage {
  readonly email = this.page.getByLabel('Email');
  readonly password = this.page.getByLabel('Password');
  readonly submit = this.page.getByRole('button', { name: 'Log in' });
  readonly error = this.page.locator('.auth-error');

  async goto(): Promise<void> {
    await this.page.goto('/login');
    await expect(this.submit).toBeVisible();
  }

  async login(email: string, password: string): Promise<void> {
    await this.email.fill(email);
    await this.password.fill(password);
    await this.submit.click();
  }

  async expectError(text: string | RegExp): Promise<void> {
    await expect(this.error).toHaveText(text);
  }
}

export class RegisterPage extends BasePage {
  readonly workspace = this.page.getByLabel('Workspace');
  readonly displayName = this.page.getByLabel('Your name');
  readonly email = this.page.getByLabel('Email');
  readonly password = this.page.getByLabel('Password');
  readonly submit = this.page.getByRole('button', { name: 'Request access' });
  readonly error = this.page.locator('.auth-error');

  async goto(): Promise<void> {
    await this.page.goto('/register');
    await expect(this.workspace).toBeVisible();
  }

  /** Types the workspace name and picks it from the type-ahead. */
  async pickWorkspace(name: string): Promise<void> {
    await this.workspace.pressSequentially(name, { delay: 5 });
    await this.page.getByRole('option', { name, exact: true }).click();
  }

  async register(o: { workspace: string; name: string; email: string; password: string }): Promise<void> {
    await this.pickWorkspace(o.workspace);
    await this.displayName.fill(o.name);
    await this.email.fill(o.email);
    await this.password.fill(o.password);
    await this.submit.click();
  }

  async expectPending(workspace: string): Promise<void> {
    await expect(this.page).toHaveURL(/\/register\/pending/);
    await expect(this.page.getByText('Request sent')).toBeVisible();
    await expect(this.page.locator('mat-card')).toContainText(workspace);
  }
}

export class ApprovePage extends BasePage {
  readonly approve = this.page.getByRole('button', { name: 'Approve' });
  readonly reject = this.page.getByRole('button', { name: 'Reject' });
  readonly title = this.page.locator('mat-card-title');

  async open(path: string): Promise<void> {
    await this.page.goto(path);
    await expect(this.page.locator('mat-progress-bar')).toHaveCount(0);
  }

  async expectTitle(text: string | RegExp): Promise<void> {
    await expect(this.title).toHaveText(text);
  }
}

export class ForgotPasswordPage extends BasePage {
  readonly email = this.page.getByLabel('Email');
  readonly submit = this.page.getByRole('button', { name: 'Send reset link' });

  async goto(): Promise<void> {
    await this.page.goto('/forgot-password');
    await expect(this.email).toBeVisible();
  }

  async request(email: string): Promise<void> {
    await this.email.fill(email);
    await this.submit.click();
    await expect(this.page.getByText(NEUTRAL_RESET_MESSAGE)).toBeVisible();
  }
}

export class ResetPasswordPage extends BasePage {
  readonly newPassword = this.page.getByLabel('New password', { exact: true });
  readonly confirm = this.page.getByLabel('Confirm new password');
  readonly submit = this.page.getByRole('button', { name: 'Change password' });

  async open(path: string): Promise<void> {
    await this.page.goto(path);
    await expect(this.page.getByText('Choose a new password')).toBeVisible();
  }

  async choose(password: string): Promise<void> {
    await this.newPassword.fill(password);
    await this.confirm.fill(password);
    await this.submit.click();
  }

  async expectDone(): Promise<void> {
    await expect(this.page.locator('mat-card-title')).toHaveText('Password changed');
  }
}

export class ChangePasswordPage extends BasePage {
  readonly current = this.page.getByLabel('Current password');
  readonly newPassword = this.page.getByLabel('New password', { exact: true });
  readonly confirm = this.page.getByLabel('Confirm new password');
  readonly submit = this.page.getByRole('button', { name: 'Change password' });
  readonly error = this.page.locator('.account-error');

  async change(current: string, next: string): Promise<void> {
    await this.current.fill(current);
    await this.newPassword.fill(next);
    await this.confirm.fill(next);
    await this.submit.click();
  }

  async expectSuccess(): Promise<void> {
    await expect(this.snackBar()).toContainText('Password changed');
  }
}
