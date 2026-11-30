import { mkdirSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';
import { uid } from './data';

export interface GeneratedCsv {
  path: string;
  fileName: string;
  rows: number;
  /** Rows the import should create. */
  expectedImported: number;
  /** Rows repeating an email seen earlier in the file. */
  expectedDuplicates: number;
  /** Rows with a missing or malformed email. */
  expectedInvalid: number;
  /** Emails of the rows expected to import. */
  emails: string[];
  invalidValues: string[];
}

export interface CsvOptions {
  rows: number;
  delimiter?: ',' | ';';
  /** Write Latin-1 instead of UTF-8 (accented names exercise the encoding probe). */
  latin1?: boolean;
  /** Every n-th row repeats the previous row's email (0 = none). */
  duplicateEvery?: number;
  /** Every n-th row has an invalid email (0 = none). */
  invalidEvery?: number;
  dir: string;
}

const FIRST = ['José', 'Zoë', 'Björn', 'Amélie', 'Ana', 'Lars', 'Chloé', 'Mårten', 'Noël', 'Renée'];
const LAST = ['García', 'Müller', 'Øster', 'Dubois', 'Smith', 'Nuñez', 'Lefèvre', 'Brontë'];
const COMPANIES = ['Acme Ltd', 'Globex GmbH', 'Initech, Inc.', 'Umbrella "Labs"', 'Hooli'];

/** Quotes a field when it holds the delimiter, a quote or a newline (RFC 4180). */
function field(value: string, delimiter: string): string {
  return /["\n\r]/.test(value) || value.includes(delimiter) ? `"${value.replace(/"/g, '""')}"` : value;
}

/**
 * A "messy" lead CSV: headers with odd casing/spacing, quoted fields containing the delimiter, accented names, duplicates and
 * invalid emails at known positions, so the expected result counts are exact.
 */
export function generateLeadsCsv(o: CsvOptions): GeneratedCsv {
  const d = o.delimiter ?? ',';
  const id = uid();
  const header = ['First Name', ' last name ', 'Work Email', 'Company', 'Job Title', 'Country'];
  const lines = [header.map(h => field(h, d)).join(d)];
  const emails: string[] = [];
  const invalidValues: string[] = [];
  let duplicates = 0;
  let previous = '';
  for (let i = 1; i <= o.rows; i++) {
    let mail: string;
    if (o.invalidEvery && i % o.invalidEvery === 0) {
      mail = i % 2 === 0 ? `not-an-email-${i}` : '';
      invalidValues.push(mail);
    } else if (o.duplicateEvery && i % o.duplicateEvery === 0 && previous) {
      mail = previous.toUpperCase();   // same address, different case: still a duplicate
      duplicates++;
    } else {
      mail = `csv-${id}-${i}@example.test`;
      emails.push(mail);
      previous = mail;
    }
    const row = [FIRST[i % FIRST.length], LAST[i % LAST.length], mail, COMPANIES[i % COMPANIES.length], 'Buyer', 'United Kingdom'];
    lines.push(row.map(v => field(v, d)).join(d));
  }
  mkdirSync(o.dir, { recursive: true });
  const fileName = `leads-${id}${o.latin1 ? '-latin1' : ''}.csv`;
  const path = join(o.dir, fileName);
  writeFileSync(path, Buffer.from(lines.join('\r\n') + '\r\n', o.latin1 ? 'latin1' : 'utf8'));
  return {
    path, fileName, rows: o.rows, expectedImported: emails.length, expectedDuplicates: duplicates,
    expectedInvalid: invalidValues.length, emails, invalidValues
  };
}
