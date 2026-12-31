import { useState } from 'react';
import { useOutletContext, useSearchParams } from 'react-router';
import type { CurrentUser } from '../api/session';
import { t, type TextKey } from '../i18n';
import { isoToRo, roToIso } from '../partners/partnerModel';
import {
  ApprovalStatus,
  approvalLabel,
  documentKeys,
  documentsApi,
  documentTypes,
  DocumentStatus,
  searchReceivers,
  splitLine,
  statusLabel,
  toLinesBody,
  useMovementReasons,
  useReceiverLocations,
  useTransferDestinations,
  useStockDocument,
  useStockDocuments,
  type EditorLine,
  type StockDocument,
} from './documentsApi';
import { useWarehouses } from './inventoryApi';
import { VariantPicker } from './LotPickers';
import { EmployeePicker } from './CountPickers';
import { DateInput } from '../components/DateInput';
import { LoadError } from '../components/LoadError';
import { savedOption, withSaved, type SavedOption } from '../components/savedOption';
import { todayIso } from '../format/date';
import { useDraftGuard } from '../components/useDraftGuard';
import { useToastAction, useToastDocumentAction } from '../components/useServerAction';
import { useStockRights } from './stockRights';

/**
 * Stocuri › Documente (02.05, S2 3.3–3.9, 11; machetele s2-01, s2-03, s2-04): lista documentelor de tipurile date (note de predare, incarcari si
 * descarcari, bonuri de consum, custodie, note de predare produse) si documentul cu liniile lui; ciorna se salveaza si se valideaza, descarcarea
 * peste prag se aproba (patru ochi), documentul validat se storneaza.
 */
