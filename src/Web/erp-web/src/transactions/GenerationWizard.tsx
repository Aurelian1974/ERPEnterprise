import { useMemo, useState } from 'react';
import { useQueries, useQuery } from '@tanstack/react-query';
import { problemMessage } from '../api/problem';
import { ErrorBanner } from '../components/Field';
import { LoadError } from '../components/LoadError';
import { useUnsavedChanges } from '../components/UnsavedChanges';
import { useExclusive } from '../components/useExclusive';
import { formatDate } from '../format/date';
import { decimalOrNull, decimalText } from '../format/money';
import { t } from '../i18n';
import {
  asDate,
  lineKey,
  pickStatus,
  transactionApi,
  useExcessPercents,
  type GenerationLine,
  type SourceDocument,
  type TransactionType,
} from './transactionsApi';
import { typedNumber } from '../format/typedNumber';

/** Ce se preia dintr-o linie sursa; masura (cantitate sau valoare) o fixeaza sursa tranzactiei. */
export interface GenerationPickInput {
  readonly sourceDocumentType: string;
  readonly sourceDocumentId: number;
  readonly sourceLineId: number | null;
  readonly qty: string | null;
  readonly amount: string | null;
  readonly amountRon: string | null;
}

/** Antetul documentului destinatie, deja completat: filtreaza documentele sursa (partener, gestiune, moneda). */
export interface GenerationHeader {
  readonly label?: string;
  readonly partnerId?: number;
  readonly warehouseId?: number;
  readonly currencyCode?: string;
}

interface Props<T> {
  /** Tipul documentului destinatie (acelasi cod ca la serii si in contare), de exemplu „Purchasing.GoodsReceipt”. */
  readonly documentType: string;
  readonly header?: GenerationHeader;
  /** Pasul 1 pe o tranzactie manuala: asistentul se inchide, documentul se completeaza direct. */
  readonly onManual: (transaction: TransactionType) => void;
  /** „Genereaza”: modulul destinatie trimite comanda sa de generare (GenerateFromSourcesCommand) cu tranzactia si liniile alese. */
  readonly onGenerate: (transaction: TransactionType, picks: readonly GenerationPickInput[]) => Promise<T>;
  /** Dupa generare, cu alegerile asistentului incheiate: modulul deschide documentul nou. */
  readonly onGenerated: (saved: T) => void | Promise<void>;
  readonly onClose: () => void;
}

/** Erorile pe câmp ale serverului spun cauza; textul lor general, nu. Erorile proprii ale apelantului (câmp obligatoriu) rămân cu textul lor. */
const message = (error: unknown) => problemMessage(error, error instanceof Error ? error.message : t('app.loadError'));
const number = (value: number | string) => Number(value).toLocaleString('ro-RO', { maximumFractionDigits: 6 });
const percent = (value: string | null | undefined) =>
  value == null ? '—' : Number(value).toLocaleString('ro-RO', { minimumFractionDigits: 2, maximumFractionDigits: 2, useGrouping: false });
const parseQty = (text: string): number | null => {
  const value = typedNumber(text);
  return Number.isNaN(value) ? null : value;
};

/**
 * Asistentul de generare comun (02.01, 3.6.4; macheta a1-02), in trei pasi: tranzactia, documentele sursa, liniile cu cantitatea de
 * preluat. La depasirea restului, randul se coloreaza si arata cat din toleranta s-a folosit; peste maxim, „Genereaza” e blocat
 * (serverul valideaza oricum, 50045).
 */
