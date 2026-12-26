import { decimalOf, decimalOrNull } from '../format/money';
import { useState } from 'react';
import type { CurrentUser } from '../api/session';
import { DateInput } from '../components/DateInput';
import { ErrorBanner } from '../components/Field';
import { LoadError } from '../components/LoadError';
import { openRecord } from '../components/openRecord';
import { useDraftGuard } from '../components/useDraftGuard';
import { useMergedDraft } from '../components/useMergedDraft';
import { todayIso } from '../format/date';
import { t, type TextKey } from '../i18n';
import { analysisApi, useCommissionSchemes, useReportSettings, type CommissionScheme, type ReportSettings } from './analysisApi';
import { useRunner } from './DocumentParts';
import { groupPath, useItemLookups } from '../items/itemApi';
import { errorText, numberText, parseNumber, useSalesAgents } from './salesApi';

const loading = (q: { isError: boolean; error: unknown; refetch: () => unknown }) =>
  q.isError ? (
    <LoadError message={errorText(q.error)} onRetry={() => void q.refetch()} />
  ) : (
    <p className="muted" role="status">
      {t('app.loading')}
    </p>
  );

type NumberKey =
  'serviceCompleteTolerancePct' | 'serviceOnTimeLateDays' | 'commissionCalcDay' | 'inactiveCustomerDays' | 'decliningCustomerPct' | 'classAPct' | 'classBPct';
const LIMITS: Record<NumberKey, readonly [number, number, boolean]> = {
  serviceCompleteTolerancePct: [0, 100, false],
  serviceOnTimeLateDays: [0, 255, true],
  commissionCalcDay: [1, 28, true],
  inactiveCustomerDays: [1, 3650, true],
  decliningCustomerPct: [0, 100, false],
  classAPct: [0.01, 99.99, false],
  classBPct: [0.01, 100, false],
};
const KEYS = Object.keys(LIMITS) as NumberKey[];

/** O setare numerica e in afara intervalului ei (sau nu e intreaga, unde se cere). */
export function settingInvalid(key: NumberKey, text: string): boolean {
  const value = parseNumber(text);
  const [min, max, whole] = LIMITS[key];
  return text.trim() === '' || Number.isNaN(value) || value < min || value > max || (whole && !Number.isInteger(value));
}

/** Configurare › Vânzări › Rapoarte și comisioane (v7-08): setările V7 §3.8, schemele de comision și schema fiecărui agent. */
export function ReportSettingsTab({ user }: { readonly user: CurrentUser }) {
  const settings = useReportSettings();
  const canSave = user.permissions.includes('Sales.Settings.Manage');
  const canSchemes = user.permissions.includes('Sales.Commission.Manage');
  return (
    <>
      {settings.data === undefined ? loading(settings) : <SettingsForm initial={settings.data} canSave={canSave} />}
      {user.permissions.includes('Sales.Commission.View') && <SchemesCard canManage={canSchemes} />}
    </>
  );
}

