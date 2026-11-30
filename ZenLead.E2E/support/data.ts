import { randomUUID } from 'node:crypto';
import type { TestInfo } from '@playwright/test';

/** Run id shared by every worker of one run (the config sets it once in the runner process; workers inherit it). */
export const RUN_ID = (process.env.E2E_RUN_ID ??= randomUUID().replace(/-/g, '').slice(0, 6));

let counter = 0;

/** A short id unique within the run: run id + worker + counter + randomness (retries get new values too). */
export function uid(info?: Pick<TestInfo, 'workerIndex'>): string {
  counter += 1;
  return `${RUN_ID}${info ? `w${info.workerIndex}` : ''}${counter}${randomUUID().slice(0, 4)}`;
}

/** `<purpose>-<id>@example.test`: never deliverable, and on the E2E send allow-list. */
export function email(purpose: string, info?: Pick<TestInfo, 'workerIndex'>): string {
  return `${purpose}-${uid(info)}@example.test`.toLowerCase();
}

/** A password that meets the server rules (8+, upper, lower, digit, symbol), generated per call. Never a fixed value. */
export function password(): string {
  return `Zl!${randomUUID().replace(/-/g, '')}A1`;
}

export function workspaceName(prefix = 'E2E Co'): string {
  return `${prefix} ${uid()}`;
}

/** Monday 10:00 Europe/London, at least `minDaysAhead` days after `from`: inside the default send window, weekdays only. */
export function nextMondayTenLondon(from: Date, minDaysAhead = 1): Date {
  const d = new Date(Date.UTC(from.getUTCFullYear(), from.getUTCMonth(), from.getUTCDate() + minDaysAhead));
  while (d.getUTCDay() !== 1) d.setUTCDate(d.getUTCDate() + 1);
  // 10:00 local = 10:00 UTC minus the London offset on that day (0 in GMT, 1 in BST)
  const probe = new Date(Date.UTC(d.getUTCFullYear(), d.getUTCMonth(), d.getUTCDate(), 10));
  const londonHour = Number(new Intl.DateTimeFormat('en-GB', { timeZone: 'Europe/London', hour: '2-digit', hourCycle: 'h23' }).format(probe));
  probe.setUTCHours(10 - (londonHour - 10));
  return probe;
}

export const DAY_MS = 24 * 60 * 60 * 1000;