export function GenerationWizard<T>({ documentType, header, onManual, onGenerate, onGenerated, onClose }: Props<T>) {
  const exclusive = useExclusive();
  const [step, setStep] = useState<1 | 2 | 3>(1);
  const [chosenTransaction, setTransactionId] = useState<number | undefined>();
  const [chosen, setChosen] = useState<Record<string, readonly number[]>>({});
  const [quantities, setQuantities] = useState<Record<string, string>>({});
  const [skipped, setSkipped] = useState<ReadonlySet<string>>(new Set());
  const [error, setError] = useState<string | undefined>();
  const [busy, setBusy] = useState(false);
  // Raza `page`: asistentul sta deasupra listei si ramane deschis la alegerea altui document.
  const guard = useUnsavedChanges(
    Object.values(chosen).some((ids) => ids.length > 0),
    'page',
  );

  const transactions = useQuery({
    queryKey: ['core', 'generation', 'transactions', documentType],
    queryFn: ({ signal }) => transactionApi.forDocument(documentType, signal),
  });
  // Implicit: tranzactia implicita a rolului, altfel prima; pana la prima alegere explicita.
  const transactionId = chosenTransaction ?? (transactions.data?.find((x) => x.isDefault) ?? transactions.data?.[0])?.id;

  const detail = useQuery({
    queryKey: ['core', 'generation', 'transaction', transactionId],
    queryFn: ({ signal }) => transactionApi.get(transactionId as number, signal),
    enabled: transactionId !== undefined && step > 1,
  });
  const transaction = detail.data;

  const sourceTypes = useMemo(() => transaction?.sources ?? [], [transaction]);
  const documents = useQueries({
    queries: sourceTypes.map((s) => ({
      queryKey: ['core', 'generation', 'sources', transactionId, s.sourceDocumentType, header?.partnerId, header?.warehouseId, header?.currencyCode],
      queryFn: ({ signal }: { signal: AbortSignal }) =>
        transactionApi.sources(
          {
            transactionTypeId: transactionId as number,
            sourceDocumentType: s.sourceDocumentType,
            ...(header?.partnerId === undefined ? {} : { partnerId: header.partnerId }),
            ...(header?.warehouseId === undefined ? {} : { warehouseId: header.warehouseId }),
            ...(header?.currencyCode === undefined ? {} : { currencyCode: header.currencyCode }),
          },
          signal,
        ),
      enabled: step === 2 && transaction !== undefined,
    })),
  });
  const lineQueries = useQueries({
    queries: sourceTypes.map((s) => {
      const ids = chosen[s.sourceDocumentType] ?? [];
      return {
        queryKey: ['core', 'generation', 'lines', transactionId, s.sourceDocumentType, ids],
        queryFn: ({ signal }: { signal: AbortSignal }) => transactionApi.lines(transactionId as number, s.sourceDocumentType, [...ids], signal),
        enabled: step === 3 && ids.length > 0,
      };
    }),
  });

  const lines: { spec: (typeof sourceTypes)[number]; line: GenerationLine }[] = sourceTypes.flatMap((spec, i) =>
    (lineQueries[i]?.data ?? []).map((line) => ({ spec, line })),
  );
  const keyOf = (spec: { sourceDocumentType: string }, line: GenerationLine) => `${spec.sourceDocumentType}|${lineKey(line)}`;
  const qtyOf = (spec: { sourceDocumentType: string }, line: GenerationLine) => parseQty(quantities[keyOf(spec, line)] ?? decimalText(line.available));

  const selected = lines.filter(({ spec, line }) => !skipped.has(keyOf(spec, line)) && (qtyOf(spec, line) ?? 0) > 0);
  const anyOver = selected.some(({ spec, line }) => pickStatus(line, qtyOf(spec, line)).state === 'over');
  const excessPercents = useExcessPercents(
    selected.flatMap(({ spec, line }) => {
      const { state, excess } = pickStatus(line, qtyOf(spec, line));
      return state === 'tolerance' ? [{ key: keyOf(spec, line), total: line.total, excess }] : [];
    }),
  );
  const missingRequired = sourceTypes.filter((s) => s.isRequired && (chosen[s.sourceDocumentType]?.length ?? 0) === 0);

  const next = () => {
    setError(undefined);
    if (step === 1) {
      const picked = transactions.data?.find((x) => x.id === transactionId);
      if (picked === undefined) {
        return;
      }
      if (picked.mode === 1) {
        onManual(picked);
        return;
      }
      setStep(2);
    } else if (step === 2) {
      setStep(3);
    }
  };

  const generate = exclusive(async () => {
    if (transaction === undefined) {
      return;
    }
    setBusy(true);
    setError(undefined);
    try {
      const saved = await onGenerate(
        transaction,
        selected.map(({ spec, line }) => {
          const value = decimalOrNull(qtyOf(spec, line));
          return {
            sourceDocumentType: spec.sourceDocumentType,
            sourceDocumentId: line.documentId,
            sourceLineId: line.lineId,
            qty: spec.measure === 1 ? value : null,
            amount: spec.measure === 2 ? value : null,
            amountRon: spec.measure === 3 ? value : null,
          };
        }),
      );
      guard.markClean();
      await onGenerated(saved);
    } catch (e) {
      setError(message(e));
    } finally {
      setBusy(false);
    }
  });

  const toggleDocument = (type: string, id: number, on: boolean) =>
    setChosen((c) => ({ ...c, [type]: on ? [...new Set([...(c[type] ?? []), id])] : (c[type] ?? []).filter((x) => x !== id) }));

  return (
    <section className="card generation-wizard" role="dialog" aria-modal="false" aria-labelledby="wizard-title">
      <div className="role-editor-head">
        <h2 id="wizard-title">{t('wizard.title')}</h2>
        <button type="button" className="btn ghost small" onClick={onClose}>
          {t('wizard.close')}
        </button>
      </div>
      {header?.label !== undefined && <p className="muted">{header.label}</p>}
      <ol className="wizard-steps" aria-label={t('wizard.title')}>
        {([1, 2, 3] as const).map((n) => (
          <li key={n} aria-current={step === n ? 'step' : undefined} className={step === n ? 'on' : step > n ? 'done' : ''}>
            {t(`wizard.step.${n}` as 'wizard.step.1')}
          </li>
        ))}
      </ol>
      <ErrorBanner message={error} />
      {transactions.isError && <LoadError message={message(transactions.error)} onRetry={() => void transactions.refetch()} />}
      {detail.isError && <LoadError message={message(detail.error)} onRetry={() => void detail.refetch()} />}

      {step === 1 &&
        !transactions.isLoadingError &&
        (transactions.data === undefined ? (
          <p className="muted" role="status">
            {t('app.loading')}
          </p>
        ) : transactions.data.length === 0 ? (
          <p className="banner warn">{t('wizard.noTransactions')}</p>
        ) : (
          <fieldset className="wizard-transactions">
            <legend className="sr-only">{t('wizard.step.1')}</legend>
            {transactions.data.map((x) => (
              <label key={x.id} className="check">
                <input type="radio" name="transaction" checked={transactionId === x.id} onChange={() => setTransactionId(x.id)} />
                <strong>{x.code}</strong> {x.name}
                {x.isDefault && <span className="pill info">{t('wizard.default')}</span>}
                {x.mode === 1 && <span className="pill">{t('tx.mode.manual')}</span>}
              </label>
            ))}
          </fieldset>
        ))}

      {step === 2 &&
        !detail.isLoadingError &&
        (transaction === undefined ? (
          <p className="muted" role="status">
            {t('app.loading')}
          </p>
        ) : (
          sourceTypes.map((spec, i) => (
            <SourceDocuments
              key={spec.sourceDocumentType}
              title={spec.sourceDocumentType}
              primary={spec.isPrimary}
              required={spec.isRequired}
              rows={documents[i]?.data}
              loading={documents[i]?.isLoading === true}
              error={documents[i]?.isError === true ? message(documents[i]?.error) : undefined}
              onRetry={() => void documents[i]?.refetch()}
              chosen={chosen[spec.sourceDocumentType] ?? []}
              onToggle={(id, on) => toggleDocument(spec.sourceDocumentType, id, on)}
            />
          ))
        ))}

      {step === 3 && (
        <>
          <table className="simple generation-lines">
            <thead>
              <tr>
                <th scope="col" />
                <th scope="col">{t('wizard.col.line')}</th>
                <th scope="col">{t('wizard.col.unit')}</th>
                <th scope="col" className="num">
                  {t('wizard.col.total')}
                </th>
                <th scope="col" className="num">
                  {t('wizard.col.consumed')}
                </th>
                <th scope="col" className="num">
                  {t('wizard.col.inDraft')}
                </th>
                <th scope="col" className="num">
                  {t('wizard.col.available')}
                </th>
                <th scope="col" className="num">
                  {t('wizard.col.take')}
                </th>
                <th scope="col">{t('wizard.col.note')}</th>
              </tr>
            </thead>
            <tbody>
              {lines.map(({ spec, line }) => {
                const key = keyOf(spec, line);
                const qty = qtyOf(spec, line);
                const status = pickStatus(line, qty);
                const on = !skipped.has(key);
                return (
                  <tr key={key} className={on ? status.state : 'muted'}>
                    <td>
                      <input
                        type="checkbox"
                        checked={on}
                        aria-label={line.label ?? key}
                        onChange={(e) =>
                          setSkipped((s) => {
                            const n = new Set(s);
                            if (e.target.checked) {
                              n.delete(key);
                            } else {
                              n.add(key);
                            }
                            return n;
                          })
                        }
                      />
                    </td>
                    <td>{line.label ?? key}</td>
                    <td>{line.unit ?? ''}</td>
                    <td className="num">{number(line.total)}</td>
                    <td className="num">{number(line.consumed)}</td>
                    <td className="num">{number(line.inDraft)}</td>
                    <td className="num">{number(line.available)}</td>
                    <td className="num">
                      <input
                        className="cell-input num"
                        inputMode="decimal"
                        disabled={!on}
                        aria-label={`${t('wizard.col.take')}: ${line.label ?? key}`}
                        value={quantities[key] ?? decimalText(line.available)}
                        onChange={(e) => setQuantities((q) => ({ ...q, [key]: e.target.value }))}
                      />
                    </td>
                    <td className="small">
                      {on &&
                        status.state === 'tolerance' &&
                        t('wizard.inTolerance', {
                          excess: number(status.excess),
                          pct: percent(excessPercents?.[key]),
                          tolerance: number(line.overTolerancePct),
                        })}
                      {on && status.state === 'over' && <strong>{t('wizard.overMax', { max: number(line.maxTakeable ?? 0) })}</strong>}
                    </td>
                  </tr>
                );
              })}
              {lines.length === 0 && (
                <tr>
                  <td colSpan={9} className="muted">
                    {lineQueries.some((q) => q.isLoading) ? t('app.loading') : t('wizard.noLines')}
                  </td>
                </tr>
              )}
            </tbody>
          </table>
          {anyOver && <p className="banner error small">{t('wizard.overHint')}</p>}
          <p className="banner dashed small">{t('wizard.keepsLink')}</p>
        </>
      )}

      <div className="form-footer">
        <span className="muted small">{step === 3 ? t('wizard.selected', { count: selected.length, total: lines.length }) : ''}</span>
        <div className="actions">
          {step > 1 && (
            <button type="button" className="btn ghost" disabled={busy} onClick={() => setStep((s) => (s === 3 ? 2 : 1))}>
              {t('wizard.back')}
            </button>
          )}
          {step < 3 && (
            <button
              type="button"
              className="btn primary"
              disabled={transactionId === undefined || (step === 2 && (missingRequired.length > 0 || Object.values(chosen).every((v) => v.length === 0)))}
              onClick={next}
            >
              {t('wizard.next')}
            </button>
          )}
          {step === 3 && (
            <button type="button" className="btn primary" disabled={busy || selected.length === 0 || anyOver} onClick={() => void generate()}>
              {t('wizard.generate')}
            </button>
          )}
        </div>
      </div>
    </section>
  );
}

