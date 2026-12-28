import { useState } from 'react';
import { X } from 'lucide-react';
import { t } from '../i18n';
import { isoToRo } from '../partners/partnerModel';
import { VariantPicker, WarehouseSelect } from './LotPickers';
import { quantityForApi, quantityForInput, useWarehouses } from './inventoryApi';
import { lotKeys, lotsApi, qtyToRo, useLotChange, useLotChanges, useLots, type LotChange } from './lotsApi';
import { valuationStatusLabel, ValuationStatus } from './valuationApi';
import { DateInput } from '../components/DateInput';
import { LoadError } from '../components/LoadError';
import { savedOption } from '../components/savedOption';
import { todayIso } from '../format/date';
import { useDraftGuard } from '../components/useDraftGuard';
import { NEW_MODE, useGuardedSelection } from '../components/useGuardedSelection';
import { useToastAction, useToastDocumentAction } from '../components/useServerAction';
import { useStockRights } from './stockRights';

interface LineDraft {
  readonly itemVariantId: number;
  readonly variantLabel: string;
  readonly fromLotId: number | undefined;
  readonly toLotId: number | undefined;
  readonly newLotCode: string;
  readonly newExpiryDate: string;
  readonly qty: string;
}

/** O linie SL e completa cand are lotul sursa, destinatia (lot existent diferit sau cod nou) si cantitatea pozitiva. */
export function lineComplete(l: Pick<LineDraft, 'fromLotId' | 'toLotId' | 'newLotCode' | 'qty'>): boolean {
  const qty = Number(quantityForApi(l.qty) ?? '0');
  const target = l.toLotId !== undefined ? l.toLotId !== l.fromLotId : l.newLotCode.trim() !== '';
  return l.fromLotId !== undefined && target && qty > 0;
}

/**
 * Stocuri › Stoc › Schimbarea lotului (02.05, S4 3.7): documentul SL muta cantitatea de pe un lot pe altul in aceeasi gestiune (corectarea lotului
 * NEIDENTIFICAT dupa un bon POS sau a unei etichete gresite), la cost si fara nota contabila.
 */
