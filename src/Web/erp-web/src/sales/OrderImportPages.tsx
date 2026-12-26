import { useState } from 'react';
import { Link, useNavigate, useParams } from 'react-router';
import { useCurrentUser } from '../api/session';
import { fileToBase64 } from '../api/download';
import { ErrorBanner } from '../components/Field';
import { LoadError } from '../components/LoadError';
import { openRecord } from '../components/openRecord';
import { unsavedChanges } from '../components/UnsavedChanges';
import { useDraftGuard } from '../components/useDraftGuard';
import { t, type TextKey } from '../i18n';
import { PartnerPicker, VariantPicker } from '../inventory/LotPickers';
import { useRunner } from './DocumentParts';
import {
  IMPORT_FORMATS,
  ImportFormat,
  MATCH_PILL,
  MatchStatus,
  MessageStatus,
  ORDER_PILL,
  docLabel,
  docsApi,
  orderStatusKey,
  useImportProfiles,
  useOrderImport,
  useOrderImports,
  type ImportLine,
  type ImportMessage,
  type ImportProfile,
  type ImportResult,
  type SaveImportProfile,
} from './documentsApi';
import { dateText, errorText, moneyText, numberText } from './salesApi';

const MESSAGE_PILL: Record<number, string> = { 1: 'pill info', 2: 'pill ok', 3: 'pill warn', 4: 'pill bad' };

/**
 * Vanzari › Import comenzi (v3-08): fisierul clientului (Excel, CSV dupa profil, EDIFACT ORDERS, UBL Order) devine comenzi ciorna sau confirmate;
 * lista importurilor cu mesajele, dublurile, erorile si liniile nerezolvate.
 */
