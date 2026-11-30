import type { ApiClient, SeedResult } from './api-client';
import { mailbox, type PickupEmail } from './mailbox';

export interface StepSpec { delayDays: number; subject: string; body: string; ai?: boolean; }

export const DEFAULT_STEPS: StepSpec[] = [
  { delayDays: 0, subject: 'Quick question for {{company|your team}}', body: 'Hi {{firstName|there}},\n\nWould a short call about {{company|your team}} be useful?' },
  { delayDays: 3, subject: 'Following up', body: 'Hi {{firstName|there}},\n\nJust bringing this back to the top of your inbox.' }
];

export interface CampaignInfo { id: string; name: string; stepIds: string[]; }

/**
 * Creates a campaign through the API. It sends every day, all day, so it never depends on where the shared test clock sits
 * (tests about send windows set their own).
 */
export async function createCampaign(user: ApiClient, name: string, steps: StepSpec[] = DEFAULT_STEPS, window = { start: '00:00', end: '23:59', days: 'All' }): Promise<CampaignInfo> {
  const c = await user.ok<{ id: string }>(user.post('/campaigns', {
    name, fromName: null, dailySendCap: 100, windowStart: window.start, windowEnd: window.end, sendDays: window.days, timeZoneId: null
  }));
  const stepIds: string[] = [];
  for (const s of steps) {
    const step = await user.ok<{ id: string }>(user.post(`/campaigns/${c.id}/steps`, {
      delayDays: s.delayDays, subjectTemplate: s.subject, bodyTemplate: s.body, useAiPersonalisation: !!s.ai
    }));
    stepIds.push(step.id);
  }
  return { id: c.id, name, stepIds };
}

export async function enroll(user: ApiClient, campaignId: string, leadIds: string[]): Promise<{ enrolled: number }> {
  return user.ok(user.post(`/campaigns/${campaignId}/enroll`, { leadIds, filter: null, dryRun: false }));
}

export async function activate(user: ApiClient, campaignId: string): Promise<void> {
  await user.ok(user.post(`/campaigns/${campaignId}/activate`));
}

export interface SentCampaign {
  user: ApiClient;
  campaign: CampaignInfo;
  /** The seeded leads that were enrolled, in order: name, email, id. */
  leads: { id: string; name: string; email: string }[];
  /** Step-1 emails, one per enrolled lead, in the same order. */
  emails: PickupEmail[];
}

/** The seed's leads in order: index 0 = Alice Tester … (see SeedScenarios). Indexes 0–4 are New and on the allow-list. */
const SEED_FIRST = ['Alice', 'Ben', 'Chloe', 'Dev', 'Ema', 'Femi', 'Grace', 'Hugo', 'Ines', 'Jon', 'Kira', 'Liam', 'Maya',
  'Nate', 'Olga', 'Pia', 'Quinn', 'Raj', 'Sara', 'Tom', 'Uma', 'Vik', 'Wen', 'Xavi', 'Yara'];

export function seededLead(s: SeedResult, index: number): { id: string; name: string; email: string } {
  const first = SEED_FIRST[index];
  return { id: s.leadIds[index], name: `${first} Tester`, email: `${first.toLowerCase()}-${s.runId}@example.test` };
}

/** gate2 seed → campaign (API) → enroll the given seeded leads → activate → one sender run → step-1 emails in the mailbox. */
export async function sendFirstStep(api: ApiClient, s: SeedResult, leadIndexes: number[] = [0], steps: StepSpec[] = DEFAULT_STEPS, name = 'E2E outreach'): Promise<SentCampaign> {
  const main = s.workspaces.main;
  const user = await api.loginAs({ email: main.adminEmail, password: main.adminPassword });
  const campaign = await createCampaign(user, name, steps);
  const leads = leadIndexes.map(i => seededLead(s, i));
  await enroll(user, campaign.id, leads.map(l => l.id));
  await activate(user, campaign.id);
  await api.test.runSender();
  const emails: PickupEmail[] = [];
  for (const l of leads) emails.push(await mailbox.waitForEmail({ to: l.email }));
  return { user, campaign, leads, emails };
}
