import { useQuery } from '@tanstack/react-query';
import { api } from '../api/client';
import { unwrap } from '../api/problem';
import type { components } from '../api/schema';
import { addDecimals, sumAmounts } from '../format/money';

export type DocumentTrail = components['schemas']['DocumentTrail'];
export type TrailLink = components['schemas']['TrailLink'];
export type DocumentRef = components['schemas']['DocumentRef'];

/** Starea unei legaturi (core.DocumentLink): 0 inactiva · 1 in ciorna · 2 activa. */
export const LinkState = { inactive: 0, draft: 1, active: 2 } as const;

export const trailKeys = {
  all: ['core', 'document-trail'] as const,
  document: (d: DocumentRef, includeInactive: boolean) => ['core', 'document-trail', d.module, d.documentType, d.documentId, includeInactive] as const,
};

/** Drumul documentului in ambele sensuri (Nucleu 3.6.5), pe firma curenta; numerele documentelor le da ecranul care il afiseaza. */
export function useDocumentTrail(document: DocumentRef, includeInactive: boolean) {
  return useQuery({
    queryKey: trailKeys.document(document, includeInactive),
    queryFn: async ({ signal }) =>
      unwrap(
        await api.GET('/api/core/document-links/trail', {
          params: {
            query: { Module: document.module, DocumentType: document.documentType, DocumentId: document.documentId, IncludeInactive: includeInactive },
          },
          signal,
        }),
      ),
  });
}

/** Un pas al drumului: documentul de pe celalalt capat al legaturii si cantitatile pe grupuri de consum. */
export interface TrailStep {
  readonly direction: -1 | 1;
  readonly depth: number;
  readonly other: DocumentRef;
  readonly links: readonly TrailLink[];
}

const keyOf = (d: DocumentRef) => `${d.documentType}#${d.documentId}`;

/**
 * Grupeaza legaturile pe document: amonte (sursele, de la cel mai apropiat la cel mai departat), apoi aval. Un document legat pe mai multe
 * grupuri de consum (RECEIVE si INVOICE) apare o data, cu toate grupurile lui. `onlyValidated` lasa doar legaturile active (fara ciorne).
 */
export function trailSteps(trail: DocumentTrail, onlyValidated: boolean): { upstream: TrailStep[]; downstream: TrailStep[] } {
  const steps = new Map<string, { direction: -1 | 1; depth: number; other: DocumentRef; links: TrailLink[] }>();
  for (const link of trail.links) {
    if (onlyValidated && link.state !== LinkState.active) continue;
    const direction: -1 | 1 = link.direction < 0 ? -1 : 1;
    const other = direction === -1 ? link.source : link.dest;
    const key = `${direction}|${keyOf(other)}`;
    const step = steps.get(key);
    if (step === undefined) steps.set(key, { direction, depth: link.depth, other, links: [link] });
    else {
      step.depth = Math.min(step.depth, link.depth);
      step.links.push(link);
    }
  }
  const all = [...steps.values()].sort(
    (a, b) => a.depth - b.depth || a.other.documentType.localeCompare(b.other.documentType) || a.other.documentId - b.other.documentId,
  );
  return { upstream: all.filter((s) => s.direction === -1).reverse(), downstream: all.filter((s) => s.direction === 1) };
}

/** Cantitatea din legaturi pe un grup de consum: activa (consumata) si in ciorna (rezervata); valoarea in lei cand legatura e pe antet. */
export function groupTotals(links: readonly TrailLink[]): { group: string; active: string; draft: string; amountRon: string }[] {
  const byGroup = new Map<string, { group: string; active: string; draft: string; amountRon: string }>();
  for (const l of links) {
    if (l.state === LinkState.inactive) continue;
    const row = byGroup.get(l.consumptionGroup) ?? { group: l.consumptionGroup, active: '0', draft: '0', amountRon: '0.00' };
    if (l.state === LinkState.active) row.active = addDecimals(row.active, l.qty);
    else row.draft = addDecimals(row.draft, l.qty);
    row.amountRon = sumAmounts([row.amountRon, l.amountRon]);
    byGroup.set(l.consumptionGroup, row);
  }
  return [...byGroup.values()].sort((a, b) => a.group.localeCompare(b.group));
}
