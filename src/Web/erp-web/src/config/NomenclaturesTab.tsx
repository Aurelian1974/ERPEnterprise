import { useMemo, useState } from 'react';
import { Lock, X } from 'lucide-react';
import { Link, useSearchParams } from 'react-router';
import { useFieldArray, useForm, useWatch, type Resolver } from 'react-hook-form';
import { zodResolver } from '@hookform/resolvers/zod';
import { useQueryClient } from '@tanstack/react-query';
import { z } from 'zod';
import { api } from '../api/client';
import { ApiError, unwrap } from '../api/problem';
import { todayIso } from '../format/date';
import { LoadError } from '../components/LoadError';
import { ErrorBanner, NumberField, SelectField, SwitchField, TextField, type Option } from '../components/Field';
import { useNotifier } from '../components/Notifier';
import { openRecord } from '../components/openRecord';
import { useUnsavedChanges } from '../components/UnsavedChanges';
import { useExclusive } from '../components/useExclusive';
import { useMergedDraft } from '../components/useMergedDraft';
import { useAnnouncedAction } from '../components/useServerAction';
import { applyServerErrors, code as codeRule, required } from '../components/forms';
import { t } from '../i18n';
import { groupPath, itemKeys, toRo, useItemLookups, type ItemGroup, type ItemLookups, type UnitOfMeasure, type UomSet, type VatRate } from '../items/itemApi';
import { usePartnerLookups } from '../partners/partnerApi';
import { isoToRo, roToIso } from '../partners/partnerModel';
import { DateInput } from '../components/DateInput';
import { useFormReset } from '../components/useFormReset';
import { ambiguousNumberMessage, decimalForApi, isQuantity, typedDecimal, typedNumber, typedNumberError } from '../format/typedNumber';

type List = 'vat' | 'units' | 'sets' | 'groups';

/**
 * Configurare › Nomenclatoare (macheta 07): cotele TVA si unitatile de masura editate direct in tabel, seturile de UM si grupele
 * de articole cu fisa lor. Tarile si judetele vin cu kitul; grupele de parteneri au tab-ul lor.
 */
export function NomenclaturesTab() {
  const lookups = useItemLookups();
  const partnerLookups = usePartnerLookups();
  const [params, setParams] = useSearchParams();
  const list = (params.get('lista') as List | null) ?? 'vat';
  const data = lookups.data;
  const reread = async () => {
    const answer = await lookups.refetch();
    return answer.isError ? undefined : answer.data;
  };
  const counts: Record<List, number> = {
    vat: data?.vatRates.filter((v) => v.validTo == null).length ?? 0,
    units: data?.units.length ?? 0,
    sets: data?.uomSets.length ?? 0,
    groups: data?.groups.length ?? 0,
  };
  const entry = (key: List, label: string) => (
    <button
      type="button"
      className={list === key ? 'nom-entry on' : 'nom-entry'}
      aria-current={list === key ? 'page' : undefined}
      onClick={() => {
        // Lista deja deschisa nu se redeschide: altfel garda ar intreba de un formular care ramane pe ecran.
        if (key !== list) {
          setParams({ lista: key });
        }
      }}
    >
      <span>{label}</span>
      <span className="muted small">{counts[key]}</span>
    </button>
  );

  return (
    <div className="nom-layout">
      <nav className="card nom-nav" aria-label={t('config.tab.nomenclatures')}>
        <div className="family-name">{t('nom.section.fiscal')}</div>
        {entry('vat', t('nom.vatRates'))}
        {entry('units', t('nom.units'))}
        <div className="family-name">{t('nom.section.classifications')}</div>
        {entry('sets', t('nom.uomSets'))}
        {entry('groups', t('nom.itemGroups'))}
        <Link className="nom-entry" to="/admin/config/grupe-parteneri">
          <span>{t('nom.partnerGroups')}</span>
          <span className="muted small">{partnerLookups.data?.groups.length ?? ''}</span>
        </Link>
        <p className="muted small nom-foot">{t('nom.footer')}</p>
      </nav>
      <section className="card nom-body">
        {data === undefined ? (
          lookups.isError ? (
            <LoadError message={lookups.error.message} onRetry={() => void lookups.refetch()} />
          ) : (
            <p className="muted" role="status">
              {t('app.loading')}
            </p>
          )
        ) : list === 'vat' ? (
          <VatRatesEditor rates={data.vatRates} onReread={async () => (await reread())?.vatRates} />
        ) : list === 'units' ? (
          <UnitsEditor units={data.units} onReread={async () => (await reread())?.units} />
        ) : list === 'sets' ? (
          <UomSetsEditor lookups={data} />
        ) : (
          <ItemGroupsEditor groups={data.groups} />
        )}
      </section>
    </div>
  );
}

/**
 * Erorile pe randuri ale salvarii in tabel („rows[2].percent”) ca mesaje „Randul N: …”. Serverul numara doar randurile trimise (cele
 * modificate); `rowNumber` le traduce in numarul randului din tabel.
 */
function rowErrors(error: unknown, rowNumber: (sentIndex: number) => number): string {
  if (!(error instanceof ApiError)) {
    return error instanceof Error ? error.message : t('app.loadError');
  }
  const messages = Object.entries(error.fieldErrors).map(([field, list]) => {
    const match = /^rows\[(\d+)\]/.exec(field);
    return match === null ? list.join(' ') : t('nom.invalidRow', { row: rowNumber(Number(match[1])), message: list.join(' ') });
  });
  return messages.length === 0 ? error.message : messages.join(' · ');
}

