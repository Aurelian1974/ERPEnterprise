import { useMemo, useState } from 'react';
import { Link, useSearchParams } from 'react-router';
import { downloadFile } from '../api/download';
import { DateInput } from '../components/DateInput';
import { ErrorBanner } from '../components/Field';
import { LoadError } from '../components/LoadError';
import { todayIso } from '../format/date';
import { t, type TextKey } from '../i18n';
import { dateText } from '../sales/salesApi';
import { quantityText } from '../format/money';
import { money } from './DocumentParts';
import { useDocumentLookups } from './documentsApi';
import {
  documentLink,
  isThirdParty,
  locationsFor,
  resolutionsFor,
  documentPlan,
  handoverApi,
  handoverKeys,
  useHandover,
  useHandoverAttachments,
  useHandovers,
  WITHHOLDING_BASES,
  type Handover,
  type HandoverItem,
  type Resolution,
} from './handoverApi';
import { unsavedChanges, useUnsavedChanges } from '../components/UnsavedChanges';
import { useDraftGuard } from '../components/useDraftGuard';
import { useMergedDraft } from '../components/useMergedDraft';
import { useServerAction } from '../components/useServerAction';

const statusKey = (status: number) => `fa.plp.status.${String(status)}` as TextKey;

/**
 * Mijloace fixe › Predări la plecare (m6-04, pasul M6.6): deschiderea manuală pentru persoana care pleacă, pozițiile (mijloace fixe și obiecte de
 * inventar) cu rezolvarea și documentul generat, închiderea cu toate documentele validate (65760), suma de reținut și fișa tipărită.
 */
