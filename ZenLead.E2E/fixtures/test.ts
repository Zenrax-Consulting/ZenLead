import { test as base, expect, type BrowserContext, type Page } from '@playwright/test';
import { env } from '../e2e-env';
import { ApiClient, type Credentials, type SeedResult, type SeedScenario } from '../support/api-client';
import * as data from '../support/data';
import { Mailbox, mailbox as sharedMailbox } from '../support/mailbox';
import { Pages } from '../pages';

export const REFRESH_TOKEN_KEY = 'zenlead_refresh_token';

/** A fresh workspace made the way production makes one: the super admin creates it, its admin registers and is approved. */
export interface WorkspaceInfo {
  id: string;
  name: string;
  admin: Credentials & { displayName: string };
}

/** The super admin comes from .env.e2e; workspace users are passed as the credentials seed() or the workspace fixture returned. */
export type Role = 'superAdmin';

interface Fixtures {
  /** Anonymous API client (test-support endpoints, public routes). `api.as(token)` / `api.loginAs(creds)` for a user. */
  api: ApiClient;
  mailbox: Mailbox;
  /** Runs a T00 seed scenario; every call returns fresh ids and generated passwords. */
  seed: (scenario: SeedScenario) => Promise<SeedResult>;
  /** Fresh workspace + active admin, created through /admin/workspaces and the real register → approve flow (API only). */
  workspace: WorkspaceInfo;
  /** Signs `page` in as a user without the login form (silent refresh from a real refresh token) and opens `path`. */
  loggedInAs: (who: Role | Credentials, path?: string) => Promise<Page>;
  /** A second, independent browser session signed in as someone (isolation and multi-device checks). */
  newSession: (who: Credentials, path?: string) => Promise<{ context: BrowserContext; page: Page; pages: Pages }>;
  pages: Pages;
}

/** Puts a refresh token in localStorage before the app boots, once per context (later reloads keep the rotated token). */
export async function primeSession(context: BrowserContext, refreshToken: string): Promise<void> {
  await context.addInitScript(([key, token]) => {
    if (window.localStorage.getItem('e2e_primed') === token) return;
    window.localStorage.setItem(key, token);
    window.localStorage.setItem('e2e_primed', token);
  }, [REFRESH_TOKEN_KEY, refreshToken] as const);
}

export async function createWorkspace(api: ApiClient, mailbox: Mailbox, info?: { workerIndex: number }): Promise<WorkspaceInfo> {
  const admin = await api.superAdmin();
  const name = data.workspaceName();
  const adminEmail = data.email('wsadmin', info);
  const created = await admin.ok<{ id: string }>(admin.post('/admin/workspaces', { name, adminEmail, timeZone: 'Europe/London' }));
  const password = data.password();
  const displayName = `Admin ${name.split(' ').pop()}`;
  await api.register(created.id, adminEmail, password, displayName);
  const approval = await mailbox.waitForEmail({ to: adminEmail, bodyContains: '/approve?token=' });
  const token = new URL(mailbox.link(approval, /\/approve\?token=/), env.baseUrl).searchParams.get('token')!;
  await api.ok(api.post(`/auth/approvals/${encodeURIComponent(token)}/approve`));
  return { id: created.id, name, admin: { email: adminEmail, password, displayName } };
}

/** Registers another user into a workspace and approves them through the admin's emailed link (API only). */
export async function addMember(api: ApiClient, mailbox: Mailbox, ws: { id: string; adminEmail: string }, info?: { workerIndex: number }): Promise<Credentials> {
  const email = data.email('member', info);
  const password = data.password();
  await api.register(ws.id, email, password, `Member ${email.split('@')[0]}`);
  const approval = await mailbox.waitForEmail({ to: ws.adminEmail, bodyContains: email });
  const token = new URL(mailbox.link(approval, /\/approve\?token=/), env.baseUrl).searchParams.get('token')!;
  await api.ok(api.post(`/auth/approvals/${encodeURIComponent(token)}/approve`));
  return { email, password };
}

export const test = base.extend<Fixtures>({
  api: async ({}, use) => {
    const api = await ApiClient.create();
    await use(api);
    await api.dispose();
  },

  mailbox: async ({}, use) => use(sharedMailbox),

  seed: async ({ api }, use) => use(scenario => api.test.seed(scenario)),

  workspace: async ({ api, mailbox }, use, info) => use(await createWorkspace(api, mailbox, info)),

  loggedInAs: async ({ page, api, context }, use) => {
    await use(async (who, path) => {
      const creds: Credentials = who === 'superAdmin' ? { email: env.superAdminEmail, password: env.superAdminPassword } : who;
      const tokens = await api.login(creds);
      await primeSession(context, tokens.refreshToken);
      await page.goto(path ?? (who === 'superAdmin' ? '/admin/workspaces' : '/leads'));
      await expect(page.getByRole('button', { name: 'Account' })).toBeVisible();
      return page;
    });
  },

  newSession: async ({ browser, api }, use, info) => {
    const contexts: BrowserContext[] = [];
    await use(async (who, path = '/leads') => {
      const context = await browser.newContext({ baseURL: info.project.use.baseURL, locale: 'en-GB', timezoneId: 'Europe/London' });
      contexts.push(context);
      const tokens = await api.login(who);
      await primeSession(context, tokens.refreshToken);
      const page = await context.newPage();
      await page.goto(path);
      return { context, page, pages: new Pages(page) };
    });
    for (const c of contexts) await c.close();
  },

  pages: async ({ page }, use) => use(new Pages(page))
});

export { expect, data };
export type { Page };