/** Numarul din tabel al randului trimis pe pozitia `i`. */
const sentRow =
  <R,>(rows: readonly R[], changed: readonly R[]) =>
  (i: number) => {
    const row = changed[i];
    return row === undefined ? i + 1 : rows.indexOf(row) + 1;
  };

interface TableRow {
  readonly key: string;
  readonly id: number | null;
  readonly rowVersion: string | null;
}

const sameRow = (a: TableRow | undefined, b: TableRow | undefined) => JSON.stringify(a) === JSON.stringify(b);

const byRowKey = <R extends TableRow>(rows: readonly R[]): Readonly<Record<string, R>> => Object.fromEntries(rows.map((r) => [r.key, r]));

/** Randurile trimise si tabelul citit de la care au plecat. */
interface SentRows<R> {
  readonly rows: readonly R[];
  readonly read: readonly R[];
}

/**
 * Randurile unui nomenclator editat in tabel si salvat impreuna, care ramane pe ecran dupa salvare (UI-18). La recitire randurile
 * neatinse iau datele noi, iar cele scrise raman cu versiunea lor: daca le-a schimbat altcineva intre timp, serverul refuza salvarea.
 *
 * Serverul nu intoarce versiunile noi, numai recitirea. Pana la ea, un rand nou tocmai salvat (`isCreated`) nu are id si nu se mai poate
 * scrie in el, ca sa nu fie adaugat a doua oara. Cat timp recitirea a esuat, salvarea urmatoare reciteste intai (`toSend`); un rand
 * salvat, scris din nou intre timp, ia versiunea propriei salvari cand datele citite sunt cele trimise (`sameValues`).
 */
function useTableRows<R extends TableRow>(original: readonly R[], sameValues: (sent: R, read: R) => boolean) {
  const server = useMemo<Readonly<Record<string, R | undefined>>>(() => byRowKey(original), [original]);
  const { draft, set, saved, reset } = useMergedDraft(server);
  const [sent, setSent] = useState<Readonly<Record<string, R>>>({});
  const startOf = (key: string): R | undefined => {
    const own = sent[key];
    const read = server[key];
    return own !== undefined && (read === undefined || read.rowVersion === own.rowVersion) ? own : read;
  };
  // Ordinea citita, apoi randurile adaugate aici.
  const rows = [...new Set([...Object.keys(server), ...Object.keys(draft)])].map((key) => draft[key]).filter((r) => r !== undefined);
  const changed = rows.filter((r) => !sameRow(r, startOf(r.key)));
  const isUnread = rows.some((r) => {
    const own = sent[r.key];
    const read = server[r.key];
    return own !== undefined && (read === undefined || read.rowVersion === own.rowVersion);
  });
  return {
    rows,
    changed,
    isCreated: (row: R) => row.id === null && sent[row.key] !== undefined,
    /** Randurile modificate, cu versiunea cu care pleaca. */
    toSend: async (onReread: () => Promise<readonly R[] | undefined>, clean: (row: R) => R): Promise<SentRows<R>> => {
      const read = isUnread ? await onReread() : original;
      if (read === undefined) {
        throw new Error(t('app.reloadError'));
      }
      const byKey = new Map(read.map((r) => [r.key, r]));
      const sentRows = changed.map((row) => {
        const own = sent[row.key];
        const now = byKey.get(row.key);
        const isOwn = own !== undefined && now !== undefined && row.rowVersion === own.rowVersion && sameValues(own, now);
        return clean(isOwn ? { ...row, rowVersion: now.rowVersion } : row);
      });
      return { rows: sentRows, read };
    },
    put: (row: R) => set({ [row.key]: row }),
    /** Randurile trimise, asa cum au plecat: devin punctul de pornire al modificarilor urmatoare. */
    markSaved: ({ rows: rowsSent, read }: SentRows<R>) => {
      const patch = byRowKey(rowsSent);
      set(patch);
      // Tabelul citit, nu cel de la apasare: cand salvarea a recitit intai, randul nou are deja cheia lui de pe server.
      saved({ ...byRowKey(read), ...patch });
      setSent((current) => ({ ...current, ...patch }));
    },
    discard: () => void reset(),
  };
}

const today = () => todayIso();

interface VatRow {
  readonly key: string;
  readonly id: number | null;
  readonly code: string;
  readonly name: string;
  readonly percent: string;
  readonly category: string;
  readonly validFrom: string;
  readonly validTo: string;
  readonly usageCount: number;
  readonly rowVersion: string | null;
}

// Datele in tabel sunt zz.ll.aaaa (UI-04), prin DateInput, nu campuri native de data, care urmeaza limba browserului.
const toVatRow = (v: VatRate): VatRow => ({
  key: `v${v.id}`,
  id: v.id,
  code: v.code,
  name: v.name,
  percent: toRo(v.percent) ?? '',
  category: v.category,
  validFrom: isoToRo(v.validFrom),
  validTo: v.validTo == null ? '' : isoToRo(v.validTo),
  usageCount: v.usageCount,
  rowVersion: v.rowVersion,
});

const categories = ['S', 'Z', 'E', 'AE', 'K', 'G', 'O'];

