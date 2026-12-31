import { useState } from 'react';
import { useNavigate } from 'react-router';
import { useQueryClient } from '@tanstack/react-query';
import { problemMessage, withShownRows } from '../api/problem';
import { useCurrentUser } from '../api/session';
import { DateInput } from '../components/DateInput';
import { ErrorBanner } from '../components/Field';
import { LoadError } from '../components/LoadError';
import { useNotifier } from '../components/Notifier';
import { t } from '../i18n';
import { quantityText } from '../format/money';
import { dateText } from '../sales/salesApi';
import { money, useDocumentOptions, type DocumentOptions } from './DocumentParts';
import { GroupInvoiceMatches } from './GroupTransferPanels';
import { DocumentTypes, faDocumentApi, usePendingIntakes, wholePieces, type PendingLine, type PendingPick } from './documentsApi';
import { useExclusive } from '../components/useExclusive';
import { useUnsavedChanges } from '../components/UnsavedChanges';

/** Alegerea pe o linie a cozii: bucatile de generat (implicit tot restul intreg) si grupa (implicit propunerea). */
interface Choice {
  readonly pieces: string;
  readonly assetGroupId: number | null;
}

const lineKey = (line: PendingLine) => `${line.sourceDocumentType}:${line.lineId}`;

/** Transactia de intrare pentru sursa liniei: MFI-FF pentru factura, MFI-NIR pentru NIR. */
export function transactionFor(line: PendingLine, options: DocumentOptions): number | undefined {
  const behavior = line.sourceDocumentType === 'Purchasing.GoodsReceipt' ? 'Intake.FromReceipt' : 'Intake.FromSupplierInvoice';
  return options.lookups.transactions.find((x) => x.documentType === DocumentTypes.intake && x.behavior === behavior)?.id;
}

/** Liniile alese, grupate pe tranzactia de intrare (o generare pe tranzactie si sursa). */
export function picksByTransaction(lines: readonly PendingLine[], chosen: ReadonlyMap<string, Choice>, options: DocumentOptions) {
  const groups = new Map<string, { transactionTypeId: number; sourceDocumentType: string; lines: PendingPick[] }>();
  for (const line of lines) {
    const choice = chosen.get(lineKey(line));
    const transactionTypeId = transactionFor(line, options);
    if (choice === undefined || choice.assetGroupId === null || transactionTypeId === undefined) {
      continue;
    }
    const key = `${transactionTypeId}:${line.sourceDocumentType}`;
    const group = groups.get(key) ?? { transactionTypeId, sourceDocumentType: line.sourceDocumentType, lines: [] };
    group.lines.push({
      invoiceId: line.invoiceId,
      invoiceLineId: line.lineId,
      pieces: Number(choice.pieces),
      assetGroupId: choice.assetGroupId,
      classificationId: line.proposedClassificationId ?? null,
      name: null,
      locationId: null,
      responsibleEmployeeId: null,
      costCenterId: line.costCenterId ?? null,
      departmentId: null,
      serialNumbers: null,
      manufactureYear: null,
      warrantyUntil: null,
      notes: null,
      books: null,
    });
    groups.set(key, group);
  }
  return [...groups.values()];
}

/**
 * Mijloace fixe › Imobilizări de preluat (m2-03): liniile de mijloc fix ale facturilor si NIR-urilor validate, fara fisa. Se aleg liniile si bucatile, se
 * genereaza ciornele MFI-FF / MFI-NIR (completate apoi in ecranul intrarii) sau linia se trimite inapoi pe cheltuiala („Nu e imobilizare”, cu motiv).
 */