export function LotChangesPage() {
  const list = useLotChanges();
  // Nicio fișă deschisă implicit: lista de chei e goală.
  const { selected, select, set: setSelected } = useGuardedSelection<number, 'new'>([], NEW_MODE);
  const can = useStockRights();
  return (
    <div className="page wide">
      <div className="crumb">
        {t('module.Inventory')} › {t('menu.stock')} › {t('menu.lotChanges')}
      </div>
      <div className="head">
        <div>
          <h1>{t('menu.lotChanges')}</h1>
          <div className="sub2">{t('inv.sl.subtitle')}</div>
        </div>
        {can('LotChange.Edit') && (
          <button type="button" className="btn primary" onClick={() => void select('new')}>
            {t('inv.sl.new')}
          </button>
        )}
      </div>
      <div className="split partners">
        <section className="card list-card" aria-label={t('menu.lotChanges')}>
          {list.data === undefined && list.isError && <LoadError message={list.error.message} onRetry={() => void list.refetch()} />}
          {list.data?.length === 0 && <p className="muted">{t('inv.sl.empty')}</p>}
          <table className="partner-list">
            <tbody>
              {(list.data ?? []).map((d) => (
                <tr key={d.id} className={selected === d.id ? 'selected' : undefined} onClick={() => void select(d.id)}>
                  <td>
                    {`SL ${d.number ?? t('inv.doc.draftNumber')}`} <span className="pill">{t(valuationStatusLabel(d.status))}</span>
                    <div className="muted small">{`${d.warehouseCode} · ${isoToRo(d.documentDate)} · ${t('inv.mp.lines', { count: d.lineCount })}`}</div>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </section>
        <section className="card detail-card">
          {selected === undefined && <p className="muted empty-detail">{t('inv.sl.select')}</p>}
          {selected === 'new' && <LotChangeEditor key="new" document={undefined} onSaved={setSelected} />}
          {typeof selected === 'number' && <LotChangePanel key={selected} id={selected} onSaved={setSelected} />}
        </section>
      </div>
    </div>
  );
}

function LotChangePanel({ id, onSaved }: { readonly id: number; readonly onSaved: (id: number) => void }) {
  const document = useLotChange(id);
  if (document.data === undefined) {
    return document.isError ? <LoadError message={document.error.message} onRetry={() => void document.refetch()} /> : <p role="status">{t('app.loading')}</p>;
  }
  return <LotChangeEditor key={document.data.rowVersion} document={document.data} onSaved={onSaved} />;
}

function LotChangeEditor({ document, onSaved }: { readonly document: LotChange | undefined; readonly onSaved: (id: number) => void }) {
  const can = useStockRights();
  const pending = document === undefined || document.status === ValuationStatus.Draft;
  const draft = pending && can('LotChange.Edit');
  const canValidate = pending && can('LotChange.Validate');
  const [warehouse, setWarehouse] = useState<number | undefined>(document?.warehouseId);
  const [date, setDate] = useState(document?.documentDate ?? todayIso());
  const [notes, setNotes] = useState(document?.notes ?? '');
  const [lines, setLines] = useState<LineDraft[]>(() =>
    (document?.lines ?? []).map((l) => ({
      itemVariantId: l.itemVariantId,
      variantLabel: l.variantCode,
      fromLotId: l.fromLotId,
      toLotId: l.toLotId ?? undefined,
      newLotCode: l.newLotCode ?? '',
      newExpiryDate: l.newExpiryDate ?? '',
      qty: quantityForInput(l.qtyBase),
    })),
  );
  const update = (index: number, patch: Partial<LineDraft>) => setLines(lines.map((l, i) => (i === index ? { ...l, ...patch } : l)));
  /** Lotul e al unei gestiuni: la alta, alegerea veche nu mai e în listă, dar ar pleca nevăzută. */
  const changeWarehouse = (id: number | undefined) => {
    setWarehouse(id);
    setLines(lines.map((l) => ({ ...l, fromLotId: undefined, toLotId: undefined })));
  };
  const guard = useDraftGuard(draft ? [warehouse, date, notes, lines] : null);
  const saving = useToastAction(lotKeys.all);
  const action = useToastDocumentAction(lotKeys.all);
  const done = (saved: { id: number }) => {
    guard.markClean();
    onSaved(saved.id);
  };
  const save = () =>
    lotsApi.saveLotChange({
      id: document?.id ?? null,
      warehouseId: warehouse ?? 0,
      depotId: document?.depotId ?? null,
      documentDate: date,
      notes: notes.trim() === '' ? null : notes.trim(),
      lines: lines.map((l) => ({
        itemVariantId: l.itemVariantId,
        fromLotId: l.fromLotId ?? 0,
        toLotId: l.toLotId ?? null,
        newLotCode: l.toLotId === undefined ? l.newLotCode.trim() : null,
        newExpiryDate: l.toLotId === undefined && l.newExpiryDate !== '' ? l.newExpiryDate : null,
        qtyBase: quantityForApi(l.qty) ?? '',
      })),
      rowVersion: document?.rowVersion ?? null,
    });
  // Aceeași citire ca în lista de gestiuni: fără gestiune, salvarea rămâne dezactivată, deci eroarea ei se vede.
  const warehouses = useWarehouses('');
  const ready = warehouse !== undefined && lines.length > 0 && lines.every(lineComplete);

  return (
    <div className="node-form">
      <h2 className="form-title">
        {`SL ${document?.number ?? t('inv.doc.draftNumber')}`} <span className="pill">{t(valuationStatusLabel(document?.status ?? 1))}</span>
      </h2>
      {draft && warehouses.data === undefined && warehouses.isError && (
        <LoadError message={warehouses.error.message} onRetry={() => void warehouses.refetch()} />
      )}
      <fieldset className="form-body plain" disabled={!draft}>
        <div className="grid g3">
          <label className="field">
            <span className="label">{t('inv.col.warehouse')}</span>
            <WarehouseSelect
              value={warehouse}
              onChange={changeWarehouse}
              allowAll={false}
              saved={savedOption(document?.warehouseId, document?.warehouseCode)}
            />
          </label>
          <label className="field">
            <span className="label">{t('inv.doc.date')}</span>
            <DateInput value={date} onChange={setDate} />
          </label>
          <label className="field">
            <span className="label">{t('inv.sl.notes')}</span>
            <input className="cell-input" value={notes} onChange={(e) => setNotes(e.target.value)} />
          </label>
        </div>
      </fieldset>
      {draft ? (
        <>
          {lines.map((l, index) => (
            <LineEditor
              key={index}
              line={l}
              warehouse={warehouse}
              onChange={(patch) => update(index, patch)}
              onRemove={() => setLines(lines.filter((_, i) => i !== index))}
            />
          ))}
          <div className="chips-row">
            <span className="muted small">{t('inv.sl.addLine')}</span>
            <VariantPicker
              value={undefined}
              onChange={(v) => {
                if (v !== undefined) {
                  setLines([
                    ...lines,
                    { itemVariantId: v.id, variantLabel: v.label, fromLotId: undefined, toLotId: undefined, newLotCode: '', newExpiryDate: '', qty: '' },
                  ]);
                }
              }}
            />
          </div>
        </>
      ) : (
        <table className="inline-table">
          <thead>
            <tr>
              <th scope="col">{t('inv.item.variant')}</th>
              <th scope="col">{t('inv.sl.from')}</th>
              <th scope="col">{t('inv.sl.to')}</th>
              <th scope="col" className="num">
                {t('inv.serial.pieces')}
              </th>
            </tr>
          </thead>
          <tbody>
            {(document?.lines ?? []).map((l) => (
              <tr key={l.lineId}>
                <td>
                  <code>{l.variantCode}</code>
                </td>
                <td>{l.fromCku}</td>
                <td>{l.toCku ?? l.newLotCode ?? '—'}</td>
                <td className="num">{qtyToRo(l.qtyBase)}</td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
      {(draft || canValidate) && (
        <div className="form-footer">
          <span className="muted">{t('inv.sl.hint')}</span>
          <div className="actions">
            {draft && document !== undefined && (
              <button
                type="button"
                className="btn ghost"
                onClick={() => void action.run(() => lotsApi.cancelLotChange(document.id, document.rowVersion), 'common.saved', done)}
              >
                {t('inv.doc.cancel')}
              </button>
            )}
            {draft && (
              <button type="button" className="btn ghost" disabled={!ready} onClick={() => void saving.run(save, 'common.saved', done)}>
                {t('common.save')}
              </button>
            )}
            {canValidate && (
              <button
                type="button"
                className="btn primary"
                disabled={draft && !ready}
                onClick={() =>
                  void saving.run(
                    async () => {
                      const saved = draft || document === undefined ? await save() : document;
                      return lotsApi.validateLotChange(saved.id, saved.rowVersion);
                    },
                    'common.saved',
                    done,
                  )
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

function LineEditor({
  line,
  warehouse,
  onChange,
  onRemove,
}: {
  readonly line: LineDraft;
  readonly warehouse: number | undefined;
  readonly onChange: (patch: Partial<LineDraft>) => void;
  readonly onRemove: () => void;
}) {
  const lots = useLots(line.itemVariantId, warehouse, '');
  const rows = [...new Map((lots.data ?? []).filter((l) => warehouse === undefined || l.warehouseId === warehouse).map((l) => [l.lotId, l])).values()];
  const label = (l: (typeof rows)[number]) => `${l.lotCode}${l.isTechnical ? ` (${t('inv.lot.technical')})` : ''} · ${qtyToRo(l.qtyOnHand)}`;
  return (
    <div className="grid g4" aria-label={line.variantLabel}>
      {lots.data === undefined && lots.isError && <LoadError message={lots.error.message} onRetry={() => void lots.refetch()} />}
      <label className="field">
        <span className="label">{`${line.variantLabel} · ${t('inv.sl.from')}`}</span>
        <select
          className="cell-input"
          value={line.fromLotId ?? ''}
          onChange={(e) => onChange({ fromLotId: e.target.value === '' ? undefined : Number(e.target.value) })}
        >
          <option value="">{t('inv.sl.chooseLot')}</option>
          {rows.map((l) => (
            <option key={l.lotId} value={l.lotId}>
              {label(l)}
            </option>
          ))}
        </select>
      </label>
      <label className="field">
        <span className="label">{t('inv.sl.to')}</span>
        <select
          className="cell-input"
          value={line.toLotId ?? ''}
          onChange={(e) => onChange({ toLotId: e.target.value === '' ? undefined : Number(e.target.value) })}
        >
          <option value="">{t('inv.sl.newLot')}</option>
          {rows
            .filter((l) => l.lotId !== line.fromLotId)
            .map((l) => (
              <option key={l.lotId} value={l.lotId}>
                {label(l)}
              </option>
            ))}
        </select>
      </label>
      {line.toLotId === undefined ? (
        <label className="field">
          <span className="label">{t('inv.sl.newLotCode')}</span>
          <span className="picker">
            <input
              className="cell-input"
              aria-label={t('inv.sl.newLotCode')}
              value={line.newLotCode}
              onChange={(e) => onChange({ newLotCode: e.target.value })}
            />
            <DateInput aria-label={t('inv.lot.expiry')} value={line.newExpiryDate} onChange={(v) => onChange({ newExpiryDate: v })} />
          </span>
        </label>
      ) : (
        <span />
      )}
      <label className="field">
        <span className="label">{t('inv.serial.pieces')}</span>
        <span className="picker">
          <input className="cell-input num" aria-label={t('inv.serial.pieces')} value={line.qty} onChange={(e) => onChange({ qty: e.target.value })} />
          <button type="button" className="btn ghost" aria-label={t('inv.sl.removeLine')} onClick={onRemove}>
            <X size={14} aria-hidden="true" />
          </button>
        </span>
      </label>
    </div>
  );
}