/** Aceeasi cota: procentul se compara ca numar („9” scris, „9,00” intors de server). */
const sameVatRate = (a: VatRow, b: VatRow) =>
  typedNumber(a.percent) === typedNumber(b.percent) &&
  a.code === b.code &&
  a.name === b.name &&
  a.category === b.category &&
  a.validFrom === b.validFrom &&
  a.validTo === b.validTo;

/** Cotele TVA editate in tabel (P6): o cota folosita nu se modifica, doar primeste „valabil pana la”. */
function VatRatesEditor({
  rates,
  onReread,
}: {
  readonly rates: readonly VatRate[];
  /** Cotele citite din nou; lipsesc cand citirea esueaza. */
  readonly onReread: () => Promise<readonly VatRate[] | undefined>;
}) {
  const original = useMemo(() => rates.map(toVatRow), [rates]);
  const { rows, changed, isCreated, toSend, put, markSaved, discard } = useTableRows(original, sameVatRate);
  const { busy, error, run } = useAnnouncedAction(itemKeys.lookups);
  const [filter, setFilter] = useState<'current' | 'historic' | 'all'>('all');
  const [search, setSearch] = useState('');
  const now = today();
  const iso = (value: string) => roToIso(value) ?? value;
  const state = (r: VatRow) => (r.validTo !== '' && iso(r.validTo) < now ? 'closed' : iso(r.validFrom) > now ? 'future' : 'active');
  const visible = rows.filter(
    (r) =>
      (filter === 'all' || r.id === null || (filter === 'current' ? state(r) !== 'closed' : state(r) === 'closed')) &&
      (search.trim() === '' || `${r.code} ${r.name}`.toLocaleLowerCase('ro-RO').includes(search.trim().toLocaleLowerCase('ro-RO'))),
  );

  const save = () =>
    run(
      async () => {
        const badDate = changed.find((r) => roToIso(r.validFrom) === undefined || (r.validTo !== '' && roToIso(r.validTo) === undefined));
        if (badDate !== undefined) {
          throw new Error(t('nom.invalidRow', { row: rows.indexOf(badDate) + 1, message: t('validation.date') }));
        }
        const badPercent = changed.find((r) => typedDecimal(r.percent) === undefined);
        if (badPercent !== undefined) {
          const message = ambiguousNumberMessage(badPercent.percent) ?? t('validation.number');
          throw new Error(t('nom.invalidRow', { row: rows.indexOf(badPercent) + 1, message }));
        }
        const sent = await toSend(
          async () => (await onReread())?.map(toVatRow),
          (r) => ({ ...r, code: r.code.trim(), name: r.name.trim(), percent: r.percent.trim() }),
        );
        try {
          unwrap(
            await api.PUT('/api/core/vat-rates', {
              body: {
                rows: sent.rows.map((r) => ({
                  id: r.id,
                  code: r.code,
                  name: r.name,
                  percent: decimalForApi(r.percent),
                  category: r.category,
                  validFrom: roToIso(r.validFrom) ?? '',
                  validTo: r.validTo === '' ? null : (roToIso(r.validTo) ?? null),
                  rowVersion: r.rowVersion,
                })),
              },
            }),
          );
        } catch (e) {
          throw new Error(rowErrors(e, sentRow(rows, changed)), { cause: e });
        }
        return sent;
      },
      'common.saved',
      markSaved,
    );

  return (
    <div className="nom-editor">
      <div className="card-head">
        <h2>
          {t('nom.vatRates')} <span className="muted small">{t('nom.inlineHint')}</span>
        </h2>
        <div className="chips-row">
          <input
            className="search"
            type="search"
            placeholder={t('nom.search')}
            aria-label={t('nom.search')}
            value={search}
            onChange={(e) => setSearch(e.target.value)}
          />
          <button
            type="button"
            className={filter === 'current' ? 'chip on' : 'chip'}
            aria-pressed={filter === 'current'}
            onClick={() => setFilter(filter === 'current' ? 'all' : 'current')}
          >
            {t('nom.current')}
          </button>
          <button
            type="button"
            className={filter === 'historic' ? 'chip on' : 'chip'}
            aria-pressed={filter === 'historic'}
            onClick={() => setFilter(filter === 'historic' ? 'all' : 'historic')}
          >
            {t('nom.historic')}
          </button>
        </div>
      </div>
      <p className="banner warn small">{t('nom.vat.hint')}</p>
      <ErrorBanner message={error} />
      <table className="simple inline-table">
        <thead>
          <tr>
            <th scope="col">{t('nom.vat.code')}</th>
            <th scope="col">{t('nom.vat.name')}</th>
            <th scope="col" className="num">
              {t('nom.vat.percent')}
            </th>
            <th scope="col">{t('nom.vat.category')}</th>
            <th scope="col">{t('nom.vat.validFrom')}</th>
            <th scope="col">{t('nom.vat.validTo')}</th>
            <th scope="col">{t('nom.vat.state')}</th>
          </tr>
        </thead>
        <tbody>
          {visible.map((r) => {
            const created = isCreated(r);
            const locked = r.usageCount > 0;
            const isNew = r.id === null;
            const dirty = !isNew && changed.includes(r);
            return (
              <tr key={r.key} className={changed.includes(r) ? 'pending' : undefined}>
                <td>
                  <input
                    className="cell-input mono"
                    aria-label={`${t('nom.vat.code')} ${r.code}`}
                    value={r.code}
                    disabled={locked || created}
                    onChange={(e) => put({ ...r, code: e.target.value.toUpperCase() })}
                  />
                </td>
                <td>
                  <input
                    className="cell-input"
                    aria-label={`${t('nom.vat.name')} ${r.code}`}
                    value={r.name}
                    disabled={created}
                    onChange={(e) => put({ ...r, name: e.target.value })}
                  />
                </td>
                <td>
                  <input
                    className="cell-input num"
                    aria-label={`${t('nom.vat.percent')} ${r.code}`}
                    value={r.percent}
                    disabled={locked || created}
                    onChange={(e) => put({ ...r, percent: e.target.value })}
                  />
                </td>
                <td>
                  <select
                    className="cell-input"
                    aria-label={`${t('nom.vat.category')} ${r.code}`}
                    value={r.category}
                    disabled={locked || created}
                    onChange={(e) => put({ ...r, category: e.target.value })}
                  >
                    <option value="">{t('common.select')}</option>
                    {categories.map((c) => (
                      <option key={c} value={c}>
                        {c}
                      </option>
                    ))}
                  </select>
                </td>
                <td className="date">
                  <DateInput
                    format="ro"
                    required
                    aria-label={`${t('nom.vat.validFrom')} ${r.code}`}
                    value={r.validFrom}
                    disabled={locked || created}
                    onChange={(v) => put({ ...r, validFrom: v })}
                  />
                </td>
                <td className="date">
                  <DateInput
                    format="ro"
                    aria-label={`${t('nom.vat.validTo')} ${r.code}`}
                    value={r.validTo}
                    disabled={created}
                    onChange={(v) => put({ ...r, validTo: v })}
                  />
                </td>
                <td className="nowrap">
                  {isNew ? (
                    <span className="pill warn">{t('nom.newRow')}</span>
                  ) : dirty ? (
                    <span className="pill warn">{t('nom.changedRow')}</span>
                  ) : (
                    <span className={state(r) === 'closed' ? 'pill off' : 'pill ok'}>
                      {t(state(r) === 'closed' ? 'nom.vat.closed' : state(r) === 'future' ? 'nom.vat.future' : 'nom.vat.active')}
                    </span>
                  )}
                  {locked && (
                    <span className="muted small">
                      {' '}
                      <Lock size={13} aria-hidden="true" /> {t('nom.used')}
                    </span>
                  )}
                </td>
              </tr>
            );
          })}
        </tbody>
      </table>
      <div className="form-footer">
        <span className="muted">{t('nom.rowsInfo', { count: rows.length, changed: changed.length })}</span>
        <div className="actions">
          <button
            type="button"
            className="btn ghost"
            onClick={() =>
              put({
                key: `n${Date.now()}`,
                id: null,
                code: '',
                name: '',
                percent: '',
                category: '',
                validFrom: isoToRo(now),
                validTo: '',
                usageCount: 0,
                rowVersion: null,
              })
            }
          >
            {t('nom.addRow')}
          </button>
          <button type="button" className="btn ghost" disabled={changed.length === 0} onClick={discard}>
            {t('nom.discard')}
          </button>
          <button type="button" className="btn primary" disabled={changed.length === 0 || busy} onClick={() => void save()}>
            {t('nom.saveChanges', { count: changed.length })}
          </button>
        </div>
      </div>
    </div>
  );
}