export function PendingIntakesPage() {
  const exclusive = useExclusive();
  const queue = usePendingIntakes();
  const options = useDocumentOptions();
  const user = useCurrentUser();
  const canCreate = user.data?.permissions.includes('FixedAssets.Intake.Create') ?? false;
  const canModernize = user.data?.permissions.includes('FixedAssets.ValueChange.Create') ?? false;
  const queryClient = useQueryClient();
  const navigate = useNavigate();
  const { notify } = useNotifier();
  const [picked, setChosen] = useState<ReadonlyMap<string, Choice>>(new Map());
  const [date, setDate] = useState('');
  const [commission, setCommission] = useState(false);
  const [releasing, setReleasing] = useState<PendingLine | undefined>();
  const [reason, setReason] = useState('');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | undefined>();
  const lines = (queue.data ?? []).filter((l) => l.kind === 1);
  // Numai liniile inca in coada: una trimisa pe cheltuiala sau preluata de altcineva nu mai tine alegerea nesalvata.
  const chosen = new Map([...picked].filter(([key]) => lines.some((l) => lineKey(l) === key)));
  const guard = useUnsavedChanges(canCreate && chosen.size > 0);

  if (queue.data === undefined || options.data === undefined) {
    return (
      <div className="page wide">
        {queue.isError || options.isError ? (
          <LoadError
            message={t('app.loadError')}
            onRetry={() => {
              void queue.refetch();
              options.refetch();
            }}
          />
        ) : (
          <p className="muted" role="status">
            {t('app.loading')}
          </p>
        )}
      </div>
    );
  }
  const opts = options.data;
  const groups = opts.groups.filter((g) => g.isActive && [1, 2, 3].includes(g.nature));
  const toggle = (line: PendingLine, on: boolean) => {
    const next = new Map(chosen);
    if (on) {
      next.set(lineKey(line), { pieces: String(wholePieces(line.remainingQty)), assetGroupId: line.proposedAssetGroupId ?? null });
    } else {
      next.delete(lineKey(line));
    }
    setChosen(next);
  };
  const update = (line: PendingLine, patch: Partial<Choice>) => {
    const current = chosen.get(lineKey(line));
    if (current !== undefined) {
      setChosen(new Map(chosen).set(lineKey(line), { ...current, ...patch }));
    }
  };
  const invalid = [...chosen.entries()].some(([key, c]) => {
    const line = lines.find((l) => lineKey(l) === key);
    const pieces = Number(c.pieces);
    return line === undefined || c.assetGroupId === null || !Number.isInteger(pieces) || pieces < 1 || pieces > wholePieces(line.remainingQty);
  });

  const refresh = () => queryClient.invalidateQueries({ queryKey: ['fixed-assets'] });

  const generate = exclusive(async () => {
    setBusy(true);
    setError(undefined);
    const ids: number[] = [];
    try {
      for (const group of picksByTransaction(lines, chosen, opts)) {
        const result = await withShownRows(
          faDocumentApi.generateFromQueue({
            transactionTypeId: group.transactionTypeId,
            lines: group.lines,
            documentDate: date === '' ? null : date,
            commissionImmediately: commission,
            sourceDocumentType: group.sourceDocumentType,
          }),
          group.lines,
          (pick) => {
            const line = lines.find((l) => l.sourceDocumentType === group.sourceDocumentType && l.lineId === pick.invoiceLineId);
            return line === undefined ? undefined : `${line.invoiceNumber}, ${line.variantCode}`;
          },
        );
        ids.push(...result.intakes.map((x) => x.id));
        // Ce s-a generat iese pe loc din alegere: daca urmatoarea cerere pica, reincercarea le trimite numai pe celelalte.
        const sent = new Set(group.lines.map((l) => `${group.sourceDocumentType}:${l.invoiceLineId}`));
        setChosen((current) => new Map([...current].filter(([key]) => !sent.has(key))));
      }
      guard.markClean();
      await refresh();
      notify(t('fa.pending.generated', { count: ids.length }));
      if (ids.length > 0) {
        void navigate(`/mijloace-fixe/intrari?id=${ids[0]}`);
      }
    } catch (e) {
      setError(problemMessage(e));
      if (ids.length > 0) {
        // O parte din ciorne s-a generat: coada arata ce a ramas de preluat.
        await refresh();
      }
    } finally {
      setBusy(false);
    }
  });

  const release = exclusive(async (line: PendingLine) => {
    setBusy(true);
    setError(undefined);
    try {
      await faDocumentApi.releasePending(line.invoiceId, line.lineId, reason.trim());
      await refresh();
      setReleasing(undefined);
      setReason('');
      notify(t('fa.pending.released'));
    } catch (e) {
      setError(problemMessage(e));
    } finally {
      setBusy(false);
    }
  });

  return (
    <div className="page wide">
      <div className="crumb">
        {t('module.FixedAssets')} › {t('menu.faPending')}
      </div>
      <div className="head">
        <div>
          <h1>{t('menu.faPending')}</h1>
          <div className="sub2">{t('fa.pending.subtitle')}</div>
        </div>
      </div>
      <section className="card">
        {lines.length === 0 ? (
          <p className="muted">{t('fa.pending.empty')}</p>
        ) : (
          <table className="simple" aria-busy={queue.isFetching}>
            <thead>
              <tr>
                {canCreate && (
                  <th scope="col">
                    <span className="sr-only">{t('fa.pending.pick')}</span>
                  </th>
                )}
                <th scope="col">{t('fa.pending.source')}</th>
                <th scope="col">{t('fa.asset.item')}</th>
                <th scope="col" className="num">
                  {t('fa.pending.remaining')}
                </th>
                <th scope="col" className="num">
                  {t('fa.pending.unitValue')}
                </th>
                <th scope="col">{t('fa.doc.group')}</th>
                <th scope="col" className="num">
                  {t('fa.pending.age')}
                </th>
                {(canCreate || canModernize) && (
                  <th scope="col">
                    <span className="sr-only">{t('fa.pending.actions')}</span>
                  </th>
                )}
              </tr>
            </thead>
            <tbody>
              {lines.map((line) => {
                const choice = chosen.get(lineKey(line));
                const whole = wholePieces(line.remainingQty);
                const hasTransaction = transactionFor(line, opts) !== undefined;
                return (
                  <tr key={lineKey(line)} className={choice === undefined ? undefined : 'current'}>
                    {canCreate && (
                      <td>
                        <input
                          type="checkbox"
                          checked={choice !== undefined}
                          disabled={whole === 0 || !hasTransaction}
                          aria-label={t('fa.pending.pickLine', { number: line.invoiceNumber })}
                          onChange={(e) => toggle(line, e.target.checked)}
                        />
                      </td>
                    )}
                    <td>
                      {line.invoiceNumber}
                      <div className="muted small">
                        {dateText(line.invoiceDate)} · {line.partnerName}
                      </div>
                    </td>
                    <td>
                      <span className="mono">{line.variantCode}</span> {line.variantName}
                    </td>
                    <td className="num">
                      {choice === undefined ? (
                        quantityText(line.remainingQty)
                      ) : (
                        <input
                          className="cell-input num"
                          inputMode="numeric"
                          value={choice.pieces}
                          aria-label={t('fa.intake.pieces')}
                          onChange={(e) => update(line, { pieces: e.target.value })}
                        />
                      )}
                      {!hasTransaction && <div className="muted small">{t('fa.pending.noTransaction')}</div>}
                      {whole === 0 && <div className="muted small">{t('fa.pending.notWhole')}</div>}
                    </td>
                    <td className="num">{money(line.unitValueRon)}</td>
                    <td>
                      {choice === undefined ? (
                        (opts.groups.find((g) => g.id === line.proposedAssetGroupId)?.code ?? '—')
                      ) : (
                        <select
                          className="cell-input"
                          value={choice.assetGroupId ?? ''}
                          aria-label={t('fa.doc.group')}
                          onChange={(e) => update(line, { assetGroupId: e.target.value === '' ? null : Number(e.target.value) })}
                        >
                          <option value="">{t('common.select')}</option>
                          {groups.map((g) => (
                            <option key={g.id} value={g.id}>{`${g.code} · ${g.name}`}</option>
                          ))}
                        </select>
                      )}
                    </td>
                    <td className="num">{t('fa.pending.days', { days: line.ageDays })}</td>
                    {(canCreate || canModernize) && (
                      <td>
                        {canModernize && line.sourceDocumentType === 'Purchasing.SupplierInvoice' && (
                          <button type="button" className="btn ghost" onClick={() => void navigate(`/mijloace-fixe/modernizari?nou=1&sursa=${line.lineId}`)}>
                            {t('fa.pending.asImprovement')}
                          </button>
                        )}
                        {canCreate && (
                          <button
                            type="button"
                            className="btn ghost"
                            onClick={() => {
                              setReleasing(line);
                              setReason('');
                            }}
                          >
                            {t('fa.pending.release')}
                          </button>
                        )}
                      </td>
                    )}
                  </tr>
                );
              })}
            </tbody>
          </table>
        )}
        {releasing !== undefined && (
          <fieldset>
            <legend>{t('fa.pending.releaseTitle', { number: releasing.invoiceNumber, item: releasing.variantName })}</legend>
            <label className="stacked">
              {t('fa.doc.reason')}
              <input className="cell-input" value={reason} maxLength={500} onChange={(e) => setReason(e.target.value)} />
            </label>
            <p className="muted small">{t('fa.pending.releaseHelp')}</p>
            <div className="actions">
              <button type="button" className="btn ghost" onClick={() => setReleasing(undefined)}>
                {t('common.cancel')}
              </button>
              <button type="button" className="btn danger" disabled={busy || reason.trim() === ''} onClick={() => void release(releasing)}>
                {t('fa.pending.release')}
              </button>
            </div>
          </fieldset>
        )}
        {canCreate && chosen.size > 0 && (
          <fieldset>
            <legend>{t('fa.pending.generateTitle', { count: chosen.size })}</legend>
            <div className="cols3">
              <label className="stacked">
                {t('fa.doc.documentDate')}
                <DateInput value={date} onChange={setDate} aria-label={t('fa.doc.documentDate')} />
                <span className="muted small">{t('fa.pending.dateHelp')}</span>
              </label>
            </div>
            <label className="check inline">
              <input type="checkbox" checked={commission} onChange={(e) => setCommission(e.target.checked)} />
              {t('fa.intake.commission')}
            </label>
            <div className="actions">
              <button type="button" className="btn primary" disabled={busy || invalid} onClick={() => void generate()}>
                {t('fa.pending.generate')}
              </button>
            </div>
          </fieldset>
        )}
        <ErrorBanner message={error} />
      </section>
      <GroupInvoiceMatches />
    </div>
  );
}
