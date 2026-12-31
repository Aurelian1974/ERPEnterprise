import { addDecimals, decimalOrNull } from '../format/money';
import { useQuery } from '@tanstack/react-query';
import { api } from '../api/client';
import { fileToBase64 } from '../api/download';
import { ApiError, unwrap, withoutRow } from '../api/problem';
import type { components } from '../api/schema';

// Scanarea inventarului pe telefon (02.15 M7 3.2; pasul M7.2; ecranul m7-02): locațiile comisiei, lista locației păstrată pentru lucrul offline,
// coada scanărilor (fiecare cu ScanId generat aici, ca o retrimitere să nu dubleze, M7-A2) și aplicarea locală a unei scanări până la confirmarea
// serverului.

type S = components['schemas'];
export type ScanScope = S['AssetCountScopeDto'];
export type ScanList = S['AssetCountScanListDto'];
export type ScanLine = S['AssetCountScanLineDto'];
export type ExtraScan = S['AssetCountExtraScanDto'];
export type ScanResult = S['AssetCountScanResultDto'];

export interface QueuedScan {
  readonly countId: number;
  readonly scanId: string;
  readonly locationId: number;
  readonly code: string | null;
  readonly quantity: number | null;
  readonly condition: number | null;
  readonly description: string | null;
  readonly scannedAt: string;
  /** Bunul găsit are eticheta deteriorată (M7 4.3, pasul M7.7a): intră în coada etichetelor de reînnoit. */
  readonly labelRenewal?: boolean;
}

export const scanKeys = {
  all: ['fa', 'count-scan'] as const,
  scope: () => [...scanKeys.all, 'scope'] as const,
  list: (countId: number, locationId: number) => [...scanKeys.all, 'list', countId, locationId] as const,
};

const listKey = (countId: number, locationId: number) => `erp.fa.scan.list.${String(countId)}.${String(locationId)}`;
const queueKey = 'erp.fa.scan.queue';
const scopeKey = 'erp.fa.scan.scope';

/** Locațiile comisiei salvate pe telefon (plan 5.1, E20): pagina le arată și fără legătură cu serverul. */
export function storedScope(): ScanScope[] | undefined {
  const raw = localStorage.getItem(scopeKey);
  return raw === null ? undefined : (JSON.parse(raw) as ScanScope[]);
}

export function storeScope(scope: readonly ScanScope[]): void {
  localStorage.setItem(scopeKey, JSON.stringify(scope));
}

/** Lista locației salvată pe telefon (pentru lucrul offline). */
export function storedList(countId: number, locationId: number): ScanList | undefined {
  const raw = localStorage.getItem(listKey(countId, locationId));
  return raw === null ? undefined : (JSON.parse(raw) as ScanList);
}

export function storeList(list: ScanList): void {
  localStorage.setItem(listKey(list.header.assetCountId, list.header.locationId), JSON.stringify(list));
}

export function readQueue(): QueuedScan[] {
  const raw = localStorage.getItem(queueKey);
  return raw === null ? [] : (JSON.parse(raw) as QueuedScan[]);
}

export function writeQueue(queue: readonly QueuedScan[]): void {
  if (queue.length === 0) localStorage.removeItem(queueKey);
  else localStorage.setItem(queueKey, JSON.stringify(queue));
}

/**
 * Codul scanat redus la numărul de inventar (plan 5.1, E10): codul DataMatrix are după „|” și denumirea bunului, care nu se folosește la scanare.
 */
export function scannedCode(text: string): string {
  const end = text.indexOf('|');
  return (end < 0 ? text : text.slice(0, end)).trim();
}

export function newScan(
  countId: number,
  locationId: number,
  fields: Partial<Pick<QueuedScan, 'code' | 'quantity' | 'condition' | 'description' | 'labelRenewal'>>,
  now: Date = new Date(),
): QueuedScan {
  const code = scannedCode(fields.code ?? '');
  return {
    countId,
    locationId,
    scanId: crypto.randomUUID(),
    code: code === '' ? null : code,
    quantity: fields.quantity ?? null,
    condition: fields.condition ?? null,
    description: fields.description?.trim() || null,
    scannedAt: now.toISOString(),
    labelRenewal: fields.labelRenewal === true,
  };
}

export type LocalOutcome = 'found' | 'otherLocation' | 'unknown' | 'unlabeled';

/**
 * Aplică scanarea pe lista locației, ca pe server: eticheta de pe listă = găsit (cantitatea numărată sau +1 pe pozițiile OB, 1 în rest);
 * eticheta necunoscută local rămâne „de verificat” până răspunde serverul (poate fi a altei locații sau extra).
 */
export function applyScan(list: ScanList, scan: QueuedScan): { list: ScanList; outcome: LocalOutcome; line?: ScanLine } {
  if (scan.code === null) return { list, outcome: 'unlabeled' };
  const key = scan.code.toUpperCase();
  const index = list.lines.findIndex((l) => l.labelCode.toUpperCase() === key);
  const line = list.lines[index];
  if (line === undefined) return { list, outcome: 'unknown' };
  const found = line.lineKind !== 2 ? '1' : (decimalOrNull(scan.quantity) ?? addDecimals(line.foundQuantity, '1'));
  const updated: ScanLine = {
    ...line,
    foundQuantity: found,
    foundLocationId: scan.locationId,
    condition: scan.condition ?? line.condition,
    scannedAt: scan.scannedAt,
    labelRenewal: line.labelRenewal || scan.labelRenewal === true,
  };
  const lines = list.lines.map((l, i) => (i === index ? updated : l));
  const outcome = line.expectedLocationId === null || line.expectedLocationId === scan.locationId ? 'found' : 'otherLocation';
  return { list: { ...list, lines }, outcome, line: updated };
}