function SourceDocuments({
  title,
  primary,
  required,
  rows,
  loading,
  error,
  onRetry,
  chosen,
  onToggle,
}: {
  readonly title: string;
  readonly primary: boolean;
  readonly required: boolean;
  readonly rows: readonly SourceDocument[] | undefined;
  readonly loading: boolean;
  readonly error: string | undefined;
  readonly onRetry: () => void;
  readonly chosen: readonly number[];
  readonly onToggle: (id: number, on: boolean) => void;
}) {
  return (
    <div className="wizard-sources">
      <h3 className="section">
        {title} {primary && <span className="pill info">{t('tx.src.primary')}</span>} {required && <span className="muted small">{t('wizard.required')}</span>}
      </h3>
      {error !== undefined && <LoadError message={error} onRetry={onRetry} />}
      {loading ? (
        <p className="muted" role="status">
          {t('app.loading')}
        </p>
      ) : rows === undefined && error !== undefined ? null : (
        <table className="simple">
          <thead>
            <tr>
              <th scope="col" />
              <th scope="col">{t('wizard.col.document')}</th>
              <th scope="col">{t('wizard.col.date')}</th>
              <th scope="col">{t('wizard.col.partner')}</th>
              <th scope="col">{t('wizard.col.currency')}</th>
            </tr>
          </thead>
          <tbody>
            {(rows ?? []).map((r) => (
              <tr key={r.documentId}>
                <td>
                  <input
                    type="checkbox"
                    aria-label={r.number}
                    checked={chosen.includes(r.documentId)}
                    onChange={(e) => onToggle(r.documentId, e.target.checked)}
                  />
                </td>
                <td>{r.number}</td>
                <td>{formatDate(asDate(r.documentDate))}</td>
                <td>{r.partnerName ?? ''}</td>
                <td>{r.currencyCode ?? ''}</td>
              </tr>
            ))}
            {(rows ?? []).length === 0 && (
              <tr>
                <td colSpan={5} className="muted">
                  {t('wizard.noSources')}
                </td>
              </tr>
            )}
          </tbody>
        </table>
      )}
    </div>
  );
}
