import { useRef, useState } from 'react';
import { Link } from 'react-router';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { api } from '../api/client';
import { problemMessage, unwrap } from '../api/problem';
import type { components } from '../api/schema';
import { useCurrentUser } from '../api/session';
import { ErrorBanner } from '../components/Field';
import { LoadError } from '../components/LoadError';
import { useNotifier } from '../components/Notifier';
import { fileToBase64 } from '../finance/bankApi';
import { downloadFile } from '../finance/paymentOrderApi';
import { t, type TextKey } from '../i18n';
import { dateText } from '../sales/salesApi';
import { money } from './DocumentParts';
import { useExclusive } from '../components/useExclusive';
import { useUnsavedChanges } from '../components/UnsavedChanges';

type ImportResult = components['schemas']['OpeningAssetImportDto'];
type ExportedFile = components['schemas']['ExportedFile'];

/** Coloanele sablonului, in ordinea serverului (OpeningAssetSheet.Columns); obligatorii = cele cerute de import. */
export const OPENING_COLUMNS = [
  ['InventoryNumber', true],
  ['Name', true],
  ['Group', true],
  ['Classification', false],
  ['IntakeDate', true],
  ['CommissioningDate', true],
  ['BookValue', true],
  ['TaxValue', false],
  ['BookDepreciation', true],
  ['BookMonths', true],
  ['TaxDepreciation', true],
  ['TaxMonths', true],
  ['BookMethod', true],
  ['BookLife', true],
  ['TaxMethod', true],
  ['TaxLife', true],
  ['Reserve', false],
  ['Impairment', false],
  ['Location', false],
  ['Responsible', false],
  ['CostCenter', false],
  ['Serial', false],
  ['ManufactureYear', false],
  ['Supplier', false],
  ['Parent', false],
  ['Custody', false],
] as const satisfies readonly (readonly [string, boolean])[];

/** Data de deschidere: ultima zi a lunii dinaintea primei luni gestionate in ERP (aaaa-ll), ca aaaa-ll-zz. */
export function openingDateOf(firstMonth: string): string {
  const [year, month] = firstMonth.split('-').map(Number);
  if (year === undefined || month === undefined || Number.isNaN(year) || Number.isNaN(month)) {
    return '';
  }
  const last = new Date(Date.UTC(year, month - 1, 0));
  return last.toISOString().slice(0, 10);
}

/** Randurile introduse manual, fara cele complet goale, cu valorile in ordinea coloanelor (gol = sir gol, citit de server ca lipsa). */
export function typedRows(rows: readonly (readonly string[])[]): string[][] {
  return rows.map((r) => OPENING_COLUMNS.map((_, i) => (r[i] ?? '').trim())).filter((r) => r.some((v) => v !== ''));
}

const emptyRow = () => OPENING_COLUMNS.map(() => '');
const download = (file: ExportedFile) => downloadFile({ fileName: file.fileName, contentType: file.contentType, contentBase64: file.content });

/**
 * Mijloace fixe › Preluare inițială (M2 3.8; macheta m2-07): data de deschidere, sablonul Excel, fisierul sau randurile introduse manual, verificarea
 * randurilor (erorile pe rand si fisierul cu randurile respinse), importul in ciorne MFI-INI si concordanta OPENING_ASSETS cu balanta de deschidere.
 * Ciornele se valideaza din ecranul intrarilor.
 */
