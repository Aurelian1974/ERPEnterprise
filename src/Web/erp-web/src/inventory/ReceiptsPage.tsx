import { useState } from 'react';
import { useQueryClient } from '@tanstack/react-query';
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
import { useMergedDraft } from '../components/useMergedDraft';
import { useRereadOnRefusal } from '../components/useRereadOnRefusal';
import { useToastAction, useToastDocumentAction } from '../components/useServerAction';
import { useStockRights } from './stockRights';
import { decimalForApi } from '../format/typedNumber';
import { decimalText } from '../format/money';

/**
 * Stocuri › De primit (02.05, S2 3.4, 4.3; macheta s2-02): expeditiile in tranzit din si spre gestiunile permise; nota de primire cu cantitatile
 * trimise si primite si rezolvarea fiecarei diferente (ramane in tranzit, retur, lipsa imputabila sau nu, plus). Primeste numai cine are drept
 * pe gestiunea care primeste (`canReceive`, de la server); cine a predat vede starea expeditiei.
 */
export function ReceiptsPage() {
  const [openOnly, setOpenOnly] = useState(true);
  const shipments = useTransitShipments(openOnly);
  const [receiptId, setReceiptId] = useState<number | undefined>();
  // Nota nouă ia locul celei deschise, deci întreabă de cantitățile nesalvate din ea.
  const { run: receive } = useToastDocumentAction(documentKeys.all, documentKeys.shipments);
  // Refuzul „Primește”: un coleg a lucrat pe expediție, iar rândul ei arată starea de acum („Primește”, „Continuă nota” sau nimic).
  const write = useRereadOnRefusal(documentKeys.shipments);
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
                      {s.draftReceiptId == null && (s.status === 1 || s.status === 2) && s.canReceive && (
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
  return <ReceiptEditor receipt={receipt.data} onCancelled={onCancelled} />;
}

interface ReceivedRow {
  readonly received: string;
  readonly resolution: number | null;
}

function ReceiptEditor({ receipt, onCancelled }: { readonly receipt: StockDocument; readonly onCancelled: () => void }) {
  const can = useStockRights();
  const pending = receipt.status === DocumentStatus.Draft;
  const draft = pending && can('Transfer.Edit');
  const canValidate = pending && can('Transfer.Validate');
  // Pe linie, ca nota să țină ce s-a scris la orice recitire, și la cea sosită după o eroare.
  const read: Readonly<Record<number, ReceivedRow>> = Object.fromEntries(
    receipt.lines.map((l) => [l.id, { received: (l.receivedQtyBase ?? l.qtyBase).replace('.', ','), resolution: l.differenceResolution ?? null }]),
  );
  const form = useMergedDraft(read, receipt.rowVersion, undefined, draft);
  const rowOf = (line: StockDocument['lines'][number]): ReceivedRow => form.draft[line.id] ?? { received: decimalText(line.qtyBase), resolution: null };
  const { run } = useToastAction(['inventory']);
  const write = useRereadOnRefusal(documentKeys.shipments, documentKeys.detail(receipt.id));
  const save = async () => {
    const lines = receipt.lines.map((line) => {
      const { received, resolution } = rowOf(line);
      return { lineId: line.id, receivedQtyBase: decimalForApi(received), resolution };
    });
    const saved = await write(() => documentsApi.saveReceipt(receipt.id, lines, form.version ?? receipt.rowVersion));
    form.saved(form.draft, saved.rowVersion);
    return saved;
  };
  // Pleacă de la nota salvată; refuzată, fiindcă un coleg a salvat cantitățile, a doua încercare pleacă de la versiunea lui.
  const cancel = () => {
    const version = form.reset() ?? receipt.rowVersion;
    return write(() => documentsApi.cancel(receipt.id, version));
  };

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
          {receipt.lines.map((line) => {
            const row = rowOf(line);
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
                    onChange={(e) => form.set({ [line.id]: { ...row, received: e.target.value } })}
                  />
                </td>
                <td>
                  {difference === 'shortage' || difference === 'surplus' ? (
                    <select
                      className="cell-input"
                      value={row.resolution ?? ''}
                      disabled={!draft}
                      aria-label={t('inv.receipts.resolution')}
                      onChange={(e) => form.set({ [line.id]: { ...row, resolution: e.target.value === '' ? null : Number(e.target.value) } })}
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
      {(draft || canValidate) && (
        <div className="form-footer">
          <span className="muted">{t('inv.receipts.hint')}</span>
          <div className="actions">
            {draft && (
              <>
                <button type="button" className="btn ghost" onClick={() => void run(cancel, 'inv.receipts.cancelled', onCancelled, 'form')}>
                  {t('inv.doc.cancel')}
                </button>
                <button type="button" className="btn ghost" onClick={() => void run(save, 'common.saved')}>
                  {t('common.save')}
                </button>
              </>
            )}
            {canValidate && (
              <button
                type="button"
                className="btn primary"
                onClick={() =>
                  void run(async () => {
                    const saved = draft ? await save() : receipt;
                    // Cantitățile sunt salvate și dacă validarea e refuzată: a doua încercare pleacă de la versiunea lor.
                    await write(() => documentsApi.validate(receipt.id, saved.rowVersion));
                  }, 'common.saved')
                }
              >
                {t('inv.doc.validate')}
              </button>
            )}
          </div>
        </div>
      )}
    </div>
  );
}