export function StockDocumentsPage({ types, title }: { readonly types: readonly string[]; readonly title: TextKey }) {
  const user = useOutletContext<CurrentUser>();
  const [params, setParams] = useSearchParams();
  const [status, setStatus] = useState<number | undefined>();
  const list = useStockDocuments(types, status);
  const id = Number(params.get('id'));
  const selected = Number.isInteger(id) && id > 0 ? id : undefined;
  const can = useStockRights();
  const canCreate = (type: string) => {
    const info = documentTypes[type];
    return info !== undefined && info.systemOnly !== true && can(`${info.rights}.Edit`);
  };
  const creating = params.get('nou');

  return (
    <div className="page wide">
      <div className="crumb">
        {t('module.Inventory')} › {t('menu.stockDocuments')} › {t(title)}
      </div>
      <div className="head">
        <div>
          <h1>{t(title)}</h1>
        </div>
        <div className="actions">
          {types.filter(canCreate).map((type) => (
            <button key={type} type="button" className="btn primary" onClick={() => setParams({ nou: type })}>
              {t('inv.doc.new', { type: t(documentTypes[type]?.label ?? 'inv.doc.NI') })}
            </button>
          ))}
        </div>
      </div>
      <div className="split partners">
        <section className="card list-card" aria-label={t(title)}>
          <div className="chips-row" role="group" aria-label={t('inv.col.status')}>
            {[undefined, DocumentStatus.Draft, DocumentStatus.Validated, DocumentStatus.Reversed].map((value) => (
              <button
                key={value ?? 0}
                type="button"
                className={status === value ? 'chip on' : 'chip'}
                aria-pressed={status === value}
                onClick={() => setStatus(value)}
              >
                {value === undefined ? t('inv.filter.all') : t(statusLabel(value))}
              </button>
            ))}
          </div>
          {list.data === undefined &&
            (list.isError ? <LoadError message={list.error.message} onRetry={() => void list.refetch()} /> : <p role="status">{t('app.loading')}</p>)}
          {list.data !== undefined && list.data.length === 0 && <p className="muted">{t('inv.doc.empty')}</p>}
          {list.data !== undefined && list.data.length > 0 && (
            <table className="partner-list" aria-busy={list.isFetching}>
              <thead>
                <tr>
                  <th scope="col">{t('inv.doc.number')}</th>
                  <th scope="col">{t('inv.col.warehouse')}</th>
                  <th scope="col">{t('inv.col.status')}</th>
                </tr>
              </thead>
              <tbody>
                {list.data.map((d) => (
                  <tr key={d.id} className={d.id === selected ? 'current' : ''} onClick={() => setParams({ id: String(d.id) })}>
                    <td>
                      <button
                        type="button"
                        className="row-link"
                        onClick={(e) => {
                          e.stopPropagation();
                          setParams({ id: String(d.id) });
                        }}
                      >
                        {`${d.documentType} ${d.number ?? t('inv.doc.draftNumber')}`}
                      </button>
                      <div className="muted small">{[isoToRo(d.documentDate), d.reasonName].filter(Boolean).join(' · ')}</div>
                    </td>
                    <td className="small">{[d.fromWarehouseCode, d.toWarehouseCode].filter(Boolean).join(' → ')}</td>
                    <td>
                      <span className={d.status === DocumentStatus.Validated ? 'pill ok' : d.status === DocumentStatus.Draft ? 'pill warn' : 'pill off'}>
                        {t(statusLabel(d.status))}
                      </span>
                      {approvalLabel(d.approvalStatus) !== undefined && (
                        <div className="muted small">{t(approvalLabel(d.approvalStatus) ?? 'inv.approval.pending')}</div>
                      )}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          )}
        </section>
        <section className="card detail-card">
          {creating !== null && canCreate(creating) ? (
            <DocumentEditor key={`new-${creating}`} type={creating} document={undefined} user={user} onSaved={(saved) => setParams({ id: String(saved) })} />
          ) : selected === undefined ? (
            <p className="muted empty-detail">{t('inv.doc.select')}</p>
          ) : (
            <DocumentPanel key={selected} id={selected} user={user} onChanged={(next) => setParams({ id: String(next) })} />
          )}
        </section>
      </div>
    </div>
  );
}

function DocumentPanel({ id, user, onChanged }: { readonly id: number; readonly user: CurrentUser; readonly onChanged: (id: number) => void }) {
  const document = useStockDocument(id);
  if (document.data === undefined) {
    return document.isError ? <LoadError message={document.error.message} onRetry={() => void document.refetch()} /> : <p role="status">{t('app.loading')}</p>;
  }
  return <DocumentEditor key={document.data.rowVersion} type={document.data.documentType} document={document.data} user={user} onSaved={onChanged} />;
}

function DocumentEditor({
  type,
  document,
  user,
  onSaved,
}: {
  readonly type: string;
  readonly document: StockDocument | undefined;
  readonly user: CurrentUser;
  readonly onSaved: (id: number) => void;
}) {
  const info = documentTypes[type] ?? { code: type, rights: 'LoadUnload', label: 'inv.doc.NI', from: false, to: true };
  const can = useStockRights();
  // Ciorna RC (recuperarile din casare, decizia D2) nu se editeaza si nu se anuleaza: gestionarul doar o valideaza, la data documentului.
  const pending = document === undefined || document.status === DocumentStatus.Draft;
  const draft = pending && info.systemOnly !== true && can(`${info.rights}.Edit`);
  const withLot = info.to && !info.from;
  const warehouses = useWarehouses('');
  const reasons = useMovementReasons();
  const [date, setDate] = useState(document === undefined ? isoToRo(todayIso()) : isoToRo(document.documentDate));
  const [from, setFrom] = useState(document?.fromWarehouseId == null ? '' : String(document.fromWarehouseId));
  const [to, setTo] = useState(document?.toWarehouseId == null ? '' : String(document.toWarehouseId));
  const [reason, setReason] = useState(document?.reasonId == null ? '' : String(document.reasonId));
  const [notes, setNotes] = useState(document?.notes ?? '');
  const [lines, setLines] = useState<EditorLine[]>(() =>
    (document?.lines ?? []).map((l) => ({
      itemVariantId: l.itemVariantId,
      label: `${l.variantCode} · ${l.itemName}`,
      qty: l.qty.replace('.', ','),
      unitCost: (l.unitCost ?? '').replace('.', ','),
      lotCode: l.lotCode ?? '',
      expiry: l.expiryDate ?? '',
      confirmNewExpiry: l.confirmNewExpiry,
      employee: l.employeeId == null ? null : { id: l.employeeId, name: l.employeeName ?? String(l.employeeId) },
      locationId: l.locationId == null ? '' : String(l.locationId),
      savedLocation: savedOption(l.locationId, l.locationName),
      inventoryObject: l.isInventoryObject === true,
    })),
  );
  // Primitorii si locatiile vin prin Stocuri, cu dreptul bonului: gestionarul nu are drepturile Nucleului (M6.2).
  const receiverLocations = useReceiverLocations(info.receivers === true && draft);
  const locations = (receiverLocations.data ?? []).map((x) => ({ id: x.id, label: `${x.code} · ${x.name}` }));
  // Predarea cere drept numai pe gestiunea din care iese marfa: cea care primeste se alege din toate gestiunile firmei (S1 3.7).
  const destinations = useTransferDestinations(type === 'NP' && draft);
  const [rejectNote, setRejectNote] = useState('');
  // Validarea, aprobarea si stornarea lucreaza pe versiunea salvata: cu modificari nesalvate, intai „Salvează”.
  const values = [date, from, to, reason, notes, lines];
  const snapshot = JSON.stringify(values);
  const [initial] = useState(snapshot);
  const dirty = snapshot !== initial;
  const guard = useDraftGuard(draft ? values : null);

  const eligible = (warehouses.data?.warehouses ?? [])
    .filter((w) => w.isActive && w.kind !== 3 && (info.custody === true ? w.kind === 4 : w.kind !== 4 || type === 'NP'))
    .map((w) => ({ id: w.id, label: `${w.code} · ${w.name}` }));
  const fromOptions = withSaved(eligible, savedOption(document?.fromWarehouseId, document?.fromWarehouseCode));
  const toOptions = withSaved(
    type === 'NP' ? (destinations.data ?? []).map((w) => ({ id: w.id, label: `${w.code} · ${w.name}` })) : eligible,
    savedOption(document?.toWarehouseId, document?.toWarehouseCode),
  );
  const reasonOptions = withSaved(
    (reasons.data ?? []).filter((r) => r.direction === info.reason && r.isActive).map((r) => ({ id: r.id, label: r.name })),
    savedOption(document?.reasonId, document?.reasonName),
  );
  const saving = useToastAction(documentKeys.all);
  const action = useToastDocumentAction(documentKeys.all);
  const done = (saved: { id: number }) => {
    guard.markClean();
    onSaved(saved.id);
  };
  const run = (work: () => Promise<{ id: number }>) => action.run(work, 'common.saved', done);
  const save = () =>
    saving.run(
      () =>
        documentsApi.save({
          id: document?.id ?? null,
          documentType: type,
          documentDate: roToIso(date) ?? '',
          accountingDate: null,
          fromDepotId: null,
          fromWarehouseId: info.from && from !== '' ? Number(from) : null,
          toDepotId: null,
          toWarehouseId: info.to && to !== '' ? Number(to) : null,
          reasonId: info.reason !== undefined && reason !== '' ? Number(reason) : null,
          partnerId: null,
          costCenterId: null,
          projectId: null,
          employeeId: null,
          notes: notes.trim() === '' ? null : notes.trim(),
          lines: toLinesBody(lines),
          rowVersion: document?.rowVersion ?? null,
        }),
      'common.saved',
      done,
    );
  const canReverse = user.permissions.includes('Inv.Document.Reverse');
  const canApprove = user.permissions.includes('Inv.LoadUnload.Approve');

  return (
    <div className="node-form">
      <h2 className="form-title">
        {document === undefined ? t('inv.doc.new', { type: t(info.label) }) : `${type} ${document.number ?? t('inv.doc.draftNumber')}`}{' '}
        {document !== undefined && <span className="pill">{t(statusLabel(document.status))}</span>}
      </h2>
      {document?.isReversal === true && <div className="banner dashed">{t('inv.doc.isReversal')}</div>}
      {document !== undefined && document.approvalStatus !== ApprovalStatus.None && (
        <div className="banner warn">
          {t(approvalLabel(document.approvalStatus) ?? 'inv.approval.pending')}
          {document.approvalNote ? ` · ${document.approvalNote}` : ''}
        </div>
      )}
      {draft && warehouses.data === undefined && warehouses.isError && (
        <LoadError message={warehouses.error.message} onRetry={() => void warehouses.refetch()} />
      )}
      {draft && destinations.data === undefined && destinations.isError && (
        <LoadError message={destinations.error.message} onRetry={() => void destinations.refetch()} />
      )}
      {draft && info.reason !== undefined && reasons.data === undefined && reasons.isError && (
        <LoadError message={reasons.error.message} onRetry={() => void reasons.refetch()} />
      )}
      {draft && receiverLocations.data === undefined && receiverLocations.isError && (
        <LoadError message={receiverLocations.error.message} onRetry={() => void receiverLocations.refetch()} />
      )}
      <fieldset className="form-body plain" disabled={!draft}>
        <div className="grid g3">
          <label className="field">
            <span className="label">{t('inv.doc.date')}</span>
            <DateInput format="ro" required value={date} onChange={setDate} />
          </label>
          {info.from && (
            <label className="field">
              <span className="label">{t(type === 'NP' ? 'inv.doc.fromWarehouse' : 'inv.col.warehouse')}</span>
              <select className="cell-input" value={from} onChange={(e) => setFrom(e.target.value)}>
                <option value="">{t('common.none')}</option>
                <Options items={fromOptions} />
              </select>
            </label>
          )}
          {info.to && (
            <label className="field">
              <span className="label">{t(type === 'NP' ? 'inv.doc.toWarehouse' : 'inv.col.warehouse')}</span>
              <select className="cell-input" value={to} onChange={(e) => setTo(e.target.value)}>
                <option value="">{t('common.none')}</option>
                <Options items={toOptions} />
              </select>
            </label>
          )}
          {info.reason !== undefined && (
            <label className="field">
              <span className="label">{t('inv.doc.reason')}</span>
              <select className="cell-input" value={reason} onChange={(e) => setReason(e.target.value)}>
                <option value="">{t('common.none')}</option>
                <Options items={reasonOptions} />
              </select>
            </label>
          )}
          <label className="field span2">
            <span className="label">{t('inv.handover.notes')}</span>
            <input className="cell-input" value={notes} onChange={(e) => setNotes(e.target.value)} />
          </label>
        </div>
        {info.costCenter === true && <p className="muted small">{t('inv.doc.costCenterHint')}</p>}
        {withLot && <p className="muted small">{t('inv.doc.lotHint')}</p>}
        {info.receivers === true && <p className="muted small">{t('inv.doc.receiverHint')}</p>}
        <table className="inline-table report-table doc-lines">
          <thead>
            <tr>
              <th scope="col">{t('inv.item.variant')}</th>
              <th scope="col" className="num">
                {t('inv.doc.qty')}
              </th>
              {info.unitCost !== undefined && (
                <th scope="col" className="num">
                  {t('inv.doc.unitCost')}
                </th>
              )}
              {withLot && <th scope="col">{t('inv.doc.lot')}</th>}
              {withLot && <th scope="col">{t('inv.doc.bbd')}</th>}
              {info.receivers === true && <th scope="col">{t('inv.doc.receiver')}</th>}
              {info.receivers === true && <th scope="col">{t('inv.doc.receiverLocation')}</th>}
              {!draft && (
                <th scope="col" className="num">
                  {t('inv.doc.cost')}
                </th>
              )}
              {draft && (
                <th scope="col">
                  <span className="sr-only">{t('inv.depots.remove')}</span>
                </th>
              )}
            </tr>
          </thead>
          <tbody>
            {lines.map((line, index) => (
              <tr key={`${line.itemVariantId}-${index}`}>
                <td>{line.label}</td>
                <td className="num">
                  <input
                    className="cell-input num"
                    value={line.qty}
                    aria-label={t('inv.doc.qty')}
                    onChange={(e) => setLines(lines.map((l, i) => (i === index ? { ...l, qty: e.target.value } : l)))}
                  />
                </td>
                {info.unitCost !== undefined && (
                  <td className="num">
                    <input
                      className="cell-input num"
                      value={line.unitCost}
                      aria-label={t('inv.doc.unitCost')}
                      onChange={(e) => setLines(lines.map((l, i) => (i === index ? { ...l, unitCost: e.target.value } : l)))}
                    />
                  </td>
                )}
                {withLot && (
                  <td className="lot">
                    <input
                      className="cell-input"
                      maxLength={40}
                      value={line.lotCode}
                      aria-label={t('inv.doc.lot')}
                      onChange={(e) => setLines(lines.map((l, i) => (i === index ? { ...l, lotCode: e.target.value } : l)))}
                    />
                    {draft && line.lotCode.trim() !== '' && (
                      <label className="check small">
                        <input
                          type="checkbox"
                          checked={line.confirmNewExpiry}
                          onChange={(e) => setLines(lines.map((l, i) => (i === index ? { ...l, confirmNewExpiry: e.target.checked } : l)))}
                        />
                        {t('inv.doc.confirmExpiry')}
                      </label>
                    )}
                  </td>
                )}
                {withLot && (
                  <td className="date">
                    <DateInput
                      value={line.expiry}
                      aria-label={t('inv.doc.bbd')}
                      disabled={!draft}
                      onChange={(v) => setLines(lines.map((l, i) => (i === index ? { ...l, expiry: v } : l)))}
                    />
                  </td>
                )}
                {info.receivers === true && (
                  <td>
                    {line.inventoryObject === false ? (
                      '—'
                    ) : draft ? (
                      <EmployeePicker
                        value={line.employee ?? undefined}
                        placeholder={t('inv.doc.receiver')}
                        search={searchReceivers}
                        onChange={(e) => setLines(lines.map((l, i) => (i === index ? { ...l, employee: e ?? null } : l)))}
                      />
                    ) : (
                      (line.employee?.name ?? '—')
                    )}
                  </td>
                )}
                {info.receivers === true && (
                  <td>
                    {line.inventoryObject === false ? (
                      '—'
                    ) : draft ? (
                      <select
                        className="cell-input"
                        value={line.locationId ?? ''}
                        aria-label={t('inv.doc.receiverLocation')}
                        onChange={(e) => setLines(lines.map((l, i) => (i === index ? { ...l, locationId: e.target.value } : l)))}
                      >
                        <option value="">{t('common.none')}</option>
                        <Options items={withSaved(locations, line.savedLocation ?? null)} />
                      </select>
                    ) : (
                      (line.savedLocation?.label ?? '—')
                    )}
                  </td>
                )}
                {!draft && <td className="num">{document?.lines[index]?.costAmountPosted ?? ''}</td>}
                {draft && (
                  <td>
                    {info.receivers === true && line.inventoryObject !== false && (
                      <button type="button" className="btn ghost small" title={t('inv.doc.addReceiverHint')} onClick={() => setLines(splitLine(lines, index))}>
                        {t('inv.doc.addReceiver')}
                      </button>
                    )}
                    <button type="button" className="btn ghost small" onClick={() => setLines(lines.filter((_, i) => i !== index))}>
                      {t('inv.depots.remove')}
                    </button>
                  </td>
                )}
              </tr>
            ))}
          </tbody>
        </table>
        {draft && (
          <div className="chips-row report-filters">
            <VariantPicker
              value={undefined}
              onChange={(v) => {
                if (v !== undefined) {
                  setLines([...lines, { itemVariantId: v.id, label: v.label, qty: '1', unitCost: '', lotCode: '', expiry: '', confirmNewExpiry: false }]);
                }
              }}
            />
          </div>
        )}
      </fieldset>
      {info.systemOnly === true && <p className="banner info small">{t('inv.doc.rcHint')}</p>}
      <div className="form-footer">
        <span className="muted">{document?.totalCost == null ? '' : t('inv.doc.total', { amount: document.totalCost.replace('.', ',') })}</span>
        <div className="actions">
          {draft && (
            <button type="button" className="btn ghost" onClick={() => void save()}>
              {t('common.save')}
            </button>
          )}
          {draft && document !== undefined && (
            <button type="button" className="btn ghost" onClick={() => void run(() => documentsApi.cancel(document.id, document.rowVersion))}>
              {t('inv.doc.cancel')}
            </button>
          )}
          {pending && document !== undefined && can(`${info.rights}.Validate`) && (
            <button
              type="button"
              className="btn primary"
              disabled={dirty}
              title={dirty ? t('inv.doc.saveFirst') : undefined}
              onClick={() => void run(() => documentsApi.validate(document.id, document.rowVersion))}
            >
              {t('inv.doc.validate')}
            </button>
          )}
          {pending && document?.approvalStatus === ApprovalStatus.Pending && canApprove && (
            <>
              <input
                className="cell-input"
                placeholder={t('inv.doc.rejectNote')}
                aria-label={t('inv.doc.rejectNote')}
                value={rejectNote}
                onChange={(e) => setRejectNote(e.target.value)}
              />
              <button
                type="button"
                className="btn ghost"
                disabled={rejectNote.trim() === ''}
                onClick={() => void run(() => documentsApi.approve(document.id, false, rejectNote.trim(), document.rowVersion))}
              >
                {t('inv.doc.reject')}
              </button>
              <button type="button" className="btn primary" onClick={() => void run(() => documentsApi.approve(document.id, true, null, document.rowVersion))}>
                {t('inv.doc.approve')}
              </button>
            </>
          )}
          {document?.status === DocumentStatus.Validated && !document.isReversal && canReverse && info.systemOnly !== true && (
            <button type="button" className="btn ghost" onClick={() => void run(() => documentsApi.reverse(document.id, document.rowVersion))}>
              {t('inv.doc.reverse')}
            </button>
          )}
        </div>
      </div>
    </div>
  );
}

function Options({ items }: { readonly items: readonly SavedOption[] }) {
  return items.map((x) => (
    <option key={x.id} value={x.id}>
      {x.label}
    </option>
  ));
}