interface UnitRow {
  readonly key: string;
  readonly id: number | null;
  readonly code: string;
  readonly name: string;
  readonly uneceCode: string;
  readonly isActive: boolean;
  readonly usageCount: number;
  readonly rowVersion: string | null;
}

const toUnitRow = (u: UnitOfMeasure): UnitRow => ({
  key: `u${u.id}`,
  id: u.id,
  code: u.code,
  name: u.name,
  uneceCode: u.uneceCode,
  isActive: u.isActive,
  usageCount: u.usageCount,
  rowVersion: u.rowVersion,
});

const sameUnit = (a: UnitRow, b: UnitRow) => a.code === b.code && a.name === b.name && a.uneceCode === b.uneceCode && a.isActive === b.isActive;

/** Unitatile de masura editate in tabel; codul UN/ECE e obligatoriu (e-Factura), iar o UM folosita nu-si schimba codurile. */
function UnitsEditor({
  units,
  onReread,
}: {
  readonly units: readonly UnitOfMeasure[];
  /** Unitatile citite din nou; lipsesc cand citirea esueaza. */
  readonly onReread: () => Promise<readonly UnitOfMeasure[] | undefined>;
}) {
  const original = useMemo(() => units.map(toUnitRow), [units]);
  const { rows, changed, isCreated, toSend, put, markSaved, discard } = useTableRows(original, sameUnit);
  const { busy, error, run } = useAnnouncedAction(itemKeys.lookups);
  const [search, setSearch] = useState('');
  const visible = rows.filter(
    (r) =>
      r.id === null ||
      search.trim() === '' ||
      `${r.code} ${r.name} ${r.uneceCode}`.toLocaleLowerCase('ro-RO').includes(search.trim().toLocaleLowerCase('ro-RO')),
  );

  const save = () =>
    run(
      async () => {
        const sent = await toSend(
          async () => (await onReread())?.map(toUnitRow),
          (r) => ({ ...r, code: r.code.trim(), name: r.name.trim(), uneceCode: r.uneceCode.trim() }),
        );
        try {
          unwrap(
            await api.PUT('/api/core/units-of-measure', {
              body: {
                rows: sent.rows.map((r) => ({
                  id: r.id,
                  code: r.code,
                  name: r.name,
                  uneceCode: r.uneceCode,
                  isActive: r.isActive,
                  rowVersion: r.rowVersion,
                })),
              },
            }),
          );
        } catch (e) {
          throw new Error(rowErrors(e, sentRow(rows, changed)), { cause: e });
        }
        return sent;
      },
      'common.saved',
      markSaved,
    );

  return (
    <div className="nom-editor">
      <div className="card-head">
        <h2>
          {t('nom.units')} <span className="muted small">{t('nom.inlineHint')}</span>
        </h2>
        <input
          className="search"
          type="search"
          placeholder={t('nom.search')}
          aria-label={t('nom.search')}
          value={search}
          onChange={(e) => setSearch(e.target.value)}
        />
      </div>
      <p className="banner info small">{t('nom.unit.hint')}</p>
      <ErrorBanner message={error} />
      <table className="simple inline-table">
        <thead>
          <tr>
            <th scope="col">{t('nom.unit.code')}</th>
            <th scope="col">{t('nom.unit.name')}</th>
            <th scope="col">{t('nom.unit.unece')}</th>
            <th scope="col">{t('common.active')}</th>
            <th scope="col">
              <span className="sr-only">{t('nom.vat.state')}</span>
            </th>
          </tr>
        </thead>
        <tbody>
          {visible.map((r) => {
            const created = isCreated(r);
            const locked = r.usageCount > 0;
            return (
              <tr key={r.key} className={changed.includes(r) ? 'pending' : undefined}>
                <td>
                  <input
                    className="cell-input mono"
                    aria-label={`${t('nom.unit.code')} ${r.code}`}
                    value={r.code}
                    disabled={locked || created}
                    onChange={(e) => put({ ...r, code: e.target.value })}
                  />
                </td>
                <td>
                  <input
                    className="cell-input"
                    aria-label={`${t('nom.unit.name')} ${r.code}`}
                    value={r.name}
                    disabled={created}
                    onChange={(e) => put({ ...r, name: e.target.value })}
                  />
                </td>
                <td>
                  <input
                    className="cell-input mono"
                    aria-label={`${t('nom.unit.unece')} ${r.code}`}
                    value={r.uneceCode}
                    disabled={locked || created}
                    maxLength={3}
                    onChange={(e) => put({ ...r, uneceCode: e.target.value.toUpperCase() })}
                  />
                </td>
                <td>
                  <input
                    type="checkbox"
                    aria-label={`${t('common.active')} ${r.code}`}
                    checked={r.isActive}
                    disabled={created}
                    onChange={(e) => put({ ...r, isActive: e.target.checked })}
                  />
                </td>
                <td className="nowrap">
                  {locked && (
                    <span className="muted small">
                      <Lock size={13} aria-hidden="true" /> {t('nom.usedM')}
                    </span>
                  )}
                </td>
              </tr>
            );
          })}
        </tbody>
      </table>
      <div className="form-footer">
        <span className="muted">{t('nom.rowsInfo', { count: rows.length, changed: changed.length })}</span>
        <div className="actions">
          <button
            type="button"
            className="btn ghost"
            onClick={() =>
              put({
                key: `n${Date.now()}`,
                id: null,
                code: '',
                name: '',
                uneceCode: '',
                isActive: true,
                usageCount: 0,
                rowVersion: null,
              })
            }
          >
            {t('nom.addRow')}
          </button>
          <button type="button" className="btn ghost" disabled={changed.length === 0} onClick={discard}>
            {t('nom.discard')}
          </button>
          <button type="button" className="btn primary" disabled={changed.length === 0 || busy} onClick={() => void save()}>
            {t('nom.saveChanges', { count: changed.length })}
          </button>
        </div>
      </div>
    </div>
  );
}

