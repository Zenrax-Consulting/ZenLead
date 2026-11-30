import { expect, request as playwrightRequest, type APIRequestContext, type APIResponse } from '@playwright/test';
import { env } from '../e2e-env';

/** What `POST /api/v1/test/seed/{scenario}` returns (camelCase of `SeedResult`). */
export interface SeedWorkspace { id: string; name: string; timeZone: string; adminUserId: string; adminEmail: string; adminPassword: string; }
export interface SeedResult {
  scenario: string;
  runId: string;
  now: string;
  superAdminEmail: string;
  workspaces: Record<'main' | 'other', SeedWorkspace>;
  workspaceId: string | null;
  otherWorkspaceId: string | null;
  companyIds: string[];
  leadIds: string[];
  targetProfileId: string | null;
  draftCampaignId: string | null;
  inboxCampaignId: string | null;
  threadIds: Record<string, string>;
  sentEnrollmentIds: string[];
  quarantineId: string | null;
  analyticsCampaignId: string | null;
  dstChangeInAnalyticsRange: boolean | null;
}
export type SeedScenario = 'empty' | 'gate2' | 'inbox' | 'analytics';
export type JobType = 'csv' | 'discovery' | 'classify';

export interface JobRunResult { ran: number; failed: number; results: { type: string; succeeded: boolean; error?: string | null }[]; }
export interface Tokens { accessToken: string; refreshToken: string; }
export interface Credentials { email: string; password: string; }

/**
 * Typed wrapper over Playwright's APIRequestContext for /api/v1. It talks to the API directly (not through `ng serve`), from
 * loopback, which is what the test-support endpoints require. `as(token)` returns a client that sends a bearer token.
 */
export class ApiClient {
  private constructor(readonly http: APIRequestContext, private readonly token?: string) {}

  static async create(): Promise<ApiClient> {
    return new ApiClient(await playwrightRequest.newContext({ baseURL: env.apiUrl, ignoreHTTPSErrors: true }));
  }

  /** A client that calls the API as the given user. */
  as(token: string): ApiClient { return new ApiClient(this.http, token); }

  async dispose(): Promise<void> { await this.http.dispose(); }

  // ---------- raw helpers ----------

  private headers(): Record<string, string> { return this.token ? { Authorization: `Bearer ${this.token}` } : {}; }

  async get(path: string, params?: Record<string, string | number | boolean>): Promise<APIResponse> {
    return this.http.get(`/api/v1${path}`, { headers: this.headers(), params });
  }
  async post(path: string, data?: unknown): Promise<APIResponse> {
    return this.http.post(`/api/v1${path}`, { headers: this.headers(), data: data ?? {} });
  }
  async put(path: string, data?: unknown): Promise<APIResponse> {
    return this.http.put(`/api/v1${path}`, { headers: this.headers(), data: data ?? {} });
  }
  async delete(path: string): Promise<APIResponse> {
    return this.http.delete(`/api/v1${path}`, { headers: this.headers() });
  }

  /** Calls and asserts a 2xx, failing with the response body (problem details) otherwise. */
  async ok<T = unknown>(response: Promise<APIResponse> | APIResponse): Promise<T> {
    const r = await response;
    if (!r.ok()) throw new Error(`${r.url()} → ${r.status()}: ${await r.text()}`);
    const text = await r.text();
    return (text ? JSON.parse(text) : undefined) as T;
  }

  // ---------- auth ----------

  async login(creds: Credentials): Promise<Tokens> {
    return this.ok<Tokens>(this.post('/auth/login', creds));
  }

  async loginAs(creds: Credentials): Promise<ApiClient> {
    return this.as((await this.login(creds)).accessToken);
  }

  async superAdmin(): Promise<ApiClient> {
    return this.loginAs({ email: env.superAdminEmail, password: env.superAdminPassword });
  }

  /** Public workspace picker (`GET /workspaces?q=`). */
  async findWorkspace(name: string): Promise<{ id: string; name: string } | undefined> {
    const list = await this.ok<{ id: string; name: string }[]>(this.get('/workspaces', { q: name }));
    return list.find(w => w.name === name);
  }

  async register(workspaceId: string, email: string, password: string, displayName: string): Promise<void> {
    await this.ok(this.post('/auth/register', { workspaceId, email, password, displayName }));
  }

  // ---------- test support (E2E only, loopback only) ----------

  readonly test = {
    reset: () => this.ok<{ reset: boolean; now: string; pickupDirectory: string }>(this.post('/test/reset')),
    seed: (scenario: SeedScenario) => this.ok<SeedResult>(this.post(`/test/seed/${scenario}`)),
    jobs: () => this.ok<{ type: string }[]>(this.get('/test/jobs')),
    runPendingJobs: async (type?: JobType) => {
      const result = await this.ok<JobRunResult>(this.http.post(`/api/v1/test/jobs/run-pending${type ? `?type=${type}` : ''}`));
      expect(result.failed, `recorded jobs failed: ${JSON.stringify(result.results)}`).toBe(0);
      return result;
    },
    runSender: () => this.ok<{ ran: boolean; now: string }>(this.post('/test/jobs/campaign-sender/run')),
    serverNow: async () => new Date((await this.ok<{ now: string }>(this.get('/test/clock'))).now),
    advanceClock: async (minutes: number) => new Date((await this.ok<{ now: string }>(this.post('/test/clock/advance', { minutes }))).now),
    setClock: async (utc: Date) => new Date((await this.ok<{ now: string }>(this.post('/test/clock/set', { utc: utc.toISOString() }))).now)
  };
}
