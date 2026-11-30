import { createSign, randomUUID } from 'node:crypto';
import type { APIRequestContext } from '@playwright/test';
import { expect } from '@playwright/test';
import { env } from '../e2e-env';
import type { PickupEmail } from './mailbox';

/**
 * Simulates SendGrid's two webhooks against the API under test, from a message the app wrote to the pickup folder:
 *  - Inbound Parse: a multipart post (default "parsed" mode) addressed to the message's Reply-To, with the secret in the URL.
 *  - Event Webhook: a JSON batch signed with the run's P-256 key (ECDSA over timestamp + body, DER, base64), dated by the
 *    server clock so the signature-age check passes after the test clock moved.
 */
export interface InboundOptions {
  /** Reply text. Fake classifier markers: [[unsubscribe]], [[ooo]], [[not-interested]], [[review]]; anything else = Interested. */
  text: string;
  from?: string;
  fromName?: string;
  subject?: string;
  /** Adds Auto-Submitted / X-Autoreply headers (an out-of-office). */
  autoReply?: boolean;
  messageId?: string;
}

export async function postInboundReply(http: APIRequestContext, original: PickupEmail, o: InboundOptions): Promise<string> {
  const replyTo = original.replyTo?.address;
  if (!replyTo) throw new Error(`"${original.subject}" has no Reply-To to answer`);
  const from = o.from ?? original.to.address;
  const messageId = o.messageId ?? `<reply-${randomUUID()}@mail.example.test>`;
  const originalId = original.headers['Message-ID'] ?? original.headers['Message-Id'];
  const subject = o.subject ?? `${o.autoReply ? 'Automatic reply' : 'Re'}: ${original.subject}`;
  const headers = [
    `From: ${o.fromName ?? 'E2E Lead'} <${from}>`,
    `To: ${replyTo}`,
    `Subject: ${subject}`,
    `Date: ${new Date().toUTCString()}`,
    `Message-ID: ${messageId}`,
    ...(originalId ? [`In-Reply-To: ${originalId}`, `References: ${originalId}`] : []),
    ...(o.autoReply ? ['Auto-Submitted: auto-replied', 'X-Autoreply: yes'] : []),
    'MIME-Version: 1.0',
    'Content-Type: text/plain; charset=UTF-8'
  ].join('\n') + '\n';

  const quoted = original.text.split('\n').map(l => `> ${l}`).join('\n');
  const response = await http.post(`${env.apiUrl}/api/v1/webhooks/sendgrid/inbound?secret=${encodeURIComponent(env.inboundSecret)}`, {
    multipart: {
      from: `${o.fromName ?? 'E2E Lead'} <${from}>`,
      to: replyTo,
      subject,
      headers,
      text: `${o.text}\n\nOn a recent day, ZenLead wrote:\n${quoted}\n`,
      dkim: '{@example.test : pass}',
      SPF: 'pass',
      envelope: JSON.stringify({ to: [replyTo], from }),
      charsets: JSON.stringify({ to: 'UTF-8', from: 'UTF-8', subject: 'UTF-8', text: 'UTF-8' })
    }
  });
  expect(response.status(), await response.text()).toBe(200);
  return messageId;
}

export type EventType = 'processed' | 'delivered' | 'open' | 'click' | 'bounce' | 'dropped' | 'deferred' | 'spamreport' | 'unsubscribe';

export interface EventSpec {
  type: EventType;
  email: PickupEmail;
  /** Event time; defaults to the server clock. */
  at?: Date;
  bounceType?: 'bounce' | 'blocked';
  reason?: string;
}

/** Builds one event in SendGrid's documented shape; custom args (emailMessageId, workspaceId, …) are top-level fields. */
function eventPayload(e: EventSpec, now: Date): Record<string, unknown> {
  return {
    email: e.email.to.address,
    timestamp: Math.floor((e.at ?? now).getTime() / 1000),
    event: e.type,
    sg_event_id: `evt-${randomUUID()}`,
    sg_message_id: `${e.email.id}.filter0001`,
    'smtp-id': `<${e.email.id}@e2e>`,
    category: e.email.categories,
    ...e.email.customArgs,
    ...(e.type === 'bounce' ? { type: e.bounceType ?? 'bounce', reason: e.reason ?? '550 5.1.1 user unknown', status: '5.1.1' } : {}),
    ...(e.type === 'open' ? { sg_machine_open: false, useragent: 'Mozilla/5.0' } : {})
  };
}

export function sign(timestamp: string, body: string): string {
  const signer = createSign('SHA256');
  signer.update(timestamp + body);
  signer.end();
  return signer.sign({ key: env.eventPrivateKey, dsaEncoding: 'der' }).toString('base64');
}

export async function postEvents(http: APIRequestContext, serverNow: Date, events: EventSpec[]): Promise<void> {
  const body = JSON.stringify(events.map(e => eventPayload(e, serverNow)));
  const timestamp = String(Math.floor(serverNow.getTime() / 1000));
  const response = await http.post(`${env.apiUrl}/api/v1/webhooks/sendgrid/events`, {
    headers: {
      'Content-Type': 'application/json',
      'X-Twilio-Email-Event-Webhook-Signature': sign(timestamp, body),
      'X-Twilio-Email-Event-Webhook-Timestamp': timestamp
    },
    data: body
  });
  expect(response.status(), await response.text()).toBeLessThan(300);
}
