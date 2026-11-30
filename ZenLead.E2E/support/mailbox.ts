import { expect } from '@playwright/test';
import { existsSync, readdirSync, readFileSync } from 'node:fs';
import { join } from 'node:path';
import { env } from '../e2e-env';

/** One message written by `PickupEmailSender` (camelCase JSON). */
export interface PickupEmail {
  id: string;
  writtenAt: string;
  to: { address: string; name?: string | null };
  from?: { address: string; name?: string | null } | null;
  replyTo?: { address: string; name?: string | null } | null;
  subject: string;
  text: string;
  html?: string | null;
  headers: Record<string, string>;
  customArgs: Record<string, string>;
  categories: string[];
  /** The file it was read from. */
  file: string;
}

export interface EmailQuery {
  to: string;
  subjectContains?: string | RegExp;
  /** Only messages whose text or HTML matches. */
  bodyContains?: string | RegExp;
  timeoutMs?: number;
}

const matches = (value: string, pattern: string | RegExp) =>
  typeof pattern === 'string' ? value.toLowerCase().includes(pattern.toLowerCase()) : pattern.test(value);

/** Reads the pickup folder (`.e2e/mail`). Each test only looks at mail to its own unique addresses, so tests can share it. */
export class Mailbox {
  constructor(readonly dir: string = env.mailDir) {}

  all(): PickupEmail[] {
    if (!existsSync(this.dir)) return [];
    return readdirSync(this.dir)
      .filter(f => f.endsWith('.json'))
      .sort()
      .flatMap(f => {
        try {
          return [{ ...(JSON.parse(readFileSync(join(this.dir, f), 'utf8')) as PickupEmail), file: f }];
        } catch {
          return [];   // a file still being written; the next poll reads it
        }
      });
  }

  find(q: Omit<EmailQuery, 'timeoutMs'>): PickupEmail[] {
    return this.all().filter(m =>
      m.to.address.toLowerCase() === q.to.toLowerCase() &&
      (!q.subjectContains || matches(m.subject, q.subjectContains)) &&
      (!q.bodyContains || matches(`${m.text}\n${m.html ?? ''}`, q.bodyContains)));
  }

  /** Polls until a matching message exists and returns the newest one. */
  async waitForEmail(q: EmailQuery): Promise<PickupEmail> {
    let found: PickupEmail[] = [];
    await expect
      .poll(() => (found = this.find(q)).length, {
        message: `email to ${q.to}${q.subjectContains ? ` with subject ~ ${q.subjectContains}` : ''}`,
        timeout: q.timeoutMs ?? 15_000
      })
      .toBeGreaterThan(0);
    return found[found.length - 1];
  }

  /** Asserts that no matching message arrives (checks now; callers run the sender first). */
  expectNone(q: Omit<EmailQuery, 'timeoutMs'>): void {
    expect(this.find(q), `no email to ${q.to}`).toHaveLength(0);
  }

  /**
   * The first link in the email matching `pattern`, returned as a path + query so it opens on the app under test whatever
   * `App:PublicBaseUrl` says.
   */
  link(email: PickupEmail, pattern: RegExp): string {
    const urls = `${email.text}\n${email.html ?? ''}`.match(/https?:\/\/[^\s"'<>]+/g) ?? [];
    const url = urls.find(u => pattern.test(u));
    if (!url) throw new Error(`No link matching ${pattern} in "${email.subject}" to ${email.to.address}:\n${email.text}`);
    const parsed = new URL(url.replace(/&amp;/g, '&'));
    return parsed.pathname + parsed.search;
  }
}

export const mailbox = new Mailbox();