export function OpeningAssetsPage() {
  const exclusive = useExclusive();
  const user = useCurrentUser();
  const canImport = user.data?.permissions.includes('FixedAssets.Opening.Import') ?? false;
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const [firstMonth, setFirstMonth] = useState('');
  const [source, setSource] = useState<'file' | 'manual'>('file');
  const [picked, setPicked] = useState<File | undefined>();
  const [rows, setRows] = useState<string[][]>(() => [emptyRow()]);
  // Randurile scrise raman si cat e aleasa sursa „fisier”.
  useUnsavedChanges(canImport && typedRows(rows).length > 0);
  const [result, setResult] = useState<ImportResult | undefined>();
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | undefined>();
  const fileInput = useRef<HTMLInputElement>(null);
  const openingDate = firstMonth === '' ? '' : openingDateOf(firstMonth);
  const check = useQuery({
    queryKey: ['fixed-assets', 'opening-check', openingDate],
    enabled: openingDate !== '' && canImport,
    queryFn: async () => unwrap(await api.GET('/api/fixed-assets/opening-assets/check', { params: { query: { openingDate } } })),
    placeholderData: (previous) => previous,
  });

  const run = exclusive(async (action: () => Promise<void>) => {
    setBusy(true);
    setError(undefined);
    try {
      await action();
    } catch (e) {
      setError(problemMessage(e));
    } finally {
      setBusy(false);
    }
  });

  const send = (confirm: boolean) =>
    run(async () => {
      const manual = source === 'manual';
      const body = manual
        ? { openingDate, fileName: t('fa.open.manualName'), fileBase64: '', confirm, rows: typedRows(rows) }
        : { openingDate, fileName: picked?.name ?? '', fileBase64: picked === undefined ? '' : await fileToBase64(picked), confirm };
      const outcome = unwrap(await api.POST('/api/fixed-assets/opening-assets/import', { body }));
      setResult(outcome);
      if (confirm) {
        await queryClient.invalidateQueries({ queryKey: ['fixed-assets'] });
        notify(t('fa.open.imported', { rows: outcome.importedRows, intakes: outcome.intakeIds.length }));
        if (outcome.errorRows === 0) {
          if (manual) {
            setRows([emptyRow()]);
          } else {
            setPicked(undefined);
            if (fileInput.current !== null) fileInput.current.value = '';
          }
        }
      } else {
        notify(t('fa.open.checked', { valid: outcome.validRows, errors: outcome.errorRows }));
      }
    });

  const setCell = (row: number, column: number, value: string) =>
    setRows((current) => current.map((r, i) => (i === row ? r.map((v, j) => (j === column ? value : v)) : r)));
  const ready = openingDate !== '' && (source === 'file' ? picked !== undefined : typedRows(rows).length > 0);
  const c = check.data;

  return (
    <div className="page wide">
      <div className="crumb">
        {t('module.FixedAssets')} › {t('menu.faOpening')}
      </div>
      <div className="head">
        <div>
          <h1>{t('menu.faOpening')}</h1>
          <div className="sub2">{t('fa.open.subtitle')}</div>
        </div>
        {canImport && (
          <div className="actions">
            <button
              type="button"
              className="btn ghost"
              disabled={busy}
              onClick={() => void run(async () => download(unwrap(await api.GET('/api/fixed-assets/opening-assets/template'))))}
            >
              {t('fa.open.template')}
            </button>
          </div>
        )}
      </div>
      {!canImport ? (
        <p className="muted">{t('fa.open.noRight')}</p>
      ) : (
        <>
          <section className="card">
            <h3>{t('fa.open.step1')}</h3>
            <div className="actions">
              <label>
                {t('fa.open.firstMonth')}
                <input
                  type="month"
                  className="cell-input"
                  value={firstMonth}
                  onChange={(e) => {
                    setFirstMonth(e.target.value);
                    setResult(undefined);
                  }}
                />
              </label>
              {openingDate !== '' && <span className="muted">{t('fa.open.openingDate', { date: dateText(openingDate) })}</span>}
            </div>
            <div className="actions" role="radiogroup" aria-label={t('fa.open.source')}>
              <label>
                <input
                  type="radio"
                  name="fa-open-source"
                  checked={source === 'file'}
                  onChange={() => {
                    setSource('file');
                    setResult(undefined);
                  }}
                />
                {t('fa.open.fromFile')}
              </label>
              <label>
                <input
                  type="radio"
                  name="fa-open-source"
                  checked={source === 'manual'}
                  onChange={() => {
                    setSource('manual');
                    setResult(undefined);
                  }}
                />
                {t('fa.open.manual')}
              </label>
            </div>
            {source === 'file' ? (
              <label>
                {t('fa.open.file')}
                <input
                  ref={fileInput}
                  type="file"
                  accept=".xlsx"
                  onChange={(e) => {
                    setPicked(e.target.files?.[0]);
                    setResult(undefined);
                  }}
                />
              </label>
            ) : (
              <div className="table-scroll">
                <table className="simple">
                  <thead>
                    <tr>
                      <th scope="col">#</th>
                      {OPENING_COLUMNS.map(([key, required]) => (
                        <th key={key} scope="col">
                          {t(`fa.open.col.${key}` as TextKey)}
                          {required ? ' *' : ''}
                        </th>
                      ))}
                      <th scope="col">
                        <span className="sr-only">{t('fa.open.removeRow')}</span>
                      </th>
                    </tr>
                  </thead>
                  <tbody>
                    {rows.map((row, r) => (
                      <tr key={r}>
                        <td className="muted">{r + 1}</td>
                        {OPENING_COLUMNS.map(([key], i) => (
                          <td key={key}>
                            <input
                              className="cell-input"
                              value={row[i] ?? ''}
                              aria-label={`${t(`fa.open.col.${key}` as TextKey)} ${r + 1}`}
                              onChange={(e) => setCell(r, i, e.target.value)}
                            />
                          </td>
                        ))}
                        <td>
                          <button
                            type="button"
                            className="btn ghost small"
                            disabled={rows.length === 1}
                            onClick={() => setRows((current) => current.filter((_, i) => i !== r))}
                          >
                            {t('fa.open.removeRow')}
                          </button>
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
                <button type="button" className="btn ghost small" onClick={() => setRows((current) => [...current, emptyRow()])}>
                  {t('fa.open.addRow')}
                </button>
                <p className="muted small">{t('fa.open.manualHint')}</p>
              </div>
            )}
            <div className="actions">
              <button type="button" className="btn" disabled={busy || !ready} onClick={() => void send(false)}>
                {t('fa.open.verify')}
              </button>
              <button
                type="button"
                className="btn primary"
                disabled={busy || !ready || result === undefined || result.validRows === 0}
                onClick={() => void send(true)}
              >
                {t('fa.open.import')}
              </button>
            </div>
            <ErrorBanner message={error} />
          </section>

          {result !== undefined && (
            <section className="card">
              <h3>{t('fa.open.step2')}</h3>
              <p>{t('fa.open.summary', { total: result.totalRows, valid: result.validRows, errors: result.errorRows, imported: result.importedRows })}</p>
              {result.intakeIds.length > 0 && (
                <p>
                  {t('fa.open.drafts', { count: result.intakeIds.length })}{' '}
                  {result.intakeIds.map((id) => (
                    <Link key={id} to={`/mijloace-fixe/intrari?id=${id}`} className="btn ghost small">{`#${id}`}</Link>
                  ))}
                </p>
              )}
              {result.errors.length > 0 && (
                <>
                  <table className="simple">
                    <thead>
                      <tr>
                        <th scope="col" className="num">
                          {t('fa.open.row')}
                        </th>
                        <th scope="col">{t('fa.open.col.InventoryNumber')}</th>
                        <th scope="col">{t('fa.open.reason')}</th>
                      </tr>
                    </thead>
                    <tbody>
                      {result.errors.map((e) => (
                        <tr key={`${e.row}:${e.code}`}>
                          <td className="num">{e.row}</td>
                          <td className="mono">{e.inventoryNumber ?? '—'}</td>
                          <td>{e.message}</td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                  {result.errorFile != null && (
                    <button
                      type="button"
                      className="btn ghost small"
                      onClick={() => {
                        if (result.errorFile != null) download(result.errorFile);
                      }}
                    >
                      {t('fa.open.errorFile')}
                    </button>
                  )}
                </>
              )}
            </section>
          )}

          {openingDate !== '' && (
            <section className="card">
              <h3>{t('fa.open.step3')}</h3>
              {c === undefined && check.isError ? (
                <LoadError message={check.error.message} onRetry={() => void check.refetch()} />
              ) : c === undefined ? (
                <p className="muted" role="status">
                  {t('app.loading')}
                </p>
              ) : (
                <>
                  <p>
                    <span className={c.balanced ? 'pill ok' : 'pill warn'}>{t(c.balanced ? 'fa.open.balanced' : 'fa.open.unbalanced')}</span>{' '}
                    {t('fa.open.assets', { count: c.assetCount, drafts: c.draftCount })}
                  </p>
                  {c.accounts.length > 0 && (
                    <table className="simple" aria-busy={check.isFetching}>
                      <thead>
                        <tr>
                          <th scope="col">{t('fa.open.account')}</th>
                          <th scope="col">{t('fa.open.kind')}</th>
                          <th scope="col" className="num">
                            {t('fa.open.register')}
                          </th>
                          <th scope="col" className="num">
                            {t('fa.open.ledger')}
                          </th>
                          <th scope="col" className="num">
                            {t('fa.open.difference')}
                          </th>
                          <th scope="col">{t('fa.open.groups')}</th>
                        </tr>
                      </thead>
                      <tbody>
                        {c.accounts.map((a) => (
                          <tr key={`${a.accountCode ?? '-'}:${a.kind}`} className={a.difference === '0.00' ? undefined : 'current'}>
                            <td className="mono">{a.accountCode ?? t('fa.open.noAccount')}</td>
                            <td>{t(`fa.open.kind${a.kind}` as TextKey)}</td>
                            <td className="num">{money(a.registerAmount)}</td>
                            <td className="num">{money(a.ledgerAmount)}</td>
                            <td className="num">{money(a.difference)}</td>
                            <td className="small">{a.groups.map((g) => `${g.assetGroupCode} (${g.assetCount}): ${money(g.amount)}`).join(' · ')}</td>
                          </tr>
                        ))}
                      </tbody>
                    </table>
                  )}
                  <p className="muted small">
                    {t('fa.open.validateHint')} <Link to="/mijloace-fixe/intrari">{t('menu.faIntakes')}</Link>
                  </p>
                </>
              )}
            </section>
          )}
        </>
      )}
    </div>
  );
}
