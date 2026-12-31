import { createHmac } from 'node:crypto';
import { existsSync, readFileSync, statSync, writeFileSync } from 'node:fs';
import { expect, type Locator, type Page } from '@playwright/test';

/** Ziua României („aaaa-ll-zz”), ca pe server (NET-29): între miezul nopții și ora 2–3, ziua UTC e încă cea de ieri. */
export const todayRo = (): string => new Date().toLocaleDateString('sv-SE', { timeZone: 'Europe/Bucharest' });

/** Parola nouă a utilizatorului, după prima schimbare din rularea curentă (fișierul de lângă parola temporară, mai nou decât ea). */
export function changedPasswordFile(passwordFile: string): string {
  return `${passwordFile}.changed`;
}

/**
 * Autentificarea cu parola temporara, schimbarea ei si a doua autentificare (paginile Razor /account/*). Parola temporară se resetează o singură dată pe rulare (global-setup),
 * deci testele următoare ale aceluiași utilizator se autentifică direct cu parola schimbată.
 */
export async function signInFirstTime(page: Page, userName: string, passwordFile: string): Promise<void> {
  const changed = changedPasswordFile(passwordFile);
  if (existsSync(changed) && statSync(changed).mtimeMs > statSync(passwordFile).mtimeMs) {
    await page.goto('/');
    await expect(page).toHaveURL(/\/account\/login/);
    await signIn(page, userName, readFileSync(changed, 'utf8').trim());
    await expect(page).toHaveURL(/\/$/);
    return;
  }

  const temporary = readFileSync(passwordFile, 'utf8').trim();
  const newPassword = `Nou#${Date.now().toString(36)}Ab9`;
  await page.goto('/');
  await expect(page).toHaveURL(/\/account\/login/);
  await signIn(page, userName, temporary);
  await expect(page).toHaveURL(/\/account\/password$/);
  await page.locator('#NewPassword').fill(newPassword);
  await page.locator('#ConfirmPassword').fill(newPassword);
  await page.locator('form button[type="submit"].primary').click();
  await expect(page).toHaveURL(/\/account\/login\?Message=changed/);
  writeFileSync(changed, newPassword, 'utf8');
  await signIn(page, userName, newPassword);
  await expect(page).toHaveURL(/\/$/);
}

const watched = new WeakSet<Page>();

/**
 * Ce oprește politica de conținut a serverului (R229) în paginile deschise de aici înainte. Evenimentul browserului le cuprinde pe toate; consola nu spune
 * nimic despre un `eval` oprit, dacă biblioteca își prinde eroarea.
 */
export async function onBlockedContent(page: Page, blocked: (text: string) => void): Promise<void> {
  const prefix = 'politica de conținut: ';
  page.on('console', (message) => {
    if (message.text().startsWith(prefix)) blocked(message.text());
  });
  await page.addInitScript({
    content: `document.addEventListener('securitypolicyviolation', (e) => console.warn('${prefix}' + e.effectiveDirective + ' ' + (e.blockedURI || e.sample) + ' în ' + location.pathname));`,
  });
}

/** Un ecran sau o bibliotecă pe care politica o oprește pică testul, oricare ar fi el. `signIn` o pune singură; o pagină fără autentificare o cere. */
export async function failOnBlockedContent(page: Page): Promise<void> {
  if (watched.has(page)) return;
  watched.add(page);
  await onBlockedContent(page, (text) => {
    expect.soft(text, 'oprit de politica de conținut').toBe('');
  });
}

export async function signIn(page: Page, userName: string, password: string): Promise<void> {
  await failOnBlockedContent(page);
  await page.locator('#UserName').fill(userName);
  await page.locator('#Password').fill(password);
  await page.locator('button[type="submit"]').click();
}

/** Intervalul de 30 s de acum al codurilor TOTP. */
export const totpStep = (): number => Math.floor(Date.now() / 30_000);