export function OrderImportsPage() {
  const navigate = useNavigate();
  const user = useCurrentUser();
  const imports = useOrderImports();
  const profiles = useImportProfiles();
  const { busy, error, run } = useRunner();
  const [format, setFormat] = useState<number>(ImportFormat.excel);
  const [profileId, setProfileId] = useState<number | null>(null);
  const [file, setFile] = useState<File | null>(null);
  const [result, setResult] = useState<ImportResult | undefined>();
  const [showProfiles, setShowProfiles] = useState(false);
  const canProfiles = user.data?.permissions.includes('Sales.Settings.Manage') ?? false;
  const needsProfile = format === ImportFormat.csv || format === ImportFormat.excel;

  const upload = () => {
    if (file === null) return;
    void run(
      async () => docsApi.importOrders(format, needsProfile ? profileId : null, file.name, await fileToBase64(file)),
      (r) => t('sales.imp.done', { orders: r.orders, unresolved: r.unresolvedLines }),
      (r) => {
        setResult(r);
        setFile(null);
      },
    );
  };

  return (
    <div className="page wide purchasing-page">
      <div className="crumb">
        {t('module.Sales')} › <Link to="/vanzari/comenzi">{t('menu.salesOrders')}</Link> › {t('menu.salesOrderImport')}
      </div>
      <div className="head">
        <div>
          <h1>{t('sales.imp.title')}</h1>
          <div className="sub2">{t('sales.imp.subtitle')}</div>
        </div>
        {canProfiles && (
          <div className="actions">
            <button type="button" className="btn" onClick={() => unsavedChanges.whenDiscarded(() => setShowProfiles(!showProfiles), 'form')}>
              {t('sales.imp.profiles')}
            </button>
          </div>
        )}
      </div>
      {showProfiles && <ProfilesCard />}
      <section className="card">
        <h2>{t('sales.imp.upload')}</h2>
        <div className="form-grid">
          <label>
            {t('sales.imp.format')}
            <select className="cell-input" value={format} onChange={(e) => setFormat(Number(e.target.value))}>
              {IMPORT_FORMATS.map((f) => (
                <option key={f} value={f}>
                  {t(`sales.imp.format.${f}` as TextKey)}
                </option>
              ))}
            </select>
          </label>
          {needsProfile && (
            <label>
              {t('sales.imp.profile')}
              <select className="cell-input" value={profileId ?? ''} onChange={(e) => setProfileId(e.target.value === '' ? null : Number(e.target.value))}>
                <option value="">{t('sales.imp.profileDefault')}</option>
                {(profiles.data ?? [])
                  .filter((p) => p.isActive)
                  .map((p) => (
                    <option key={p.id} value={p.id}>
                      {p.code} · {p.name}
                      {p.partnerName == null ? '' : ` (${p.partnerName})`}
                    </option>
                  ))}
              </select>
            </label>
          )}
          <label>
            {t('sales.imp.file')}
            <input className="cell-input" type="file" accept=".xlsx,.csv,.txt,.edi,.xml" onChange={(e) => setFile(e.target.files?.[0] ?? null)} />
          </label>
        </div>
        <p className="muted small">{t(`sales.imp.formatHelp.${format}` as TextKey)}</p>
        <ErrorBanner message={error} />
        <div className="actions">
          <button type="button" className="btn primary" disabled={busy || file === null} onClick={upload}>
            {t('sales.imp.run')}
          </button>
        </div>
        {result !== undefined && (
          <div className={result.errors > 0 || result.unresolvedLines > 0 ? 'banner warn' : 'banner ok'}>
            <p>
              {t('sales.imp.result', {
                messages: result.messages,
                orders: result.orders,
                confirmed: result.confirmed,
                duplicates: result.duplicates,
                errors: result.errors,
                unresolved: result.unresolvedLines,
              })}
            </p>
            {result.warnings.map((w) => (
              <p key={w} className="small">
                {w}
              </p>
            ))}
            <Link to={`/vanzari/import-comenzi/${result.importId}`}>{t('sales.imp.open')}</Link>
          </div>
        )}
      </section>
      <section className="card">
        <h2>{t('sales.imp.history')}</h2>
        {imports.data === undefined &&
          (imports.isError ? (
            <LoadError message={errorText(imports.error)} onRetry={() => void imports.refetch()} />
          ) : (
            <p className="muted">{t('app.loading')}</p>
          ))}
        {imports.data !== undefined && imports.data.length === 0 && <p className="muted">{t('sales.imp.none')}</p>}
        {(imports.data ?? []).length > 0 && (
          <table className="simple">
            <thead>
              <tr>
                <th scope="col">{t('sales.imp.col.file')}</th>
                <th scope="col">{t('sales.imp.format')}</th>
                <th scope="col">{t('sales.imp.col.at')}</th>
                <th scope="col" className="num">
                  {t('sales.imp.col.messages')}
                </th>
                <th scope="col" className="num">
                  {t('sales.imp.col.orders')}
                </th>
                <th scope="col" className="num">
                  {t('sales.imp.col.duplicates')}
                </th>
                <th scope="col" className="num">
                  {t('sales.imp.col.errors')}
                </th>
                <th scope="col" className="num">
                  {t('sales.imp.col.unresolved')}
                </th>
              </tr>
            </thead>
            <tbody>
              {(imports.data ?? []).map((r) => (
                <tr key={r.id} className="clickable" onClick={() => void navigate(`/vanzari/import-comenzi/${r.id}`)}>
                  <td>
                    <Link to={`/vanzari/import-comenzi/${r.id}`} onClick={(e) => e.stopPropagation()}>
                      {r.fileName}
                    </Link>
                  </td>
                  <td>{t(`sales.imp.format.${r.format}` as TextKey)}</td>
                  <td>
                    {dateText(r.importedAt, true)} · {r.importedByName}
                  </td>
                  <td className="num">{r.messages}</td>
                  <td className="num">
                    {r.orders}
                    {r.confirmed > 0 && <span className="muted small"> ({r.confirmed} ✓)</span>}
                  </td>
                  <td className="num">{r.duplicates}</td>
                  <td className="num">{r.errors}</td>
                  <td className="num">{r.unresolved > 0 ? <span className="pill warn">{r.unresolved}</span> : 0}</td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </section>
    </div>
  );
}

/** Un import: mesajele (cate o comanda), clientul gasit dupa GLN sau CUI, liniile cu potrivirea si rezolvarea celor nesigure. */
export function OrderImportPage() {
  const { id } = useParams();
  const importId = Number(id) > 0 ? Number(id) : undefined;
  const detail = useOrderImport(importId);
  if (detail.data === undefined) {
    return (
      <div className="page">
        {detail.isError ? (
          <LoadError message={errorText(detail.error)} onRetry={() => void detail.refetch()} />
        ) : (
          <p className="muted" role="status">
            {t('app.loading')}
          </p>
        )}
      </div>
    );
  }
  const d = detail.data;
  return (
    <div className="page wide purchasing-page">
      <div className="crumb">
        {t('module.Sales')} › <Link to="/vanzari/import-comenzi">{t('menu.salesOrderImport')}</Link> › {d.fileName}
      </div>
      <div className="head">
        <div>
          <h1>{d.fileName}</h1>
          <div className="sub2">
            {t(`sales.imp.format.${d.format}` as TextKey)} · {dateText(d.importedAt, true)} · {d.importedByName}
          </div>
        </div>
      </div>
      {d.messages.map((m) => (
        <MessageCard key={m.id} message={m} />
      ))}
    </div>
  );
}

function MessageCard({ message: m }: { readonly message: ImportMessage }) {
  const user = useCurrentUser();
  const canResolve = user.data?.permissions.includes('Sales.Order.Import') ?? false;
  const unresolved = m.lines.filter(
    (l) => l.resolvedAt == null && (l.matchStatus === MatchStatus.probable || l.matchStatus === MatchStatus.noMatch || l.matchStatus === MatchStatus.notListed),
  );
  return (
    <section className="card">
      <h2>
        {t('sales.imp.message', { no: m.messageNo })}{' '}
        <span className={MESSAGE_PILL[m.status] ?? 'pill'}>{t(`sales.imp.msgStatus.${m.status}` as TextKey)}</span>
        {unresolved.length > 0 && <span className="pill warn">{t('sales.imp.toResolve', { count: unresolved.length })}</span>}
      </h2>
      <p className="muted small">
        {m.partnerName ?? t('sales.imp.noCustomer')}
        {m.customerOrderRef != null && ` · ${t('sales.order.customerRef')}: ${m.customerOrderRef}`}
        {m.customerOrderDate != null && ` (${dateText(m.customerOrderDate)})`}
        {m.buyerGln != null && ` · GLN ${m.buyerGln}`}
        {m.buyerFiscalCode != null && ` · CUI ${m.buyerFiscalCode}`}
        {m.deliveryGln != null && ` · ${t('sales.imp.deliveryGln')} ${m.deliveryGln}`}
        {m.requestedDate != null && ` · ${t('sales.doc.requestedDate')}: ${dateText(m.requestedDate)}`}
        {m.salesOrderId != null && (
          <>
            {' '}
            · <Link to={`/vanzari/comenzi/${m.salesOrderId}`}>{docLabel('CV', m.salesOrderNumber, m.salesOrderId)}</Link>{' '}
            {m.salesOrderStatus != null && <span className={ORDER_PILL[m.salesOrderStatus] ?? 'pill'}>{t(orderStatusKey(m.salesOrderStatus))}</span>}
          </>
        )}
      </p>
      {m.errorText != null && <p className={m.status === MessageStatus.duplicate ? 'banner warn' : 'banner error'}>{m.errorText}</p>}
      <table className="simple">
        <thead>
          <tr>
            <th scope="col">#</th>
            <th scope="col">{t('sales.imp.col.received')}</th>
            <th scope="col" className="num">
              {t('sales.doc.col.qty')}
            </th>
            <th scope="col" className="num">
              {t('sales.doc.col.price')}
            </th>
            <th scope="col">{t('sales.imp.col.match')}</th>
            <th scope="col">{t('sales.doc.col.item')}</th>
            <th scope="col" />
          </tr>
        </thead>
        <tbody>
          {m.lines.map((l) => (
            <LineRow key={l.id} line={l} canResolve={canResolve && m.salesOrderId != null} />
          ))}
        </tbody>
      </table>
      {unresolved.length > 0 && <p className="muted small">{t('sales.imp.resolveHelp')}</p>}
    </section>
  );
}

function LineRow({ line: l, canResolve }: { readonly line: ImportLine; readonly canResolve: boolean }) {
  const { busy, error, run } = useRunner();
  const [open, setOpen] = useState(false);
  const proposed = l.itemVariantId == null ? undefined : { id: l.itemVariantId, label: l.variantCode ?? '' };
  const [variant, setVariant] = useState<{ id: number; label: string } | undefined>(proposed);
  const [learn, setLearn] = useState(true);
  // Ce s-a ales ramane si cat randul e strans cu „Rezolva”, deci garda sta la rand, nu la formular.
  const guard = useDraftGuard([variant?.id, learn]);
  const saved = () => {
    setOpen(false);
    guard.markClean();
  };
  const cancel = () => {
    setVariant(proposed);
    setLearn(true);
    saved();
  };
  const pending = l.resolvedAt == null && l.matchStatus !== MatchStatus.certain && l.matchStatus !== MatchStatus.ignored;
  const received = [l.ourCode, l.gtin, l.customerCode, l.name].filter((x) => x != null && x !== '').join(' · ');
  return (
    <>
      <tr className={pending ? 'invalid' : ''}>
        <td>{l.lineNo}</td>
        <td>
          {received}
          {l.requestedDate != null && <div className="muted small">{dateText(l.requestedDate)}</div>}
        </td>
        <td className="num">
          {numberText(l.qty)} {l.uomCode ?? ''}
        </td>
        <td className="num">
          {moneyText(l.unitPrice)}
          {l.priceDiffPct != null && <div className="muted small">{t('sales.imp.priceDiff', { pct: numberText(l.priceDiffPct) })}</div>}
        </td>
        <td>
          <span className={MATCH_PILL[l.matchStatus] ?? 'pill'}>{t(`sales.imp.match.${l.matchStatus}` as TextKey)}</span>
          {l.resolvedAt != null && <span className="pill ok">{t('sales.imp.resolved')}</span>}
        </td>
        <td>{l.variantCode ?? '—'}</td>
        <td>
          {canResolve && l.orderLineId == null && l.matchStatus !== MatchStatus.ignored && (
            <button type="button" className="btn ghost small" onClick={() => setOpen(!open)}>
              {t('sales.imp.resolve')}
            </button>
          )}
        </td>
      </tr>
      {open && (
        <tr>
          <td colSpan={7}>
            <div className="reason-form">
              <label className="stacked">
                {t('sales.imp.chooseVariant')}
                <VariantPicker value={variant} onChange={(v) => setVariant(v === undefined ? undefined : { id: v.id, label: v.label })} />
              </label>
              <label className="check inline">
                <input type="checkbox" checked={learn} onChange={(e) => setLearn(e.target.checked)} />
                {t('sales.imp.learn')}
              </label>
              <ErrorBanner message={error} />
              <div className="actions">
                <button type="button" className="btn ghost" disabled={busy} onClick={cancel}>
                  {t('common.cancel')}
                </button>
                <button
                  type="button"
                  className="btn"
                  disabled={busy}
                  onClick={() => void run(() => docsApi.resolveLine(l.id, true, null, null, false), t('sales.imp.ignored'), saved)}
                >
                  {t('sales.imp.ignore')}
                </button>
                <button
                  type="button"
                  className="btn primary"
                  disabled={busy || variant === undefined}
                  onClick={() => void run(() => docsApi.resolveLine(l.id, false, variant?.id ?? null, null, learn), t('sales.imp.resolvedDone'), saved)}
                >
                  {t('sales.imp.apply')}
                </button>
              </div>
            </div>
          </td>
        </tr>
      )}
    </>
  );
}

const PROFILE_EXAMPLE = '{"CustomerOrderRef":1,"OurCode":2,"Qty":3,"UnitPrice":4}';
const emptyProfile = (): SaveImportProfile => ({
  id: null,
  code: '',
  name: '',
  partnerId: null,
  delimiter: ';',
  hasHeader: true,
  decimalSeparator: ',',
  dateFormat: 'dd.MM.yyyy',
  columnsJson: PROFILE_EXAMPLE,
  isActive: true,
  rowVersion: null,
});
const toSave = (p: ImportProfile): SaveImportProfile => ({
  id: p.id,
  code: p.code,
  name: p.name,
  partnerId: p.partnerId,
  delimiter: p.delimiter,
  hasHeader: p.hasHeader,
  decimalSeparator: p.decimalSeparator,
  dateFormat: p.dateFormat,
  columnsJson: p.columnsJson,
  isActive: p.isActive,
  rowVersion: p.rowVersion,
});

/** Profilurile de import (CSV si Excel): coloanele numerotate de la 1, separatorii, formatul datei, clientul optional. */
function ProfilesCard() {
  const profiles = useImportProfiles();
  const [edit, setEdit] = useState<{ value: SaveImportProfile; partner: { id: number; name: string } | undefined } | undefined>();
  const { busy, error, run } = useRunner();
  const guard = useDraftGuard(edit?.value);
  /** Profilul deschis (sau inchiderea formularului) devine punctul de pornire al modificarilor. */
  const load = (next: typeof edit) => {
    setEdit(next);
    guard.markClean();
  };
  const set = (patch: Partial<SaveImportProfile>) => {
    if (edit !== undefined) setEdit({ ...edit, value: { ...edit.value, ...patch } });
  };
  const v = edit?.value;
  const invalid =
    v !== undefined &&
    (v.code.trim() === '' || v.name.trim() === '' || v.delimiter.length !== 1 || v.decimalSeparator.length !== 1 || v.columnsJson.trim() === '');
  return (
    <section className="card">
      <h2>{t('sales.imp.profiles')}</h2>
      {profiles.data === undefined ? (
        profiles.isError ? (
          <LoadError message={errorText(profiles.error)} onRetry={() => void profiles.refetch()} />
        ) : (
          <p className="muted">{t('app.loading')}</p>
        )
      ) : (
        <table className="simple">
          <thead>
            <tr>
              <th scope="col">{t('sales.imp.col.code')}</th>
              <th scope="col">{t('sales.imp.col.name')}</th>
              <th scope="col">{t('sales.doc.customer')}</th>
              <th scope="col">{t('sales.imp.col.format')}</th>
              <th scope="col" />
            </tr>
          </thead>
          <tbody>
            {profiles.data.map((p) => (
              <tr key={p.id} className={p.isActive ? '' : 'muted'}>
                <td>{p.code}</td>
                <td>{p.name}</td>
                <td>{p.partnerName ?? '—'}</td>
                <td className="small">
                  „{p.delimiter}” · „{p.decimalSeparator}” · {p.dateFormat}
                </td>
                <td>
                  <button
                    type="button"
                    className="btn ghost small"
                    onClick={() =>
                      openRecord(v && { id: v.id, rowVersion: v.rowVersion }, { id: p.id, rowVersion: p.rowVersion }, () =>
                        load({ value: toSave(p), partner: p.partnerId == null ? undefined : { id: p.partnerId, name: p.partnerName ?? '' } }),
                      )
                    }
                  >
                    {t('sales.doc.edit')}
                  </button>
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
      {v === undefined ? (
        <button type="button" className="btn" onClick={() => load({ value: emptyProfile(), partner: undefined })}>
          {t('sales.imp.newProfile')}
        </button>
      ) : (
        <div className="reason-form">
          <div className="form-grid">
            <label>
              {t('sales.imp.col.code')} *<input className="cell-input" value={v.code} maxLength={20} onChange={(e) => set({ code: e.target.value })} />
            </label>
            <label>
              {t('sales.imp.col.name')} *<input className="cell-input" value={v.name} maxLength={100} onChange={(e) => set({ name: e.target.value })} />
            </label>
            <label>
              {t('sales.doc.customer')}
              <PartnerPicker
                value={edit?.partner}
                placeholder={t('sales.imp.anyCustomer')}
                onChange={(p) => {
                  if (edit !== undefined)
                    setEdit({ value: { ...edit.value, partnerId: p?.id ?? null }, partner: p === undefined ? undefined : { id: p.id, name: p.name } });
                }}
              />
            </label>
            <label>
              {t('sales.imp.delimiter')}
              <input className="cell-input" value={v.delimiter} maxLength={1} onChange={(e) => set({ delimiter: e.target.value })} />
            </label>
            <label>
              {t('sales.imp.decimal')}
              <input className="cell-input" value={v.decimalSeparator} maxLength={1} onChange={(e) => set({ decimalSeparator: e.target.value })} />
            </label>
            <label>
              {t('sales.imp.dateFormat')}
              <input className="cell-input" value={v.dateFormat} maxLength={20} onChange={(e) => set({ dateFormat: e.target.value })} />
            </label>
            <label className="check inline">
              <input type="checkbox" checked={v.hasHeader} onChange={(e) => set({ hasHeader: e.target.checked })} />
              {t('sales.imp.hasHeader')}
            </label>
            <label className="check inline">
              <input type="checkbox" checked={v.isActive} onChange={(e) => set({ isActive: e.target.checked })} />
              {t('sales.imp.active')}
            </label>
          </div>
          <label className="stacked">
            {t('sales.imp.columns')}
            <textarea className="cell-input mono" rows={3} value={v.columnsJson} onChange={(e) => set({ columnsJson: e.target.value })} />
          </label>
          <p className="muted small">{t('sales.imp.columnsHelp')}</p>
          <ErrorBanner message={error} />
          <div className="actions">
            <button type="button" className="btn ghost" disabled={busy} onClick={() => load(undefined)}>
              {t('common.cancel')}
            </button>
            <button
              type="button"
              className="btn primary"
              disabled={busy || invalid}
              onClick={() =>
                void run(
                  () => docsApi.saveProfile({ ...v, code: v.code.trim(), name: v.name.trim() }),
                  t('common.saved'),
                  () => load(undefined),
                )
              }
            >
              {t('common.save')}
            </button>
          </div>
        </div>
      )}
    </section>
  );
}