export function HandoversPage() {
  const [params, setParams] = useSearchParams();
  const selected = Number(params.get('id')) || undefined;
  // Din tabloul de bord (plan 5.1, E9): ?deschise=1 arată numai predările deschise.
  const openOnly = params.get('deschise') === '1';
  const list = useHandovers(openOnly ? 1 : undefined);
  const [opening, setOpening] = useState(false);
  const at = params.toString();
  const [openedAt, setOpenedAt] = useState(at);
  if (openedAt !== at) {
    // Ajustare la randare (UI-19): alta predare sau alt filtru (dupa confirmare, daca era ceva nesalvat) inchide deschiderea inceputa.
    setOpenedAt(at);
    setOpening(false);
  }

  return (
    <div className="page wide">
      <div className="crumb">
        {t('module.FixedAssets')} › {t('menu.faHandovers')}
      </div>
      <div className="head">
        <div>
          <h1>{t('menu.faHandovers')}</h1>
          <div className="sub2">{t('fa.plp.subtitle')}</div>
        </div>
        <div className="actions">
          <button type="button" className={openOnly ? 'chip on' : 'chip'} aria-pressed={openOnly} onClick={() => setParams(openOnly ? {} : { deschise: '1' })}>
            {t('fa.plp.openOnly')}
          </button>
          <button type="button" className="btn primary" onClick={() => setOpening(true)}>
            {t('fa.plp.new')}
          </button>
        </div>
      </div>
      {opening && (
        <OpenForm
          onClose={() => setOpening(false)}
          onOpened={(id) => {
            setOpening(false);
            setParams({ id: String(id) });
          }}
        />
      )}
      <section className="card">
        {list.isError && list.data === undefined && <LoadError message={list.error.message} onRetry={() => void list.refetch()} />}
        {list.data?.length === 0 && <p className="muted">{t('fa.plp.empty')}</p>}
        {list.data !== undefined && list.data.length > 0 && (
          <table className="simple" aria-busy={list.isFetching}>
            <thead>
              <tr>
                <th scope="col">{t('fa.asset.document')}</th>
                <th scope="col">{t('fa.plp.person')}</th>
                <th scope="col">{t('fa.plp.leaveDate')}</th>
                <th scope="col">{t('fa.plp.resolved')}</th>
                <th scope="col" className="num">
                  {t('fa.plp.charge')}
                </th>
                <th scope="col">{t('fa.plp.state')}</th>
              </tr>
            </thead>
            <tbody>
              {list.data.map((h) => (
                <tr key={h.id} className={h.id === selected ? 'sel' : undefined}>
                  <td>
                    <Link to={`?id=${String(h.id)}`}>{h.number}</Link>
                  </td>
                  <td>{h.employeeName}</td>
                  <td>{dateText(h.leaveDate)}</td>
                  <td>{`${String(h.resolved)} / ${String(h.items)}`}</td>
                  <td className="num">{h.chargeTotal == null ? '—' : money(h.chargeTotal)}</td>
                  <td>{t(statusKey(h.status))}</td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </section>
      {selected !== undefined && <HandoverPanel key={selected} id={selected} />}
    </div>
  );
}

/** Deschiderea manuala a predarii pentru persoana care pleaca. */
function OpenForm({ onClose, onOpened }: { readonly onClose: () => void; readonly onOpened: (id: number) => void }) {
  const lookups = useDocumentLookups();
  const { error, run } = useServerAction(handoverKeys.all);
  const [draft, setDraft] = useState({ employeeId: 0, successorId: 0, leaveDate: todayIso(), notes: '' });
  const guard = useDraftGuard(draft);
  const employees = lookups.data?.employees ?? [];

  const open = async () => {
    let id: number | undefined;
    const action = async () => {
      id = (await handoverApi.open(draft.employeeId, draft.leaveDate, draft.successorId === 0 ? null : draft.successorId, draft.notes)).id;
    };
    if ((await run(action, 'fa.plp.opened', guard.markClean)) === true && id !== undefined) {
      onOpened(id);
    }
  };

  return (
    <section className="card">
      <h2>{t('fa.plp.new')}</h2>
      <div className="cols3">
        <label className="stacked">
          {t('fa.plp.person')}
          <select className="cell-input" value={draft.employeeId} onChange={(e) => setDraft({ ...draft, employeeId: Number(e.target.value) })}>
            <option value={0}>{t('fa.sheet.choose')}</option>
            {employees.map((e) => (
              <option key={e.id} value={e.id}>{`${e.name} (${e.employeeNo})`}</option>
            ))}
          </select>
        </label>
        <label className="stacked">
          {t('fa.plp.leaveDate')}
          <DateInput value={draft.leaveDate} onChange={(value) => setDraft({ ...draft, leaveDate: value })} aria-label={t('fa.plp.leaveDate')} />
        </label>
        <label className="stacked">
          {t('fa.plp.successor')}
          <select className="cell-input" value={draft.successorId} onChange={(e) => setDraft({ ...draft, successorId: Number(e.target.value) })}>
            <option value={0}>—</option>
            {employees
              .filter((e) => e.id !== draft.employeeId)
              .map((e) => (
                <option key={e.id} value={e.id}>{`${e.name} (${e.employeeNo})`}</option>
              ))}
          </select>
        </label>
        <label className="stacked span2">
          {t('fa.asset.notes')}
          <input className="cell-input" value={draft.notes} maxLength={500} onChange={(e) => setDraft({ ...draft, notes: e.target.value })} />
        </label>
      </div>
      <ErrorBanner message={error} />
      <div className="actions">
        <button type="button" className="btn primary" disabled={draft.employeeId === 0} onClick={() => void open()}>
          {t('fa.plp.open')}
        </button>
        <button type="button" className="btn ghost" onClick={onClose}>
          {t('common.cancel')}
        </button>
      </div>
    </section>
  );
}

function HandoverPanel({ id }: { readonly id: number }) {
  const handover = useHandover(id);
  const { busy, error, run } = useServerAction(handoverKeys.all);
  const [basis, setBasis] = useState<number | null>(null);
  const attachments = useHandoverAttachments(id);
  // Raza `page`: inchiderea intreaba de pozitiile nesalvate, nu de temeiul pe care il trimite.
  const guard = useUnsavedChanges(handover.data?.status === 1 && basis !== null, 'page');
  const h = handover.data;
  if (h === undefined) {
    return handover.isError ? <LoadError message={handover.error.message} onRetry={() => void handover.refetch()} /> : null;
  }
  const editable = h.status === 1;
  return (
    <section className="card" aria-busy={handover.isFetching}>
      <h2>{`${h.number} · ${h.employeeName}`}</h2>
      <p className="muted small">
        {t('fa.plp.header', { leave: dateText(h.leaveDate), opened: dateText(h.openedOn) })}
        {h.successorName != null && ` · ${t('fa.plp.successor')}: ${h.successorName}`}
        {' · '}
        {t(statusKey(h.status))}
        {h.chargeTotal != null && ` · ${t('fa.plp.chargeTotal', { value: money(h.chargeTotal) })}`}
        {h.withholdingAmount != null &&
          h.withholdingBasis != null &&
          ` · ${t('fa.plp.withheld', { value: money(h.withholdingAmount), basis: t(`fa.plp.basis.${String(h.withholdingBasis)}` as TextKey) })}`}
      </p>
      <ErrorBanner message={error} />
      <table className="simple">
        <thead>
          <tr>
            <th scope="col">{t('fa.plp.kind')}</th>
            <th scope="col">{t('fa.inuse.col.item')}</th>
            <th scope="col">{t('fa.inuse.location')}</th>
            <th scope="col" className="num">
              {t('fa.inuse.col.quantity')}
            </th>
            <th scope="col" className="num">
              {t('fa.inuse.col.value')}
            </th>
            <th scope="col">{t('fa.plp.resolution')}</th>
            <th scope="col">{t('fa.asset.document')}</th>
          </tr>
        </thead>
        <tbody>
          {h.items.map((item) => (
            <ItemRow key={`${String(item.id)}-${String(editable)}`} handover={h} item={item} editable={editable && !busy} run={run} />
          ))}
        </tbody>
      </table>
      <fieldset className="stacked">
        <legend>{t('fa.plp.withholding')}</legend>
        <p className="muted small">{t('fa.plp.withholdingHelp')}</p>
        {editable && (
          <label>
            {t('fa.plp.basis')}
            <select className="cell-input" value={basis ?? ''} onChange={(e) => setBasis(e.target.value === '' ? null : Number(e.target.value))}>
              <option value="">—</option>
              {WITHHOLDING_BASES.map((b) => (
                <option key={b} value={b}>
                  {t(`fa.plp.basis.${String(b)}` as TextKey)}
                </option>
              ))}
            </select>
          </label>
        )}
        <ul className="plain">
          {(attachments.data ?? []).map((a) => (
            <li key={a.id}>
              <button type="button" className="btn ghost small" onClick={() => void handoverApi.download(h.id, a)}>
                {a.fileName}
              </button>
            </li>
          ))}
        </ul>
        {editable && (
          <label className="btn small">
            {t('fa.plp.attach')}
            <input
              type="file"
              hidden
              accept=".pdf,.jpg,.jpeg,.png"
              disabled={busy}
              onChange={(e) => {
                const file = e.target.files?.[0];
                e.target.value = '';
                if (file !== undefined) void run(() => handoverApi.attach(h.id, file), 'fa.plp.attached');
              }}
            />
          </label>
        )}
      </fieldset>
      <div className="actions">
        <button type="button" className="btn ghost" onClick={() => void downloadFile(`/api/fixed-assets/handovers/${String(h.id)}/print`, {}, 'predare.pdf')}>
          {t('fa.plp.print')}
        </button>
        {editable && (
          <>
            <button
              type="button"
              className="btn primary"
              disabled={busy}
              onClick={() =>
                unsavedChanges.whenDiscarded(() => void run(() => handoverApi.close(h.id, h.rowVersion, basis), 'fa.plp.closed', guard.markClean), 'form')
              }
            >
              {t('fa.plp.close')}
            </button>
            <button
              type="button"
              className="btn ghost"
              disabled={busy}
              onClick={() =>
                void run(
                  () => handoverApi.refresh(h.id, h.rowVersion),
                  (r) => t('fa.plp.refreshed', { count: String((r as { added: number }).added) }),
                )
              }
            >
              {t('fa.plp.refresh')}
            </button>
            <button
              type="button"
              className="btn ghost"
              disabled={busy}
              onClick={() =>
                unsavedChanges.whenDiscarded(() => void run(() => handoverApi.cancel(h.id, h.rowVersion), 'fa.plp.cancelled', guard.markClean), 'form')
              }
            >
              {t('fa.plp.cancel')}
            </button>
          </>
        )}
      </div>
    </section>
  );
}

function ItemRow({
  handover,
  item,
  editable,
  run,
}: {
  readonly handover: Handover;
  readonly item: HandoverItem;
  readonly editable: boolean;
  readonly run: ReturnType<typeof useServerAction>['run'];
}) {
  const lookups = useDocumentLookups();
  // Rezolvarea altei pozitii reciteste predarea; alegerile de pe acest rand raman (UI-18). Versiunea e a predarii: daca pozitia a fost
  // rezolvata altfel intre timp, serverul refuza alegerea de aici.
  const { draft, set, version, saved } = useMergedDraft({ resolution: (item.resolution ?? 0) as Resolution | 0, locationId: 0 }, handover.rowVersion);
  const { resolution, locationId } = draft;
  const thirdParty = isThirdParty(item.kind);
  const plan = resolution === 0 || thirdParty ? undefined : documentPlan(item.kind, resolution);
  const transaction = useMemo(
    () => (plan === undefined ? undefined : lookups.data?.transactions.find((x) => x.code === plan.transactionCode)),
    [plan, lookups.data],
  );
  const link = documentLink(item.resolutionDocumentType, item.resolutionDocumentId);
  const generate = async () => {
    if (plan === undefined || transaction === undefined || resolution === 0) return false;
    const documentId = await handoverApi.generate(item, resolution, {
      transactionId: transaction.id,
      date: todayIso(),
      employeeId: handover.employeeId,
      successorId: handover.successorEmployeeId,
      locationId: locationId === 0 ? null : locationId,
    });
    await handoverApi.resolve(handover.id, item.id, resolution, plan.documentType, documentId, handover.rowVersion);
    return true;
  };
  return (
    <tr>
      <td>{item.kind}</td>
      <td>
        {item.code != null && <span className="mono">{item.code}</span>} {item.name}
      </td>
      <td>{item.locationName ?? '—'}</td>
      <td className="num">{quantityText(item.quantity)}</td>
      <td className="num">{money(item.value)}</td>
      <td>
        {editable && thirdParty ? (
          <div className="row-actions">
            <select
              className="cell-input"
              value={resolution}
              aria-label={t('fa.plp.resolution')}
              onChange={(e) => set({ resolution: Number(e.target.value) as Resolution | 0 })}
            >
              <option value={0}>{t('fa.sheet.choose')}</option>
              {resolutionsFor(item.kind).map((r) => (
                <option key={r} value={r}>
                  {t(`fa.plp.res.${String(r)}` as TextKey)}
                </option>
              ))}
            </select>
            <button
              type="button"
              className="btn ghost sm"
              disabled={resolution === 0 || resolution === item.resolution}
              onClick={() =>
                void run(
                  () => handoverApi.resolve(handover.id, item.id, resolution, null, null, version ?? handover.rowVersion),
                  'fa.plp.noted',
                  () => saved(draft),
                )
              }
            >
              {t('fa.plp.setResolution')}
            </button>
          </div>
        ) : editable && item.resolutionDocumentId == null ? (
          <div className="row-actions">
            <select
              className="cell-input"
              value={resolution}
              aria-label={t('fa.plp.resolution')}
              onChange={(e) => set({ resolution: Number(e.target.value) as Resolution | 0 })}
            >
              <option value={0}>{t('fa.sheet.choose')}</option>
              {resolutionsFor(item.kind).map((r) => (
                <option key={r} value={r}>
                  {t(`fa.plp.res.${String(r)}` as TextKey)}
                </option>
              ))}
            </select>
            {plan?.needsLocation === true && (
              <select
                className="cell-input"
                value={locationId}
                aria-label={t('fa.inuse.location')}
                onChange={(e) => set({ locationId: Number(e.target.value) })}
              >
                <option value={0}>{t('fa.inuse.location')}</option>
                {locationsFor(resolution as Resolution, lookups.data?.locations ?? []).map((l) => (
                  <option key={l.id} value={l.id}>{`${l.code} · ${l.name}`}</option>
                ))}
              </select>
            )}
            <button
              type="button"
              className="btn ghost sm"
              disabled={transaction === undefined}
              onClick={() => void run(generate, 'fa.plp.generated', () => saved(draft))}
            >
              {t('fa.plp.generate')}
            </button>
          </div>
        ) : item.resolution == null ? (
          '—'
        ) : (
          t(`fa.plp.res.${String(item.resolution)}` as TextKey)
        )}
      </td>
      <td>
        {thirdParty ? (
          item.documentStatus === 3 ? (
            t('fa.plp.thirdPartyDone')
          ) : (
            <span className="muted small">
              {item.resolution === 2 ? (
                <>
                  {t('fa.plp.thirdPartyReturn')} <Link to="/mijloace-fixe/bunuri-terti">{t('menu.faThirdParty')}</Link>
                </>
              ) : (
                t('fa.plp.thirdPartyOnClose')
              )}
            </span>
          )
        ) : link === undefined ? (
          '—'
        ) : (
          <>
            <Link to={link}>{`${item.documentTransactionCode ?? ''} ${item.documentNumber ?? t('fa.plp.draft')}`}</Link>
            {item.documentStatus !== 3 && <span className="muted small">{` · ${t('fa.plp.notValidated')}`}</span>}
            {editable && (
              <button
                type="button"
                className="btn ghost sm"
                onClick={() => void run(() => handoverApi.resolve(handover.id, item.id, null, null, null, handover.rowVersion), 'fa.plp.unlinked')}
              >
                {t('fa.plp.unlink')}
              </button>
            )}
          </>
        )}
      </td>
    </tr>
  );
}
