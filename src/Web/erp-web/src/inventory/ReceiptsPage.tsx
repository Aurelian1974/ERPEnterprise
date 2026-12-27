import { useState } from 'react';
import { useQueryClient, type QueryKey } from '@tanstack/react-query';
import { t } from '../i18n';
import { isoToRo } from '../partners/partnerModel';
import {
  DocumentStatus,
  documentKeys,
  documentsApi,
  receiptDifference,
  resolutions,
  shipmentStatusLabel,
  statusLabel,
  useStockDocument,
  useTransitShipments,
  type StockDocument,
} from './documentsApi';
import { LoadError } from '../components/LoadError';
import { todayIso } from '../format/date';
import { unsavedChanges } from '../components/UnsavedChanges';
import { useDraftGuard } from '../components/useDraftGuard';
import { useToastAction, useToastDocumentAction } from '../components/useServerAction';
import { decimalForApi } from '../format/typedNumber';
import { decimalText } from '../format/money';

/**
 * Refuzul spune de obicei că un coleg a lucrat pe expediție între timp: lista se recitește, ca rândul ei să arate starea de acum („Primește”,
 * „Continuă nota” sau nimic). `alsoReread`: ce mai trebuie recitit după refuz.
 */
function useShipmentWrite() {
  const queryClient = useQueryClient();
  return async <R,>(write: () => Promise<R>, ...alsoReread: readonly QueryKey[]): Promise<R> => {
    try {
      return await write();
    } catch (e) {
      for (const queryKey of [documentKeys.shipments, ...alsoReread]) {
        await queryClient.invalidateQueries({ queryKey });
      }
      throw e;
    }
  };
}

/**
 * Stocuri › De primit (02.05, S2 3.4, 4.3; macheta s2-02): expeditiile in tranzit spre gestiunile permise; nota de primire cu cantitatile
 * trimise si primite si rezolvarea fiecarei diferente (ramane in tranzit, retur, lipsa imputabila sau nu, plus).
 */
