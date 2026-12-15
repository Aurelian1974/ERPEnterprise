import { useState } from 'react';
import { useQueryClient } from '@tanstack/react-query';
import { useSearchParams } from 'react-router';
import { problemMessage } from '../api/problem';
import { DateInput } from '../components/DateInput';
import { ErrorBanner } from '../components/Field';
import { LoadError } from '../components/LoadError';
import { useNotifier } from '../components/Notifier';
import { todayIso } from '../format/date';
import { t, type TextKey } from '../i18n';
import { PartnerPicker } from '../inventory/LotPickers';
import { ReportExport } from '../finance/reportExport';
import { dateText } from '../sales/salesApi';
import { money } from './DocumentParts';
import { useDocumentLookups } from './documentsApi';
import { parseAmount } from './fixedAssetsApi';
import { thirdPartyApi, thirdPartyKeys, totalsByAccount, useThirdPartyAssets, type ThirdPartyAsset, type ThirdPartyDraft } from './thirdPartyApi';

const kindKey = (kind: number) => `fa.bt.kind.${String(kind)}` as TextKey;
const statusKey = (status: number) => `fa.bt.status.${String(status)}` as TextKey;

const emptyDraft = (): ThirdPartyDraft => ({
  id: null,
  kind: 1,
  inventoryNumber: '',
  allocateNumber: true,
  name: '',
  owner: undefined,
  contractNumber: '',
  contractStart: '',
  contractEnd: '',
  declaredValue: 0,
  locationId: 0,
  employeeId: 0,
  receivedOn: todayIso(),
  notes: '',
  rowVersion: null,
});

const fromRow = (r: ThirdPartyAsset): ThirdPartyDraft => ({
  id: r.id,
  kind: r.kind,
  inventoryNumber: r.inventoryNumber ?? '',
  allocateNumber: false,
  name: r.name,
  owner: { id: r.ownerPartnerId, name: r.ownerName },
  contractNumber: r.contractNumber ?? '',
  contractStart: r.contractStart ?? '',
  contractEnd: r.contractEnd ?? '',
  declaredValue: Number(r.declaredValue),
  locationId: r.locationId,
  employeeId: r.employeeId ?? 0,
  receivedOn: r.receivedOn,
  notes: r.notes ?? '',
  rowVersion: r.rowVersion,
});

/**
 * Mijloace fixe › Bunuri ale terților (m6-05, pasul M6.7): bunurile folosite de firmă care aparțin altora, în afara bilanțului (8031 chirie sau leasing
 * operațional, 8033 custodie sau comodat); filtrele pe stare, proprietar și contractele care expiră; înregistrarea, restituirea și anularea.
 */
