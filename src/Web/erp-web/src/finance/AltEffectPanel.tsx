import { useQueries } from '@tanstack/react-query';
import { api } from '../api/client';
import { unwrap } from '../api/problem';
import type { components } from '../api/schema';
import { t } from '../i18n';
import { chartKeys, useAltCharts } from './AltChartsPage';

type Simulation = components['schemas']['SimulationDto'];

/** O linie a notei, cu atributele de care depinde maparea (C1 3.5). */
export interface EffectLine {
  readonly accountCode: string;
  readonly side: number;
  readonly partnerId: number | undefined;
  readonly costCenterId: number | undefined;
  readonly projectId: number | undefined;
}

/** Textul efectului unei linii intr-un plan: „612 → 6110 / 6400 (60 / 40%)” sau „6028 → nemapat”. */
export function effectText(accountCode: string, simulation: Simulation | undefined): string {
  if (simulation === undefined) return `${accountCode} → …`;
  if (simulation.targets.length === 0) return `${accountCode} → ${t('manual.alt.unmapped')}`;
  const codes = simulation.targets.map((x) => x.code).join(' / ');
  return simulation.targets.length === 1
    ? `${accountCode} → ${codes} ${simulation.targets[0]?.name ?? ''}`.trimEnd()
    : `${accountCode} → ${codes} (${simulation.targets.map((x) => x.percent).join(' / ')}%)`;
}

/**
 * „Efect în planurile alternative” din editorul notei manuale (02.02, macheta c2-02; C1 4.3): pentru fiecare plan alternativ activ al firmei,
 * contul in care ajunge fiecare linie, cu acelasi simulator ca maparea la validare (C1-A9). Liniile identice se simuleaza o singura data.
 */
export function AltEffectPanel({ lines, date, companyId }: { readonly lines: readonly EffectLine[]; readonly date: string; readonly companyId: number }) {
  const charts = useAltCharts();
  // Lista planurilor are doar numarul firmelor; firmele planului vin din detaliul lui (aceeasi cheie ca ecranul planurilor).
  const candidates = (charts.data ?? []).filter((c) => c.isActive && c.companyCount > 0);
  const details = useQueries({
    queries: candidates.map((c) => ({
      queryKey: [...chartKeys.all, c.id],
      staleTime: 60_000,
      queryFn: async () => unwrap(await api.GET('/api/finance/charts/{id}', { params: { path: { id: c.id } } })),
    })),
  });
  const active = details.flatMap((d) => (d.data !== undefined && d.data.companies.some((x) => x.companyId === companyId) ? [d.data] : []));
  const unique = [...new Map(lines.map((l) => [JSON.stringify(l), l])).values()];
  const pairs = active.flatMap((c) => unique.map((l) => ({ chart: c.id, line: l })));
  const results = useQueries({
    queries: pairs.map(({ chart, line }) => ({
      queryKey: ['finance', 'charts', chart, 'simulate', line, date],
      staleTime: 60_000,
      queryFn: async () =>
        unwrap(
          await api.GET('/api/finance/charts/{id}/simulate', {
            params: {
              path: { id: chart },
              query: {
                accountCode: line.accountCode,
                side: line.side,
                onDate: date,
                ...(line.partnerId === undefined ? {} : { partnerId: line.partnerId }),
                ...(line.costCenterId === undefined ? {} : { costCenterId: line.costCenterId }),
                ...(line.projectId === undefined ? {} : { projectId: line.projectId }),
              },
            },
          }),
        ),
    })),
  });
  if (active.length === 0 || unique.length === 0) return null;
  return (
    <section className="card" aria-label={t('manual.alt.title')}>
      <h3>{t('manual.alt.title')}</h3>
      <ul>
        {active.map((c) => {
          const texts = unique.map((l) => {
            const index = pairs.findIndex((p) => p.chart === c.id && p.line === l);
            return { line: l, sim: results[index]?.data };
          });
          const unmapped = texts.filter((x) => x.sim !== undefined && x.sim.targets.length === 0).length;
          return (
            <li key={c.id}>
              <span className="mono strong">{c.code}</span>{' '}
              {unmapped === 0 && texts.every((x) => x.sim !== undefined) ? <span className="muted">{t('manual.alt.complete')} · </span> : null}
              {texts.map((x) => effectText(x.line.accountCode, x.sim)).join('; ')}
            </li>
          );
        })}
      </ul>
    </section>
  );
}