function SettingsForm({ initial, canSave }: { readonly initial: ReportSettings; readonly canSave: boolean }) {
  const server = Object.fromEntries(KEYS.map((k) => [k, numberText(initial[k])])) as Record<NumberKey, string>;
  // Cardul ramane pe ecran cand se salveaza sau se deschide o schema de sub el, deci numai plecarea de pe ecran intreaba de el.
  const { draft: texts, isDirty, set, version, saved } = useMergedDraft(server, initial.rowVersion, 'page');
  const { busy, error, run } = useRunner();
  const classesInvalid = parseNumber(texts.classAPct) >= parseNumber(texts.classBPct);
  const invalid = KEYS.some((k) => settingInvalid(k, texts[k])) || classesInvalid;
  const save = () =>
    run(async () => {
      const answer = await analysisApi.saveSettings({
        ...(Object.fromEntries(KEYS.map((k) => [k, LIMITS[k][2] ? parseNumber(texts[k]) : decimalOf(parseNumber(texts[k]))])) as Pick<
          Parameters<typeof analysisApi.saveSettings>[0],
          NumberKey
        >),
        rowVersion: version ?? initial.rowVersion,
      });
      saved(texts, answer.rowVersion);
      return answer;
    }, t('sales.rcfg.saved'));

  return (
    <section className="card" aria-labelledby="rcfg-title">
      <h2 id="rcfg-title">{t('config.tab.salesReports')}</h2>
      {error !== undefined && <ErrorBanner message={error} />}
      {KEYS.map((key) => (
        <label key={key} className="setting-row">
          <span>
            <strong>{t(`sales.rcfg.${key}` as TextKey)}</strong>
            <span className="muted small block">{t(`sales.rcfg.${key}Help` as TextKey)}</span>
          </span>
          <input
            className="cell-input num"
            inputMode="decimal"
            value={texts[key]}
            disabled={!canSave}
            aria-invalid={settingInvalid(key, texts[key])}
            onChange={(e) => set({ [key]: e.target.value })}
          />
        </label>
      ))}
      {classesInvalid && (
        <p className="field-error" role="alert">
          {t('sales.rcfg.classesInvalid')}
        </p>
      )}
      {canSave && (
        <div className="actions">
          <button type="button" className="btn" disabled={busy || !isDirty || invalid} onClick={() => void save()}>
            {t('common.save')}
          </button>
        </div>
      )}
    </section>
  );
}