export function ThirdPartyAssetsPage() {
  const [status, setStatus] = useState<number | undefined>(1);
  const [owner, setOwner] = useState<{ id: number; name: string } | undefined>();
  const [params] = useSearchParams();
  const [expiring, setExpiring] = useState(() => params.get('expira') === '1');
  const list = useThirdPartyAssets({ status, ownerPartnerId: owner?.id, expiringDays: expiring ? 90 : undefined });
  // Exportul ia aceleasi filtre ca lista (plan 5.1, sesiunea 6 E6): starea, proprietarul, expirarea in 90 de zile.
  const exportQuery = {
    ...(status !== undefined ? { status } : {}),
    ...(owner !== undefined ? { partnerId: owner.id } : {}),
    ...(expiring ? { days: 90 } : {}),
  };
  const lookups = useDocumentLookups();
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const [draft, setDraft] = useState<ThirdPartyDraft | undefined>();
  const [valueText, setValueText] = useState('');
  const [closing, setClosing] = useState<{ row: ThirdPartyAsset; returnedOn: string } | undefined>();
  const [error, setError] = useState<string | undefined>();
  const [busy, setBusy] = useState(false);
  const rows = list.data ?? [];
  const employees = lookups.data?.employees ?? [];
  const locations = lookups.data?.locations ?? [];

  const edit = (d: ThirdPartyDraft) => {
    setError(undefined);
    setClosing(undefined);
    setDraft(d);
    setValueText(d.declaredValue === 0 ? '' : String(d.declaredValue).replace('.', ','));
  };

  const run = async (action: () => Promise<unknown>, done: TextKey) => {
    setBusy(true);
    setError(undefined);
    try {
      await action();
      await queryClient.invalidateQueries({ queryKey: thirdPartyKeys.all });
      notify(t(done));
      setDraft(undefined);
      setClosing(undefined);
    } catch (e) {
      setError(problemMessage(e));
    } finally {
      setBusy(false);
    }
  };

  const value = parseAmount(valueText);
  const valid = draft !== undefined && draft.name.trim() !== '' && draft.owner !== undefined && draft.locationId > 0 && value !== undefined && value >= 0;

  return (
    <div className="page wide">
      <div className="crumb">
        {t('module.FixedAssets')} › {t('fa.menu.inventoryObjects')} › {t('menu.faThirdParty')}
      </div>
      <div className="head">
        <div>
          <h1>{t('menu.faThirdParty')}</h1>
          <div className="sub2">{t('fa.bt.subtitle')}</div>
        </div>
        <div className="actions">
          <ReportExport path="/api/fixed-assets/reports/third-party/export" query={exportQuery} fileName="bunuri-terti.xlsx" />
          <button type="button" className="btn primary" onClick={() => edit(emptyDraft())}>
            {t('fa.bt.new')}
          </button>
        </div>
      </div>
      <div className="toolbar-row">
        <select
          className="cell-input"
          style={{ width: 'auto' }}
          aria-label={t('fa.bt.state')}
          value={status ?? 0}
          onChange={(e) => setStatus(Number(e.target.value) || undefined)}
        >
          <option value={1}>{t('fa.bt.filter.active')}</option>
          <option value={2}>{t('fa.bt.status.2')}</option>
          <option value={9}>{t('fa.bt.status.9')}</option>
          <option value={0}>{t('fa.bt.all')}</option>
        </select>
        <PartnerPicker value={owner} onChange={setOwner} placeholder={t('fa.bt.owner')} />
        <label className="check">
          <input type="checkbox" checked={expiring} onChange={(e) => setExpiring(e.target.checked)} />
          {t('fa.bt.expiring')}
        </label>
      </div>
      {draft !== undefined && (
        <section className="card">
          <h2>{draft.id === null ? t('fa.bt.new') : draft.name}</h2>
          <div className="cols3">
            <label className="stacked">
              {t('fa.bt.kind')}
              <select
                className="cell-input"
                value={draft.kind}
                disabled={draft.id !== null}
                onChange={(e) => setDraft({ ...draft, kind: Number(e.target.value) })}
              >
                <option value={1}>{t('fa.bt.kind.1')}</option>
                <option value={2}>{t('fa.bt.kind.2')}</option>
              </select>
            </label>
            <label className="stacked">
              {t('fa.bt.number')}
              <input
                className="cell-input"
                value={draft.inventoryNumber}
                maxLength={30}
                placeholder={draft.allocateNumber ? t('fa.bt.numberFromSeries') : undefined}
                onChange={(e) => setDraft({ ...draft, inventoryNumber: e.target.value })}
              />
            </label>
            <label className="check">
              <input
                type="checkbox"
                checked={draft.allocateNumber}
                disabled={draft.inventoryNumber.trim() !== ''}
                onChange={(e) => setDraft({ ...draft, allocateNumber: e.target.checked })}
              />
              {t('fa.bt.allocateNumber')}
            </label>
            <label className="stacked">
              {t('fa.bt.name')}
              <input className="cell-input" value={draft.name} maxLength={200} onChange={(e) => setDraft({ ...draft, name: e.target.value })} />
            </label>
            <label className="stacked">
              {t('fa.bt.owner')}
              <PartnerPicker value={draft.owner} onChange={(p) => setDraft({ ...draft, owner: p })} placeholder={t('fa.bt.owner')} />
            </label>
            <label className="stacked">
              {t('fa.bt.contract')}
              <input
                className="cell-input"
                value={draft.contractNumber}
                maxLength={60}
                onChange={(e) => setDraft({ ...draft, contractNumber: e.target.value })}
              />
            </label>
            <label className="stacked">
              {t('fa.bt.value')}
              <input
                className="cell-input num"
                inputMode="decimal"
                value={valueText}
                disabled={draft.id !== null}
                onChange={(e) => setValueText(e.target.value)}
              />
            </label>
            <label className="stacked">
              {t('fa.bt.contractStart')}
              <DateInput value={draft.contractStart} onChange={(v) => setDraft({ ...draft, contractStart: v })} aria-label={t('fa.bt.contractStart')} />
            </label>
            <label className="stacked">
              {t('fa.bt.contractEnd')}
              <DateInput value={draft.contractEnd} onChange={(v) => setDraft({ ...draft, contractEnd: v })} aria-label={t('fa.bt.contractEnd')} />
            </label>
            <label className="stacked">
              {t('fa.bt.receivedOn')}
              <DateInput
                value={draft.receivedOn}
                disabled={draft.id !== null}
                onChange={(v) => setDraft({ ...draft, receivedOn: v })}
                aria-label={t('fa.bt.receivedOn')}
              />
            </label>
            <label className="stacked">
              {t('fa.bt.location')}
              <select className="cell-input" value={draft.locationId} onChange={(e) => setDraft({ ...draft, locationId: Number(e.target.value) })}>
                <option value={0}>{t('fa.sheet.choose')}</option>
                {locations.map((l) => (
                  <option key={l.id} value={l.id}>
                    {l.name}
                  </option>
                ))}
              </select>
            </label>
            <label className="stacked">
              {t('fa.bt.person')}
              <select className="cell-input" value={draft.employeeId} onChange={(e) => setDraft({ ...draft, employeeId: Number(e.target.value) })}>
                <option value={0}>—</option>
                {employees.map((e) => (
                  <option key={e.id} value={e.id}>{`${e.name} (${e.employeeNo})`}</option>
                ))}
              </select>
            </label>
            <label className="stacked">
              {t('fa.asset.notes')}
              <input className="cell-input" value={draft.notes} maxLength={500} onChange={(e) => setDraft({ ...draft, notes: e.target.value })} />
            </label>
          </div>
          <p className="muted small">{t('fa.bt.note')}</p>
          <ErrorBanner message={error} />
          <div className="actions">
            <button
              type="button"
              className="btn primary"
              disabled={!valid || busy}
              onClick={() => void run(() => thirdPartyApi.save({ ...draft, declaredValue: value ?? 0 }), 'fa.bt.saved')}
            >
              {t('common.save')}
            </button>
            <button type="button" className="btn ghost" onClick={() => setDraft(undefined)}>
              {t('common.cancel')}
            </button>
          </div>
        </section>
      )}
      {closing !== undefined && (
        <section className="card">
          <h2>
            {t('fa.bt.return')}: {closing.row.name}
          </h2>
          <label className="stacked">
            {t('fa.bt.returnedOn')}
            <DateInput value={closing.returnedOn} onChange={(v) => setClosing({ ...closing, returnedOn: v })} aria-label={t('fa.bt.returnedOn')} />
          </label>
          <ErrorBanner message={error} />
          <div className="actions">
            <button
              type="button"
              className="btn primary"
              disabled={busy}
              onClick={() => void run(() => thirdPartyApi.close(closing.row.id, false, closing.returnedOn, closing.row.rowVersion), 'fa.bt.returned')}
            >
              {t('fa.bt.return')}
            </button>
            <button
              type="button"
              className="btn danger"
              disabled={busy}
              onClick={() => void run(() => thirdPartyApi.close(closing.row.id, true, null, closing.row.rowVersion), 'fa.bt.cancelled')}
            >
              {t('fa.bt.cancel')}
            </button>
            <button type="button" className="btn ghost" onClick={() => setClosing(undefined)}>
              {t('common.cancel')}
            </button>
          </div>
        </section>
      )}
      <section className="card">
        {list.isError && list.data === undefined && <LoadError message={list.error.message} onRetry={() => void list.refetch()} />}
        {list.data?.length === 0 && <p className="muted">{t('fa.bt.empty')}</p>}
        {rows.length > 0 && (
          <table className="simple" aria-busy={list.isFetching}>
            <thead>
              <tr>
                <th scope="col">{t('fa.bt.number')}</th>
                <th scope="col">{t('fa.bt.assetPlace')}</th>
                <th scope="col">{t('fa.bt.owner')}</th>
                <th scope="col">{t('fa.bt.basis')}</th>
                <th scope="col">{t('fa.bt.account')}</th>
                <th scope="col" className="num">
                  {t('fa.bt.value')}
                </th>
                <th scope="col">{t('fa.bt.until')}</th>
                <th scope="col">{t('fa.bt.state')}</th>
                <th scope="col" />
              </tr>
            </thead>
            <tbody>
              {rows.map((r) => (
                <tr key={r.id}>
                  <td>{r.inventoryNumber ?? '—'}</td>
                  <td>
                    {r.name}
                    <div className="muted small">{r.employeeName === null ? r.locationName : `${r.locationName} · ${r.employeeName}`}</div>
                  </td>
                  <td>{r.ownerName}</td>
                  <td>{r.contractNumber === null ? t(kindKey(r.kind)) : `${t(kindKey(r.kind))} · ${r.contractNumber}`}</td>
                  <td>{r.offBalanceAccountCode}</td>
                  <td className="num">{money(r.declaredValue)}</td>
                  <td>{r.contractEnd === null ? '—' : dateText(r.contractEnd)}</td>
                  <td>{r.status === 2 && r.returnedOn !== null ? `${t(statusKey(r.status))} ${dateText(r.returnedOn)}` : t(statusKey(r.status))}</td>
                  <td>
                    {r.status === 1 && (
                      <>
                        <button type="button" className="btn ghost small" onClick={() => edit(fromRow(r))}>
                          {t('common.edit')}
                        </button>
                        <button
                          type="button"
                          className="btn ghost small"
                          onClick={() => {
                            setDraft(undefined);
                            setError(undefined);
                            setClosing({ row: r, returnedOn: todayIso() });
                          }}
                        >
                          {t('fa.bt.return')}
                        </button>
                      </>
                    )}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
        {rows.length > 0 && (
          <p className="muted small">
            {[t('fa.bt.count', { count: String(rows.length) }), ...totalsByAccount(rows).map((x) => `${x.account}: ${money(x.total)}`)].join(' · ')}
          </p>
        )}
      </section>
    </div>
  );
}