const setSchema = z
  .object({
    code: required.regex(/^[A-Za-z0-9][A-Za-z0-9._-]{0,19}$/, t('validation.code')),
    name: required.max(100, t('validation.maxLength', { max: 100 })),
    isActive: z.boolean(),
    lines: z
      .array(
        z.object({
          uomId: z.number().int().min(1, t('common.required')),
          factorToBase: z
            .string()
            .trim()
            .refine(isQuantity, { error: typedNumberError(t('validation.number')) }),
          isBase: z.boolean(),
          isDefaultSales: z.boolean(),
          isDefaultPurchase: z.boolean(),
          isDefaultPos: z.boolean(),
        }),
      )
      .min(1),
  })
  .superRefine((v, ctx) => {
    if (v.lines.filter((l) => l.isBase).length !== 1) {
      ctx.addIssue({ code: 'custom', path: ['lines'], message: t('nom.set.oneBase') });
    }
    v.lines.forEach((l, i) => {
      const factor = typedNumber(l.factorToBase);
      if (l.isBase && factor !== 1) {
        ctx.addIssue({ code: 'custom', path: ['lines', i, 'factorToBase'], message: t('nom.invalidRow', { row: i + 1, message: t('nom.set.baseFactor') }) });
      } else if (!l.isBase && isQuantity(l.factorToBase) && !(factor > 0)) {
        ctx.addIssue({
          code: 'custom',
          path: ['lines', i, 'factorToBase'],
          message: t('nom.invalidRow', { row: i + 1, message: t('nom.set.positiveFactor') }),
        });
      }
    });
  });
type SetValues = z.infer<typeof setSchema>;