function SchemesCard({ canManage }: { readonly canManage: boolean }) {
  const schemes = useCommissionSchemes();
  const agents = useSalesAgents();
  const [editing, setEditing] = useState<CommissionScheme | 'new' | undefined>();
  const [assign, setAssign] = useState({ agentId: '', schemeId: '' });
  const { busy, error, run } = useRunner();
  const assignGuard = useDraftGuard(assign, 'page');
  const openScheme = (next: CommissionScheme | 'new') => openRecord(editing === 'new' ? {} : editing, next === 'new' ? {} : next, () => setEditing(next));
  const rows = schemes.data ?? [];
  return (
    <section className="card" aria-labelledby="rcfg-schemes">
      <div className="card-head">
        <h2 id="rcfg-schemes">{t('sales.rcfg.schemes')}</h2>
        {canManage && (
          <button type="button" className="btn ghost" onClick={() => openScheme('new')}>
            {t('sales.rcfg.addScheme')}
          </button>
        )}
      </div>
      {error !== undefined && <ErrorBanner message={error} />}
      {schemes.data === undefined ? (
        loading(schemes)
      ) : rows.length === 0 ? (
        <p className="muted">{t('sales.rcfg.noSchemes')}</p>
      ) : (
        <table className="simple">
          <thead>
            <tr>
              <th scope="col">{t('sales.rcfg.col.scheme')}</th>
              <th scope="col">{t('sales.rcfg.col.basis')}</th>
              <th scope="col" className="num">
                {t('sales.rcfg.col.rate')}
              </th>
              <th scope="col" className="num">
                {t('sales.rcfg.col.bonus')}
              </th>
              <th scope="col" className="num">
                {t('sales.rcfg.col.agents')}
              </th>
              <th scope="col" />
            </tr>
          </thead>
          <tbody>
            {rows.map((s) => (
              <tr key={s.id}>
                <td>
                  {s.code}
                  <div className="muted small">{s.name}</div>
                </td>
                <td>{t(`sales.an.basis.${s.basis}` as TextKey)}</td>
                <td className="num">
                  {s.tiers.length > 0
                    ? s.tiers.map((x) => `${numberText(x.fromAchievementPct)} % → ${numberText(x.ratePct)} %`).join('; ')
                    : s.ratePct == null
                      ? '—'
                      : `${numberText(s.ratePct)} %`}
                </td>
                <td className="num">{s.targetBonusPct == null ? '—' : `${numberText(s.targetBonusPct)} %`}</td>
                <td className="num">{s.agentCount}</td>
                <td>
                  {!s.isActive && <span className="pill off">{t('sales.rcfg.inactive')}</span>}
                  {s.isLocked && <span className="pill info">{t('sales.rcfg.locked')}</span>}
                  {canManage && !s.isLocked && (
                    <button type="button" className="link-button" onClick={() => openScheme(s)}>
                      {t('sales.rcfg.edit')}
                    </button>
                  )}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
      {editing !== undefined && (
        <SchemeEditor
          key={editing === 'new' ? 'new' : `${editing.id}-${editing.rowVersion}`}
          scheme={editing === 'new' ? undefined : editing}
          busy={busy}
          run={run}
          onClose={() => setEditing(undefined)}
        />
      )}
      {canManage && rows.length > 0 && (
        <div className="toolbar">
          <label className="inline-field">
            {t('sales.rcfg.agent')}{' '}
            <select className="cell-input" value={assign.agentId} onChange={(e) => setAssign({ ...assign, agentId: e.target.value })}>
              <option value="">{t('sales.an.pick')}</option>
              {(agents.data ?? []).map((a) => (
                <option key={a.id} value={a.id}>
                  {a.name}
                </option>
              ))}
            </select>
          </label>
          <label className="inline-field">
            {t('sales.rcfg.col.scheme')}{' '}
            <select className="cell-input" value={assign.schemeId} onChange={(e) => setAssign({ ...assign, schemeId: e.target.value })}>
              <option value="">{t('sales.rcfg.noScheme')}</option>
              {rows
                .filter((s) => s.isActive)
                .map((s) => (
                  <option key={s.id} value={s.id}>
                    {s.code} · {s.name}
                  </option>
                ))}
            </select>
          </label>
          <button
            type="button"
            className="btn ghost"
            disabled={busy || assign.agentId === ''}
            onClick={() =>
              void run(
                () => analysisApi.setAgentScheme(Number(assign.agentId), assign.schemeId === '' ? null : Number(assign.schemeId)),
                t('sales.rcfg.assigned'),
                () => {
                  setAssign({ agentId: '', schemeId: '' });
                  assignGuard.markClean();
                },
              )
            }
          >
            {t('sales.rcfg.assign')}
          </button>
        </div>
      )}
      <p className="muted small">{t('sales.rcfg.schemesHelp')}</p>
    </section>
  );
}

function SchemeEditor({
  scheme,
  busy,
  run,
  onClose,
}: {
  readonly scheme: CommissionScheme | undefined;
  readonly busy: boolean;
  readonly run: ReturnType<typeof useRunner>['run'];
  readonly onClose: () => void;
}) {
  const [d, setD] = useState({
    code: scheme?.code ?? '',
    name: scheme?.name ?? '',
    basis: scheme?.basis ?? 2,
    rate: numberText(scheme?.ratePct),
    bonus: numberText(scheme?.targetBonusPct),
    bonusBasis: scheme?.targetBonusBasis ?? 1,
    lateDays: String(scheme?.lateCollectionDays ?? 0),
    validFrom: scheme?.validFrom ?? `${todayIso().slice(0, 4)}-01-01`,
    isActive: scheme?.isActive ?? true,
  });
  const [tiers, setTiers] = useState(() => (scheme?.tiers ?? []).map((x) => ({ from: numberText(x.fromAchievementPct), rate: numberText(x.ratePct) })));
  const [excluded, setExcluded] = useState<readonly number[]>(() => (scheme?.excludedGroups ?? []).map((g) => g.itemGroupId));
  const [groupToAdd, setGroupToAdd] = useState('');
  useDraftGuard([d, tiers, excluded, groupToAdd]);
  const lookups = useItemLookups();
  const groups = lookups.data?.groups ?? [];
  const groupName = (id: number) => groupPath(groups, id) || scheme?.excludedGroups.find((g) => g.itemGroupId === id)?.itemGroupName || `#${id}`;
  const rate = parseNumber(d.rate);
  const bonus = d.bonus.trim() === '' ? null : parseNumber(d.bonus);
  const lateDays = Number(d.lateDays);
  const parsedTiers = tiers.map((x) => ({ fromAchievementPct: parseNumber(x.from), ratePct: parseNumber(x.rate) }));
  const tiersInvalid =
    parsedTiers.some((x) => Number.isNaN(x.fromAchievementPct) || x.fromAchievementPct < 0 || Number.isNaN(x.ratePct) || x.ratePct < 0 || x.ratePct > 100) ||
    new Set(parsedTiers.map((x) => x.fromAchievementPct)).size !== parsedTiers.length;
  const keepsTiers = tiers.length > 0 && d.rate.trim() === '';
  const invalid =
    d.code.trim() === '' ||
    d.name.trim() === '' ||
    d.validFrom === '' ||
    (!keepsTiers && (Number.isNaN(rate) || rate < 0 || rate > 100)) ||
    (bonus !== null && (Number.isNaN(bonus) || bonus < 0 || bonus > 100)) ||
    !Number.isInteger(lateDays) ||
    lateDays < 0 ||
    tiersInvalid;
  const save = () =>
    run(
      () =>
        analysisApi.saveScheme({
          id: scheme?.id ?? null,
          code: d.code.trim(),
          name: d.name.trim(),
          basis: d.basis,
          ratePct: decimalOrNull(keepsTiers ? null : rate),
          targetBonusPct: decimalOrNull(bonus),
          targetBonusBasis: bonus === null ? null : d.bonusBasis,
          lateCollectionDays: lateDays,
          validFrom: d.validFrom,
          validTo: scheme?.validTo ?? null,
          isActive: d.isActive,
          tiers: [...parsedTiers]
            .sort((a, b) => a.fromAchievementPct - b.fromAchievementPct)
            .map((x) => ({ fromAchievementPct: decimalOf(x.fromAchievementPct), ratePct: decimalOf(x.ratePct) })),
          excludedGroupIds: [...excluded],
          rowVersion: scheme?.rowVersion ?? null,
        }),
      t('sales.rcfg.schemeSaved'),
      onClose,
    );

  return (
    <div className="card inset" role="group" aria-label={t(scheme === undefined ? 'sales.rcfg.addScheme' : 'sales.rcfg.edit')}>
      <div className="toolbar">
        <label className="inline-field">
          {t('sales.rcfg.code')} <input className="cell-input" value={d.code} maxLength={20} onChange={(e) => setD({ ...d, code: e.target.value })} />
        </label>
        <label className="inline-field">
          {t('sales.rcfg.name')} <input className="cell-input" value={d.name} maxLength={100} onChange={(e) => setD({ ...d, name: e.target.value })} />
        </label>
        <label className="inline-field">
          {t('sales.rcfg.col.basis')}{' '}
          <select className="cell-input" value={d.basis} onChange={(e) => setD({ ...d, basis: Number(e.target.value) })}>
            {[1, 2, 3].map((b) => (
              <option key={b} value={b}>
                {t(`sales.an.basis.${b}` as TextKey)}
              </option>
            ))}
          </select>
        </label>
      </div>
      <div className="toolbar">
        <label className="inline-field">
          {t('sales.rcfg.col.rate')}{' '}
          <input className="cell-input num" inputMode="decimal" value={d.rate} onChange={(e) => setD({ ...d, rate: e.target.value })} />
        </label>
        <label className="inline-field">
          {t('sales.rcfg.col.bonus')}{' '}
          <input className="cell-input num" inputMode="decimal" value={d.bonus} onChange={(e) => setD({ ...d, bonus: e.target.value })} />
        </label>
        <label className="inline-field">
          {t('sales.rcfg.bonusBasis')}{' '}
          <select className="cell-input" value={d.bonusBasis} disabled={bonus === null} onChange={(e) => setD({ ...d, bonusBasis: Number(e.target.value) })}>
            <option value={1}>{t('sales.an.measure.1')}</option>
            <option value={2}>{t('sales.an.measure.2')}</option>
          </select>
        </label>
        <label className="inline-field">
          {t('sales.rcfg.lateDays')}{' '}
          <input className="cell-input num" inputMode="numeric" value={d.lateDays} onChange={(e) => setD({ ...d, lateDays: e.target.value })} />
        </label>
        <label className="inline-field">
          {t('sales.rcfg.validFrom')}{' '}
          <DateInput value={d.validFrom} onChange={(v) => setD({ ...d, validFrom: v ?? '' })} aria-label={t('sales.rcfg.validFrom')} />
        </label>
        <label className="inline-field">
          <input type="checkbox" checked={d.isActive} onChange={(e) => setD({ ...d, isActive: e.target.checked })} /> {t('sales.rcfg.active')}
        </label>
      </div>
      <fieldset className="plain">
        <legend>{t('sales.rcfg.tiers')}</legend>
        {tiers.length === 0 && <p className="muted small">{t('sales.rcfg.noTiers')}</p>}
        {tiers.map((x, i) => (
          <div key={i} className="toolbar">
            <label className="inline-field">
              {t('sales.rcfg.tierFrom')}{' '}
              <input
                className="cell-input num"
                inputMode="decimal"
                value={x.from}
                onChange={(e) => setTiers(tiers.map((y, j) => (j === i ? { ...y, from: e.target.value } : y)))}
              />
            </label>
            <label className="inline-field">
              {t('sales.rcfg.col.rate')}{' '}
              <input
                className="cell-input num"
                inputMode="decimal"
                value={x.rate}
                onChange={(e) => setTiers(tiers.map((y, j) => (j === i ? { ...y, rate: e.target.value } : y)))}
              />
            </label>
            <button type="button" className="link-button" onClick={() => setTiers(tiers.filter((_, j) => j !== i))}>
              {t('sales.rcfg.remove')}
            </button>
          </div>
        ))}
        <button type="button" className="link-button" onClick={() => setTiers([...tiers, { from: '', rate: '' }])}>
          {t('sales.rcfg.addTier')}
        </button>
        {tiersInvalid && <p className="field-error">{t('sales.rcfg.tiersInvalid')}</p>}
      </fieldset>
      <fieldset className="plain">
        <legend>{t('sales.rcfg.excludedGroups')}</legend>
        <div className="toolbar">
          {excluded.length === 0 ? (
            <span className="muted small">{t('sales.rcfg.noExcluded')}</span>
          ) : (
            excluded.map((id) => (
              <span key={id} className="pill">
                {groupName(id)}{' '}
                <button type="button" className="link-button" aria-label={t('sales.rcfg.remove')} onClick={() => setExcluded(excluded.filter((x) => x !== id))}>
                  ×
                </button>
              </span>
            ))
          )}
        </div>
        <div className="toolbar">
          <select className="cell-input" aria-label={t('sales.rcfg.excludedGroups')} value={groupToAdd} onChange={(e) => setGroupToAdd(e.target.value)}>
            <option value="">{t('sales.an.pick')}</option>
            {groups
              .filter((g) => !excluded.includes(g.id))
              .map((g) => (
                <option key={g.id} value={g.id}>
                  {groupPath(groups, g.id)}
                </option>
              ))}
          </select>
          <button
            type="button"
            className="btn ghost"
            disabled={groupToAdd === ''}
            onClick={() => {
              setExcluded([...excluded, Number(groupToAdd)]);
              setGroupToAdd('');
            }}
          >
            {t('sales.rcfg.addExcluded')}
          </button>
        </div>
        {groupToAdd !== '' && <p className="muted small">{t('common.addChosenFirst')}</p>}
      </fieldset>
      <div className="actions">
        <button type="button" className="btn" disabled={busy || invalid || groupToAdd !== ''} onClick={() => void save()}>
          {t('common.save')}
        </button>
        <button type="button" className="btn ghost" onClick={onClose}>
          {t('sales.rcfg.cancel')}
        </button>
      </div>
    </div>
  );
}