/**
 * Căutarea bunului cu eticheta deteriorată (M7 4.3): după cod, denumire sau serie, fără diacritice și majuscule; textul gol păstrează toată lista.
 */
export function matchesSearch(line: ScanLine, text: string): boolean {
  const fold = (v: string | null | undefined) =>
    (v ?? '')
      .normalize('NFD')
      .replace(/[\u0300-\u036f]/g, '')
      .toLowerCase();
  const needle = fold(text.trim());
  return needle === '' || [line.labelCode, line.name, line.serialNumber].some((v) => fold(v).includes(needle));
}

/** Contoarele de pe telefon: liniile așteptate în locație, câte sunt găsite și câte lipsesc. */
export function scanCounters(list: ScanList): { expected: number; found: number; missing: number } {
  const here = list.lines.filter((l) => l.expectedLocationId === list.header.locationId);
  const found = here.filter((l) => l.scannedAt !== null).length;
  return { expected: here.length, found, missing: here.length - found };
}

export function useScanScope() {
  return useQuery({
    queryKey: scanKeys.scope(),
    queryFn: async () => {
      const scope = unwrap(await api.GET('/api/fixed-assets/asset-counts/scan-scope'));
      storeScope(scope);
      return scope;
    },
    // Fără rețea, telefonul lucrează cu locațiile păstrate și o spune singur (plan 5.1, E20); lista deja citită care nu se recitește o spune cadrul.
    meta: { optional: true },
  });
}

/**
 * Scanările unui lot pe care serverul le-a refuzat pe rând (400 cu erorile pe `scans[i]`, de exemplu un cod mai lung de 40 de caractere): ScanId -> mesajele lor,
 * fără poziția din lot: anunțul numește scanarea.
 * Numai ele ies din coadă, restul lotului pleacă din nou (R137). `undefined` = refuzul privește tot lotul (inventar închis, fără drept, eroare fără scanare).
 */
export function rejectedScans(error: unknown, batch: readonly QueuedScan[]): Map<string, string[]> | undefined {
  if (!(error instanceof ApiError) || error.status !== 400) return undefined;
  const rejected = new Map<string, string[]>();
  const fields = Object.entries(error.fieldErrors);
  for (const [field, messages] of fields) {
    const index = /^scans\[(\d+)\]/.exec(field)?.[1];
    const scan = index === undefined ? undefined : batch[Number(index)];
    if (scan === undefined) return undefined;
    rejected.set(scan.scanId, [...(rejected.get(scan.scanId) ?? []), ...messages.map(withoutRow)]);
  }
  return rejected.size > 0 ? rejected : undefined;
}

export const scanApi = {
  list: async (countId: number, locationId: number) =>
    unwrap(
      await api.GET('/api/fixed-assets/asset-counts/{id}/scan-list', {
        params: { path: { id: countId }, query: { locationId } },
      }),
    ),
  /** Căutarea etichetei deteriorate în tot inventarul (plan 5.1, E9), numai online. */
  search: async (countId: number, text: string) =>
    unwrap(
      await api.GET('/api/fixed-assets/asset-counts/{id}/scan-search', {
        params: { path: { id: countId }, query: { text: text.trim() } },
      }),
    ),
  /** Trimite scanările; o eroare de rețea aruncă (coada rămâne), o eroare a serverului întoarce problema. */
  send: async (countId: number, scans: readonly QueuedScan[]) =>
    api.POST('/api/fixed-assets/asset-counts/{id}/scans', {
      params: { path: { id: countId } },
      body: {
        id: countId,
        scans: scans.map((s) => ({
          scanId: s.scanId,
          locationId: s.locationId,
          code: s.code,
          quantity: decimalOrNull(s.quantity),
          condition: s.condition,
          description: s.description,
          scannedAt: s.scannedAt,
          labelRenewal: s.labelRenewal === true,
        })),
      },
    }),
  finish: async (countId: number, locationId: number) =>
    unwrap(
      await api.POST('/api/fixed-assets/asset-counts/{id}/locations/{locationId}/finish', {
        params: { path: { id: countId, locationId } },
      }),
    ),
  photo: async (countId: number, scanId: string, file: File) =>
    unwrap(
      await api.POST('/api/fixed-assets/asset-counts/{id}/scans/{scanId}/photo', {
        params: { path: { id: countId, scanId } },
        body: { id: countId, scanId, fileName: file.name, content: await fileToBase64(file) },
      }),
    ),
};

/**
 * Descarcă pe telefon listele tuturor locațiilor comisiei (plan 5.1, E20), cu scanările din coadă reaplicate peste lista serverului, ca scanarea
 * să meargă offline și în celelalte locații. Întoarce câte liste au fost salvate; o eroare oprește descărcarea (listele salvate rămân).
 */
export async function downloadLists(scope: readonly ScanScope[], load: typeof scanApi.list = scanApi.list): Promise<number> {
  let saved = 0;
  for (const s of scope) {
    const fresh = await load(s.assetCountId, s.locationId);
    const queued = readQueue().filter((q) => q.countId === s.assetCountId && q.locationId === s.locationId);
    storeList(queued.reduce((l, q) => applyScan(l, q).list, fresh));
    saved += 1;
  }
  return saved;
}