/** Codul TOTP (RFC 6238: HMAC-SHA1, 30 s, 6 cifre) al unui interval, din cheia Base32 afisata la activarea 2FA. */
export function totp(sharedKey: string, step: number): string {
  const alphabet = 'ABCDEFGHIJKLMNOPQRSTUVWXYZ234567';
  let bits = '';
  for (const ch of sharedKey.replace(/[\s=]/g, '').toUpperCase()) bits += alphabet.indexOf(ch).toString(2).padStart(5, '0');
  const key = Buffer.from((bits.match(/.{8}/g) ?? []).map((b) => parseInt(b, 2)));
  const counter = Buffer.alloc(8);
  counter.writeBigUInt64BE(BigInt(step));
  const hmac = createHmac('sha1', key).update(counter).digest();
  const offset = (hmac[hmac.length - 1] ?? 0) & 0x0f;
  return String((hmac.readUInt32BE(offset) & 0x7fffffff) % 1_000_000).padStart(6, '0');
}

/** Un CUI valid (cifra de control ANAF, cheia 753217532), diferit la fiecare rulare. */
export function newFiscalCode(): string {
  const body = String(Date.now() % 100_000_000)
    .padStart(8, '1')
    .slice(0, 8);
  const key = '753217532';
  const padded = body.padStart(9, '0');
  let sum = 0;
  for (let i = 0; i < 9; i++) {
    sum += Number(padded[i]) * Number(key[i]);
  }
  return body + String(((sum * 10) % 11) % 10);
}

/** Un IBAN românesc valid (mod 97), diferit la fiecare rulare; codul băncii deosebește două conturi făcute în aceeași clipă. */
export function newIban(bank = 'AAAA'): string {
  const account = `${bank}${String(Date.now()).padStart(16, '0').slice(-16)}`;
  const numeric = `${account}RO00`.replace(/[A-Z]/g, (c) => String(c.charCodeAt(0) - 55));
  let remainder = 0;
  for (const digit of numeric) {
    remainder = (remainder * 10 + Number(digit)) % 97;
  }
  return `RO${String(98 - remainder).padStart(2, '0')}${account}`;
}

/** Simulatorul ANAF al mediului e2e din Docker (build/test-e2e.ps1, WireMock); fara el, testele care interogheaza ANAF se sar. */
export const anafSimulator = process.env.ERP_E2E_ANAF_SIMULATOR === '1';

/** Mailpit-ul mediului e2e din Docker (build/test-e2e.ps1); fara el (baza de dezvoltare), verificarea emailurilor se sare. */
export const mailpitUrl = process.env.ERP_E2E_MAILPIT_URL;

/** Textul celui mai nou email prins pentru adresa data; undefined cat timp nu a sosit niciunul. */
export async function lastEmailText(to: string): Promise<string | undefined> {
  const search = await fetch(`${mailpitUrl}/api/v1/search?query=${encodeURIComponent(`to:"${to}"`)}`);
  const id = ((await search.json()) as { messages: { ID: string }[] }).messages[0]?.ID;
  if (id === undefined) return undefined;
  const message = await fetch(`${mailpitUrl}/api/v1/message/${id}`);
  return ((await message.json()) as { Text: string }).Text;
}

export interface CaughtEmail {
  readonly subject: string;
  readonly to: readonly string[];
  readonly attachments: number;
}

/** Emailurile prinse de Mailpit pentru adresa data, cele mai noi primele. */
export async function caughtEmails(to: string): Promise<CaughtEmail[]> {
  if (mailpitUrl === undefined) return [];
  const response = await fetch(`${mailpitUrl}/api/v1/search?query=${encodeURIComponent(`to:"${to}"`)}`);
  if (!response.ok) throw new Error(`Mailpit a răspuns ${response.status}.`);
  const body = (await response.json()) as { messages: { Subject: string; To: { Address: string }[]; Attachments: number }[] };
  return body.messages.map((m) => ({ subject: m.Subject, to: m.To.map((a) => a.Address), attachments: m.Attachments }));
}

/** Alege din lista cu căutare (Syncfusion) a selectorului dat: deschide lista, scrie textul, confirmă rândul focalizat. */
export async function pick(page: Page, picker: Locator, text: string) {
  await page.waitForLoadState('networkidle');
  await picker.locator('.e-ddl').first().click();
  const popup = page.locator('.e-ddl.e-popup.e-popup-open');
  await expect(popup.locator('input.e-input-filter')).toBeFocused();
  await page.keyboard.type(text, { delay: 30 });
  await expect(popup.locator('li.e-item-focus')).toHaveCount(1);
  await expect(popup.locator('li.e-item-focus')).toContainText(text);
  await page.keyboard.press('Enter');
  await expect(popup).toBeHidden();
}