/** Seturile de UM: lista si fisa cu liniile (o singura UM de baza cu factor 1, cel mult o implicita pe circuit). */
function UomSetsEditor({ lookups }: { readonly lookups: ItemLookups }) {
  const [selected, setSelected] = useState<UomSet | 'new' | undefined>();
  const open = (next: UomSet | 'new') => openRecord(selected === 'new' ? {} : selected, next === 'new' ? {} : next, () => setSelected(next));
  const units = useMemo(() => new Map(lookups.units.map((u) => [u.id, u])), [lookups.units]);
  return (
    <div className="nom-split">
      <div>
        <div className="card-head">
          <h2>{t('nom.uomSets')}</h2>
          <button type="button" className="btn primary" onClick={() => open('new')}>
            {t('nom.set.new')}
          </button>
        </div>
        <p className="muted small">{t('nom.set.hint')}</p>
        <table className="simple properties-table">
          <thead>
            <tr>
              <th scope="col">{t('field.code')}</th>
              <th scope="col">{t('field.name')}</th>
              <th scope="col">{t('nom.set.lines')}</th>
              <th scope="col" className="num">
                {t('nom.set.items')}
              </th>
            </tr>
          </thead>
          <tbody>
            {lookups.uomSets.map((s) => (
              <tr
                key={s.id}
                className={[selected !== 'new' && selected?.id === s.id ? 'current' : '', s.isActive ? '' : 'inactive'].join(' ').trim()}
                onClick={() => open(s)}
              >
                <td className="mono">
                  <button
                    type="button"
                    className="row-link"
                    onClick={(e) => {
                      e.stopPropagation();
                      open(s);
                    }}
                  >
                    {s.code}
                  </button>
                </td>
                <td>{s.name}</td>
                <td className="small">
                  {s.lines.map((l) => `${units.get(l.uomId)?.code ?? ''}${l.isBase ? '' : ` ×${toRo(l.factorToBase) ?? ''}`}`).join(' · ')}
                </td>
                <td className="num">{s.usageCount}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
      <div>
        {selected === undefined ? (
          <p className="muted empty-detail">{t('org.selectNode')}</p>
        ) : (
          <UomSetForm
            key={selected === 'new' ? 'new' : `${selected.id}-${selected.rowVersion}`}
            set={selected === 'new' ? undefined : selected}
            units={lookups.units}
            onDone={() => setSelected(undefined)}
          />
        )}
      </div>
    </div>
  );
}

const flagLabel = { isBase: 'nom.set.base', isDefaultSales: 'item.uom.sales', isDefaultPurchase: 'item.uom.purchase', isDefaultPos: 'item.uom.pos' } as const;

function UomSetForm({ set, units, onDone }: { readonly set: UomSet | undefined; readonly units: readonly UnitOfMeasure[]; readonly onDone: () => void }) {
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const sending = useExclusive();
  const [error, setError] = useState<string | undefined>();
  const defaults: SetValues =
    set === undefined
      ? {
          code: '',
          name: '',
          isActive: true,
          lines: [{ uomId: 0, factorToBase: '1', isBase: true, isDefaultSales: true, isDefaultPurchase: true, isDefaultPos: true }],
        }
      : { code: set.code, name: set.name, isActive: set.isActive, lines: set.lines.map((l) => ({ ...l, factorToBase: toRo(l.factorToBase) ?? '' })) };
  const form = useForm<SetValues>({ resolver: zodResolver(setSchema) as Resolver<SetValues>, defaultValues: defaults });
  const lines = useFieldArray({ control: form.control, name: 'lines' });
  const watchedLines = useWatch({ control: form.control, name: 'lines' });
  const guard = useUnsavedChanges(form.formState.isDirty);
  const unitOptions = units
    .filter((u) => u.isActive || set?.lines.some((l) => l.uomId === u.id))
    .map((u) => ({ value: u.id, text: `${u.code} · ${u.name} (${u.uneceCode})` }));

  // Bifele „baza” si cele implicite sunt exclusive pe set: alegerea uneia o scoate pe cea veche.
  const exclusive = (index: number, flag: 'isBase' | 'isDefaultSales' | 'isDefaultPurchase' | 'isDefaultPos', checked: boolean) => {
    if (checked) {
      form.getValues('lines').forEach((_, i) => {
        if (i !== index) {
          form.setValue(`lines.${i}.${flag}`, false, { shouldDirty: true });
        }
      });
      if (flag === 'isBase') {
        form.setValue(`lines.${index}.factorToBase`, '1', { shouldDirty: true });
      }
    }
    form.setValue(`lines.${index}.${flag}`, checked, { shouldDirty: true });
  };

  const submit = form.handleSubmit(
    sending(async (values) => {
      setError(undefined);
      const body = {
        ...values,
        id: set?.id ?? null,
        rowVersion: set?.rowVersion ?? null,
        lines: values.lines.map((l) => ({ ...l, factorToBase: decimalForApi(l.factorToBase) })),
      };
      try {
        if (set === undefined) {
          unwrap(await api.POST('/api/core/uom-sets', { body }));
        } else {
          unwrap(await api.PUT('/api/core/uom-sets/{id}', { params: { path: { id: set.id } }, body }));
        }
        form.reset(form.getValues());
        guard.markClean();
        await queryClient.invalidateQueries({ queryKey: itemKeys.all });
        notify(t('common.saved'));
        onDone();
      } catch (e) {
        const message = applyServerErrors(e, form.setError, ['code', 'name', 'isActive']);
        setError(message);
        notify(message ?? t('common.notSaved'), 'error');
      }
    }),
    () => notify(t('common.notSaved'), 'error'),
  );

  return (
    <form className="node-form" noValidate onSubmit={(e) => void submit(e)}>
      <h2 className="form-title">{set === undefined ? t('nom.set.newTitle') : set.name}</h2>
      <ErrorBanner
        message={
          error ??
          form.formState.errors.lines?.message ??
          (Array.isArray(form.formState.errors.lines)
            ? (form.formState.errors.lines as readonly ({ factorToBase?: { message?: string } } | undefined)[]).find(
                (l) => l?.factorToBase?.message !== undefined,
              )?.factorToBase?.message
            : undefined)
        }
      />
      <div className="form-body">
        <div className="grid g2">
          <TextField control={form.control} name="code" label={t('field.code')} upper />
          <TextField control={form.control} name="name" label={t('field.name')} />
        </div>
        <h3 className="section">{t('nom.set.lines')}</h3>
        <table className="simple options-table">
          <thead>
            <tr>
              <th scope="col">{t('item.uom.col.uom')}</th>
              <th scope="col">{t('nom.set.factor')}</th>
              <th scope="col">{t('nom.set.base')}</th>
              <th scope="col">{t('item.uom.sales')}</th>
              <th scope="col">{t('item.uom.purchase')}</th>
              <th scope="col">{t('item.uom.pos')}</th>
              <th scope="col">
                <span className="sr-only">{t('item.uom.remove')}</span>
              </th>
            </tr>
          </thead>
          <tbody>
            {lines.fields.map((field, index) => (
              <tr key={field.id}>
                <td>
                  <select
                    className="cell-input"
                    aria-label={`${t('item.uom.col.uom')} ${index + 1}`}
                    {...form.register(`lines.${index}.uomId`, { valueAsNumber: true })}
                  >
                    <option value={0}>{t('common.select')}</option>
                    {unitOptions.map((o) => (
                      <option key={o.value} value={o.value}>
                        {o.text}
                      </option>
                    ))}
                  </select>
                </td>
                <td>
                  <input
                    className="cell-input num"
                    aria-label={`${t('nom.set.factor')} ${index + 1}`}
                    aria-invalid={form.formState.errors.lines?.[index]?.factorToBase !== undefined}
                    {...form.register(`lines.${index}.factorToBase`)}
                  />
                </td>
                {(['isBase', 'isDefaultSales', 'isDefaultPurchase', 'isDefaultPos'] as const).map((flag) => (
                  <td key={flag}>
                    <input
                      type="checkbox"
                      aria-label={`${t(flagLabel[flag])} ${index + 1}`}
                      checked={watchedLines[index]?.[flag] === true}
                      onChange={(e) => exclusive(index, flag, e.target.checked)}
                    />
                  </td>
                ))}
                <td>
                  <button type="button" className="icon-link" aria-label={`${t('item.uom.remove')} ${index + 1}`} onClick={() => lines.remove(index)}>
                    <X size={14} aria-hidden="true" />
                  </button>
                </td>
              </tr>
            ))}
          </tbody>
        </table>
        <div>
          <button
            type="button"
            className="btn ghost small"
            onClick={() => lines.append({ uomId: 0, factorToBase: '', isBase: false, isDefaultSales: false, isDefaultPurchase: false, isDefaultPos: false })}
          >
            {t('nom.set.addLine')}
          </button>
        </div>
        <SwitchField control={form.control} name="isActive" label={t('field.isActive')} />
        {set !== undefined && set.usageCount > 0 && <p className="banner dashed small">{t('nom.set.usage', { count: set.usageCount })}</p>}
      </div>
      <div className="form-footer">
        <span className="muted" />
        <div className="actions">
          <button type="button" className="btn ghost" onClick={onDone}>
            {t('common.cancel')}
          </button>
          <button type="submit" className="btn primary" disabled={form.formState.isSubmitting}>
            {t('common.save')}
          </button>
        </div>
      </div>
    </form>
  );
}

const groupSchema = z.object({
  code: codeRule,
  name: required.max(100, t('validation.maxLength', { max: 100 })),
  parentId: z.number().nullable(),
  sortOrder: z.number().int().min(0).max(9999),
  isActive: z.boolean(),
});
type GroupValues = z.infer<typeof groupSchema>;

/** Arborele grupelor de articole, aplatizat cu indentare: parintele inaintea copiilor, in ordinea lor. */
export function flattenGroups(groups: readonly ItemGroup[]): { group: ItemGroup; depth: number }[] {
  const children = new Map<number | null, ItemGroup[]>();
  for (const g of groups) {
    const key = g.parentId ?? null;
    children.set(key, [...(children.get(key) ?? []), g]);
  }
  const result: { group: ItemGroup; depth: number }[] = [];
  const visit = (parent: number | null, depth: number) => {
    for (const g of (children.get(parent) ?? []).sort((a, b) => a.sortOrder - b.sortOrder || a.name.localeCompare(b.name, 'ro'))) {
      result.push({ group: g, depth });
      if (depth < 20) {
        visit(g.id, depth + 1);
      }
    }
  };
  visit(null, 0);
  return result;
}

function ItemGroupsEditor({ groups }: { readonly groups: readonly ItemGroup[] }) {
  const [selected, setSelected] = useState<ItemGroup | 'new' | undefined>();
  const open = (next: ItemGroup | 'new') => openRecord(selected === 'new' ? {} : selected, next === 'new' ? {} : next, () => setSelected(next));
  const tree = useMemo(() => flattenGroups(groups), [groups]);
  return (
    <div className="nom-split">
      <div>
        <div className="card-head">
          <h2>{t('nom.itemGroups')}</h2>
          <button type="button" className="btn primary" onClick={() => open('new')}>
            {t('nom.group.new')}
          </button>
        </div>
        <p className="muted small">{t('nom.group.hint')}</p>
        <table className="simple properties-table">
          <thead>
            <tr>
              <th scope="col">{t('field.name')}</th>
              <th scope="col">{t('field.code')}</th>
              <th scope="col" className="num">
                {t('nom.group.items')}
              </th>
            </tr>
          </thead>
          <tbody>
            {tree.map(({ group, depth }) => (
              <tr
                key={group.id}
                className={[selected !== 'new' && selected?.id === group.id ? 'current' : '', group.isActive ? '' : 'inactive'].join(' ').trim()}
                onClick={() => open(group)}
              >
                <td style={{ paddingLeft: `${8 + depth * 18}px` }}>
                  <button
                    type="button"
                    className="row-link"
                    onClick={(e) => {
                      e.stopPropagation();
                      open(group);
                    }}
                  >
                    {depth > 0 ? '› ' : ''}
                    {group.name}
                  </button>
                </td>
                <td className="mono">{group.code}</td>
                <td className="num">{group.usageCount}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
      <div>
        {selected === undefined ? (
          <p className="muted empty-detail">{t('org.selectNode')}</p>
        ) : (
          <ItemGroupForm
            key={selected === 'new' ? 'new' : `${selected.id}-${selected.rowVersion}`}
            group={selected === 'new' ? undefined : selected}
            groups={groups}
            onDone={() => setSelected(undefined)}
          />
        )}
      </div>
    </div>
  );
}

function ItemGroupForm({
  group,
  groups,
  onDone,
}: {
  readonly group: ItemGroup | undefined;
  readonly groups: readonly ItemGroup[];
  readonly onDone: () => void;
}) {
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const exclusive = useExclusive();
  const [error, setError] = useState<string | undefined>();
  const defaults: GroupValues =
    group === undefined
      ? { code: '', name: '', parentId: null, sortOrder: 100, isActive: true }
      : { code: group.code, name: group.name, parentId: group.parentId ?? null, sortOrder: group.sortOrder, isActive: group.isActive };
  const form = useForm<GroupValues>({ resolver: zodResolver(groupSchema) as Resolver<GroupValues>, defaultValues: defaults });
  useFormReset(form, defaults, [group?.id]);
  const guard = useUnsavedChanges(form.formState.isDirty);
  // Parintele nu poate fi grupa insasi sau un descendent al ei (serverul refuza si el).
  const parentOptions = useMemo<Option[]>(() => {
    const descendants = new Set<number>(group === undefined ? [] : [group.id]);
    let added = true;
    while (added) {
      added = false;
      for (const g of groups) {
        if (g.parentId != null && descendants.has(g.parentId) && !descendants.has(g.id)) {
          descendants.add(g.id);
          added = true;
        }
      }
    }
    return groups
      .filter((g) => g.isActive && !descendants.has(g.id))
      .map((g) => ({ value: String(g.id), text: groupPath(groups, g.id) }))
      .sort((a, b) => a.text.localeCompare(b.text, 'ro'));
  }, [groups, group]);

  const submit = form.handleSubmit(
    exclusive(async (values) => {
      setError(undefined);
      const body = { ...values, id: group?.id ?? null, rowVersion: group?.rowVersion ?? null };
      try {
        if (group === undefined) {
          unwrap(await api.POST('/api/core/item-groups', { body }));
        } else {
          unwrap(await api.PUT('/api/core/item-groups/{id}', { params: { path: { id: group.id } }, body }));
        }
        form.reset(form.getValues());
        guard.markClean();
        await queryClient.invalidateQueries({ queryKey: itemKeys.lookups });
        notify(t('common.saved'));
        onDone();
      } catch (e) {
        const message = applyServerErrors(e, form.setError, Object.keys(defaults));
        setError(message);
        notify(message ?? t('common.notSaved'), 'error');
      }
    }),
    () => notify(t('common.notSaved'), 'error'),
  );

  return (
    <form className="node-form" noValidate onSubmit={(e) => void submit(e)}>
      <h2 className="form-title">{group === undefined ? t('nom.group.newTitle') : group.name}</h2>
      <ErrorBanner message={error} />
      <div className="form-body">
        <div className="grid g2">
          <TextField control={form.control} name="code" label={t('field.code')} upper />
          <TextField control={form.control} name="name" label={t('field.name')} />
          <SelectField control={form.control} name="parentId" label={t('nom.group.parent')} options={parentOptions} allowEmpty={t('nom.group.root')} numeric />
          <NumberField control={form.control} name="sortOrder" label={t('addressType.order')} min={0} max={9999} grouping={false} />
        </div>
        <SwitchField control={form.control} name="isActive" label={t('field.isActive')} onText={t('common.activeF')} />
      </div>
      <div className="form-footer">
        <span className="muted" />
        <div className="actions">
          <button type="button" className="btn ghost" onClick={onDone}>
            {t('common.cancel')}
          </button>
          <button type="submit" className="btn primary" disabled={form.formState.isSubmitting}>
            {t('common.save')}
          </button>
        </div>
      </div>
    </form>
  );
}