export function ReceiptsPage() {
  const [openOnly, setOpenOnly] = useState(true);
  const shipments = useTransitShipments(openOnly);
  const [receiptId, setReceiptId] = useState<number | undefined>();
  // Nota nouă ia locul celei deschise, deci întreabă de cantitățile nesalvate din ea.
  const { run: receive } = useToastDocumentAction(documentKeys.all, documentKeys.shipments);
  const write = useShipmentWrite();
  const queryClient = useQueryClient();
  const reopen = (id: number) => {
    if (id !== receiptId) {
      unsavedChanges.whenDiscarded(() => {
        setReceiptId(id);
        // Nota poate să nu mai fie ciornă: rândul arată aceeași stare ca fișa.
        void queryClient.invalidateQueries({ queryKey: documentKeys.shipments });
      }, 'form');
    }
  };

  return (
    <div className="page wide">
      <div className="crumb">
        {t('module.Inventory')} › {t('menu.stockDocuments')} › {t('menu.receipts')}
      </div>
      <div className="head">
        <div>
          <h1>{t('menu.receipts')}</h1>
          <div className="sub2">{t('inv.receipts.subtitle')}</div>
        </div>
      </div>
      <div className="split partners">
        <section className="card list-card" aria-label={t('menu.receipts')}>
          <label className="check">
            <input type="checkbox" checked={openOnly} onChange={(e) => setOpenOnly(e.target.checked)} /> {t('inv.receipts.openOnly')}
          </label>
          {shipments.data === undefined &&
            (shipments.isError ? (
              <LoadError message={shipments.error.message} onRetry={() => void shipments.refetch()} />
            ) : (
              <p role="status">{t('app.loading')}</p>
            ))}
          {shipments.data?.length === 0 && <p className="muted">{t('inv.receipts.empty')}</p>}
          {shipments.data !== undefined && shipments.data.length > 0 && (
            <table className="partner-list">
              <thead>
                <tr>
                  <th scope="col">{t('inv.doc.NP')}</th>
                  <th scope="col">{t('inv.col.warehouse')}</th>
                  <th scope="col">{t('inv.col.status')}</th>
                </tr>
              </thead>
              <tbody>
                {shipments.data.map((s) => (
                  <tr key={s.id}>
                    <td>
                      {s.npNumber ?? s.npDocumentId}
                      <div className="muted small">{`${isoToRo(s.shippedDate)} · ${t('inv.receipts.age', { days: s.ageDays })}`}</div>
                    </td>
                    <td className="small">{`${s.fromWarehouseCode} → ${s.toWarehouseCode}`}</td>
                    <td>
                      <span className="pill">{t(shipmentStatusLabel(s.status))}</span>{' '}
                      {s.draftReceiptId != null && (
                        <button type="button" className="btn ghost small" onClick={() => reopen(s.draftReceiptId as number)}>
                          {t('inv.receipts.continue')}
                        </button>
                      )}
                      {s.draftReceiptId == null && (s.status === 1 || s.status === 2) && (
                        <button
                          type="button"
                          className="btn ghost small"
                          onClick={() =>
                            void receive(
                              () => write(() => documentsApi.createReceipt(s.id, todayIso())),
                              'common.saved',
                              (created) => setReceiptId(created.id),
                            )
                          }
                        >
                          {t('inv.receipts.receive')}
                        </button>
                      )}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          )}
        </section>
        <section className="card detail-card">
          {receiptId === undefined ? (
            <p className="muted empty-detail">{t('inv.receipts.select')}</p>
          ) : (
            <ReceiptPanel key={receiptId} id={receiptId} onCancelled={() => setReceiptId(undefined)} />
          )}
        </section>
      </div>
    </div>
  );
}

function ReceiptPanel({ id, onCancelled }: { readonly id: number; readonly onCancelled: () => void }) {
  const receipt = useStockDocument(id);
  if (receipt.data === undefined) {
    return receipt.isError ? <LoadError message={receipt.error.message} onRetry={() => void receipt.refetch()} /> : <p role="status">{t('app.loading')}</p>;
  }
  return <ReceiptEditor key={receipt.data.rowVersion} receipt={receipt.data} onCancelled={onCancelled} />;
}

function ReceiptEditor({ receipt, onCancelled }: { readonly receipt: StockDocument; readonly onCancelled: () => void }) {
  const draft = receipt.status === DocumentStatus.Draft;
  const [rows, setRows] = useState(() =>
    receipt.lines.map((l) => ({
      lineId: l.id,
      received: (l.receivedQtyBase ?? l.qtyBase).replace('.', ','),
      resolution: l.differenceResolution ?? null,
    })),
  );
  const guard = useDraftGuard(draft ? rows : null);
  const { run } = useToastAction(['inventory']);
  const write = useShipmentWrite();
  const body = () => rows.map((r) => ({ lineId: r.lineId, receivedQtyBase: decimalForApi(r.received), resolution: r.resolution }));
  const save = () => write(() => documentsApi.saveReceipt(receipt.id, body(), receipt.rowVersion));

  return (
    <div className="node-form">
      <h2 className="form-title">
        {`NR ${receipt.number ?? t('inv.doc.draftNumber')}`} <span className="pill">{t(statusLabel(receipt.status))}</span>
      </h2>
      <table className="inline-table">
        <thead>
          <tr>
            <th scope="col">{t('inv.item.variant')}</th>
            <th scope="col">{t('inv.receipts.sent')}</th>
            <th scope="col">{t('inv.receipts.received')}</th>
            <th scope="col">{t('inv.receipts.resolution')}</th>
          </tr>
        </thead>
        <tbody>
          {receipt.lines.map((line, index) => {
            const row = rows[index] ?? { lineId: line.id, received: decimalText(line.qtyBase), resolution: null };
            const difference = receiptDifference(line.qtyBase, row.received);
            return (
              <tr key={line.id}>
                <td>{`${line.variantCode} · ${line.itemName}`}</td>
                <td className="num">{line.qtyBase.replace('.', ',')}</td>
                <td>
                  <input
                    className="cell-input num"
                    value={row.received}
                    disabled={!draft}
                    aria-invalid={difference === 'invalid'}
                    aria-label={t('inv.receipts.received')}
                    onChange={(e) => setRows(rows.map((r, i) => (i === index ? { ...r, received: e.target.value } : r)))}
                  />
                </td>
                <td>
                  {difference === 'shortage' || difference === 'surplus' ? (
                    <select
                      className="cell-input"
                      value={row.resolution ?? ''}
                      disabled={!draft}
                      aria-label={t('inv.receipts.resolution')}
                      onChange={(e) =>
                        setRows(rows.map((r, i) => (i === index ? { ...r, resolution: e.target.value === '' ? null : Number(e.target.value) } : r)))
                      }
                    >
                      <option value="">{t('inv.receipts.choose')}</option>
                      {resolutions
                        .filter((o) => o.forShortage === (difference === 'shortage'))
                        .map((o) => (
                          <option key={o.value} value={o.value}>
                            {t(o.label)}
                          </option>
                        ))}
                    </select>
                  ) : (
                    <span className="muted small">{t('inv.receipts.noDifference')}</span>
                  )}
                </td>
              </tr>
            );
          })}
        </tbody>
      </table>
      {draft && (
        <div className="form-footer">
          <span className="muted">{t('inv.receipts.hint')}</span>
          <div className="actions">
            <button
              type="button"
              className="btn ghost"
              onClick={() => void run(() => write(() => documentsApi.cancel(receipt.id, receipt.rowVersion)), 'inv.receipts.cancelled', onCancelled, 'form')}
            >
              {t('inv.doc.cancel')}
            </button>
            <button type="button" className="btn ghost" onClick={() => void run(save, 'common.saved', guard.markClean)}>
              {t('common.save')}
            </button>
            <button
              type="button"
              className="btn primary"
              onClick={() =>
                void run(
                  async () => {
                    const saved = await save();
                    // Cantitățile sunt salvate și la refuz: fără nota recitită, a doua încercare ar pleca de la versiunea de dinainte.
                    await write(() => documentsApi.validate(receipt.id, saved.rowVersion), documentKeys.detail(receipt.id));
                  },
                  'common.saved',
                  guard.markClean,
                )
              }
            >
              {t('inv.doc.validate')}
            </button>
          </div>
        </div>
      )}
    </div>
  );
}
