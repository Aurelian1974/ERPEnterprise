import { useState } from 'react';
import { useSearchParams } from 'react-router';
import { unnumbered } from '../api/problem';
import { DateInput } from '../components/DateInput';
import { t, type TextKey } from '../i18n';
import { isoToRo } from '../partners/partnerModel';
import { CountSelect } from './CountPickers';
import { countKeys, countsApi, CountStatus, keyLabel, lineState, useCount, useCounts, useListLines, type CountListLine } from './countsApi';
import { quantityForApi } from './inventoryApi';
import { VariantPicker } from './LotPickers';
import { qtyToRo } from './lotsApi';
import { LoadError } from '../components/LoadError';
import { useDraftGuard } from '../components/useDraftGuard';
import { useToastAction, useToastDocumentAction } from '../components/useServerAction';
import { useStockRights } from './stockRights';

const newClientLineId = (): string => `UI-${crypto.randomUUID()}`;

/**
 * Stocuri › Inventar › Liste de numarare (02.05, S6 3.2, 3.3; macheta s6-02): cheile listei cu rundele, scanarea (GS1, cod de bare, CKU, serie),
 * linia manuala (lot cu termen, serie, zero confirmat), cererea de renumarare si inchiderea listei. La numararea oarba serverul nu intoarce
 * scripticul fara Inv.Count.ViewBook.
 */
export function CountListPage() {
  const [params, setParams] = useSearchParams();
  const countId = params.get('count') === null ? undefined : Number(params.get('count'));
  const listNo = params.get('list') === null ? undefined : Number(params.get('list'));
  const count = useCount(countId);
  const lines = useListLines(countId, listNo);
  // Runda e modul de lucru al celui care numără, nu o valoare de salvat: rămâne aleasă și pe altă listă, deci nu intră în gardă.
  const [round, setRound] = useState(1);
  const counts = useCounts(undefined, false);
  const failed = [counts, count].find((q) => q.isError && q.data === undefined);
  const list = count.data?.lists.find((l) => l.listNo === listNo);
  const rows = lines.data ?? [];
  const showBook = rows.some((l) => l.bookQty != null);
  const can = useStockRights();
  const isEntryShown = count.data?.status === CountStatus.Counting && list?.status === 1;
  // La trecerea de pe o listă pe alta focusul rămâne în selector (săgețile din tastatură), nu sare în câmpul de scanare.
  const [keepsFocus, setKeepsFocus] = useState(false);
  const choose = (next: { count?: number | undefined; list?: number | undefined }) => {
    setKeepsFocus(isEntryShown);
    const c = 'count' in next ? next.count : countId;
    const l = 'list' in next ? next.list : listNo;
    setParams({ ...(c === undefined ? {} : { count: String(c) }), ...(l === undefined ? {} : { list: String(l) }) }, { replace: true });
  };

  return (
    <div className="page wide">
      <div className="crumb">
        {t('module.Inventory')} › {t('menu.countSection')} › {t('menu.countLists')}
      </div>
      <div className="head">
        <div>
          <h1>{t('menu.countLists')}</h1>
          <div className="sub2">{t('inv.list.subtitle')}</div>
        </div>
      </div>
      <div className="chips-row">
        <CountSelect value={countId} onChange={(id) => choose({ count: id, list: 1 })} minStatus={CountStatus.Counting} />
        {count.data !== undefined && (
          <select className="chip" aria-label={t('inv.count.list')} value={listNo ?? ''} onChange={(e) => choose({ list: Number(e.target.value) })}>
            {count.data.lists.map((l) => (
              <option key={l.listNo} value={l.listNo}>{`L${String(l.listNo).padStart(2, '0')} · ${l.name}`}</option>
            ))}
          </select>
        )}
      </div>
      {failed !== undefined && <LoadError message={failed.error?.message} onRetry={() => void failed.refetch()} />}
      {count.data !== undefined && list !== undefined && (
        <>
          <p className="muted small">
            {[
              `${count.data.number} · L${String(list.listNo).padStart(2, '0')} ${list.name}`,
              list.team,
              t(count.data.isBlind ? (showBook ? 'inv.list.blindWithBook' : 'inv.list.blind') : 'inv.count.open'),
            ]
              .filter(Boolean)
              .join(' · ')}
          </p>
          <div className="kpi-row">
            <div className="kpi">
              <div className="kpi-label">{t('inv.list.countedKeys')}</div>
              <div className="kpi-value">{`${list.countedKeys} / ${list.bookKeys}`}</div>
            </div>
            <div className="kpi">
              <div className="kpi-label">{t('inv.list.newLines')}</div>
              <div className="kpi-value">{rows.filter((l) => !l.inSnapshot).length}</div>
            </div>
            <div className="kpi">
              <div className="kpi-label">{t('inv.list.recounts')}</div>
              <div className="kpi-value">{rows.filter((l) => l.recountRound != null).length}</div>
            </div>
            <div className="kpi">
              <div className="kpi-label">{t('inv.list.scans')}</div>
              <div className="kpi-value">{list.scans}</div>
            </div>
          </div>
          <div className="split partners">
            <section className="card list-card" aria-label={t('menu.countLists')}>
              {lines.isError && <LoadError message={lines.error.message} onRetry={() => void lines.refetch()} />}
              <LinesTable
                countId={count.data.id}
                lines={rows}
                showBook={showBook}
                canRecount={count.data.status === CountStatus.Counting && can('Count.Manage')}
                isStale={count.isPlaceholderData || lines.isPlaceholderData}
              />
            </section>
            {can('Count.Enter') && (
              <section className="card detail-card">
                {/* Cât se citește alt inventar, pe ecran e încă cel vechi: formularul lui s-a închis cu alegerea celuilalt. */}
                {count.isPlaceholderData ? null : isEntryShown ? (
                  <EntryPanel
                    key={`${String(count.data.id)}-${String(list.listNo)}`}
                    countId={count.data.id}
                    uid={count.data.uid}
                    listNo={list.listNo}
                    round={round}
                    onRound={setRound}
                    autoFocus={!keepsFocus}
                  />
                ) : (
                  <p className="muted">{t(list.status === 2 ? 'inv.list.closedHint' : 'inv.list.notCounting')}</p>
                )}
                {!count.isPlaceholderData && count.data.status === CountStatus.Counting && (
                  <CloseListButton countId={count.data.id} listNo={list.listNo} closed={list.status === 2} />
                )}
              </section>
            )}
          </div>
        </>
      )}
    </div>
  );
}

function LinesTable({
  countId,
  lines,
  showBook,
  canRecount,
  isStale,
}: {
  readonly countId: number;
  readonly lines: readonly CountListLine[];
  readonly showBook: boolean;
  readonly canRecount: boolean;
  /** Pe ecran sunt încă rândurile listei dinainte: renumărarea lor ar pleca pe inventarul ales acum. */
  readonly isStale: boolean;
}) {
  const { run } = useToastAction(countKeys.all);
  const recount = (line: CountListLine) =>
    run(
      () =>
        countsApi.recount({
          inventoryCountId: countId,
          itemVariantId: line.itemVariantId,
          lotId: line.lotId ?? null,
          serialId: line.serialId ?? null,
          binCode: line.binCode ?? null,
          listNo: null,
          round: line.round2 == null ? 2 : 3,
          reason: null,
        }),
      'inv.list.recountRequested',
    );
  if (lines.length === 0) return <p className="muted">{t('inv.list.empty')}</p>;
  return (
    <table className="inline-table">
      <thead>
        <tr>
          <th scope="col">{t('inv.list.key')}</th>
          <th scope="col">{t('inv.list.item')}</th>
          {showBook && (
            <th scope="col" className="num">
              {t('inv.list.book')}
            </th>
          )}
          <th scope="col" className="num">
            R1
          </th>
          <th scope="col" className="num">
            R2
          </th>
          <th scope="col" className="num">
            R3
          </th>
          <th scope="col">{t('inv.count.state')}</th>
          {canRecount && <th scope="col" />}
        </tr>
      </thead>
      <tbody>
        {lines.map((l) => {
          const state: TextKey = lineState(l);
          return (
            <tr key={`${l.itemVariantId}-${l.lotId ?? 0}-${l.serialId ?? 0}-${l.newLotCode ?? ''}-${l.binCode ?? ''}`}>
              <td>
                {keyLabel(l)}
                {l.newExpiryDate != null && <div className="muted small">{t('inv.list.newLot', { date: isoToRo(l.newExpiryDate) })}</div>}
              </td>
              <td>
                {l.variantName}
                <div className="muted small">{l.baseUomCode}</div>
              </td>
              {showBook && <td className="num">{l.bookQty == null ? '—' : qtyToRo(l.bookQty)}</td>}
              <td className="num">{l.round1 == null ? '—' : qtyToRo(l.round1)}</td>
              <td className="num">{l.round2 == null ? '—' : qtyToRo(l.round2)}</td>
              <td className="num">{l.round3 == null ? '—' : qtyToRo(l.round3)}</td>
              <td>
                <span
                  className={`pill ${
                    state === 'inv.count.line.recount' || state === 'inv.count.line.toFind'
                      ? 'warn'
                      : state === 'inv.count.line.found' || state === 'inv.count.line.foreignSerial'
                        ? 'violet'
                        : 'ok'
                  }`}
                >
                  {t(state, { round: l.recountRound ?? 2, warehouse: l.foreignWarehouseCode ?? '' })}
                </span>
              </td>
              {canRecount && (
                <td>
                  {l.isCounted && l.serialId == null && l.round3 == null && (
                    <button type="button" className="btn ghost" disabled={isStale} onClick={() => void recount(l)}>
                      {t('inv.list.requestRecount')}
                    </button>
                  )}
                </td>
              )}
            </tr>
          );
        })}
      </tbody>
    </table>
  );
}

function EntryPanel({
  countId,
  uid,
  listNo,
  round,
  onRound,
  autoFocus,
}: {
  readonly countId: number;
  readonly uid: string;
  readonly listNo: number;
  readonly round: number;
  readonly onRound: (round: number) => void;
  readonly autoFocus: boolean;
}) {
  const { run } = useToastAction(countKeys.all);
  const [code, setCode] = useState('');
  const [scanQty, setScanQty] = useState('');
  const [variant, setVariant] = useState<{ id: number; label: string } | undefined>();
  const [lotCode, setLotCode] = useState('');
  const [expiry, setExpiry] = useState('');
  const [confirmExpiry, setConfirmExpiry] = useState(false);
  const [serial, setSerial] = useState('');
  const [qty, setQty] = useState('');
  const [zero, setZero] = useState(false);
  // Două înregistrări separate: scanarea reușită nu încheie ce s-a scris în linia manuală. Codul scanat nu intră în gardă.
  const scanGuard = useDraftGuard(scanQty);
  const manualGuard = useDraftGuard([variant?.id, lotCode, expiry, confirmExpiry, serial, qty, zero]);

  const scan = async () => {
    const value = code.trim();
    if (value === '') return;
    const qtyApi = scanQty.trim() === '' ? null : quantityForApi(scanQty);
    await run(
      () =>
        unnumbered(
          countsApi.recordScans(uid, listNo, [
            {
              clientLineId: newClientLineId(),
              round,
              code: value,
              itemVariantId: null,
              lotId: null,
              lotCode: null,
              expiryDate: null,
              confirmNewExpiry: false,
              serialNo: null,
              uomId: null,
              qty: qtyApi,
              isZeroConfirmed: false,
              binCode: null,
            },
          ]),
        ),
      (result) => {
        const line = result.lines[0];
        return t('inv.list.scanned', { qty: line === undefined ? '' : qtyToRo(line.qtyBase) });
      },
      () => {
        setCode('');
        setScanQty('');
        scanGuard.markClean();
      },
    );
  };

  const manual = async () => {
    if (variant === undefined) return;
    const qtyApi = zero ? '0' : quantityForApi(qty);
    if (qtyApi === null) return;
    await run(
      () =>
        countsApi.record({
          inventoryCountId: countId,
          listNo,
          clientLineId: newClientLineId(),
          round,
          itemVariantId: variant.id,
          lotId: null,
          lotCode: lotCode.trim() === '' ? null : lotCode.trim(),
          expiryDate: expiry === '' ? null : expiry,
          confirmNewExpiry: confirmExpiry,
          serialId: null,
          serialNo: serial.trim() === '' ? null : serial.trim(),
          uomId: null,
          qty: qtyApi,
          isZeroConfirmed: zero,
          binCode: null,
        }),
      'inv.list.recorded',
      () => {
        // Articolul, lotul și termenul rămân pentru linia următoare: ele devin punctul de pornire.
        setQty('');
        setSerial('');
        setZero(false);
        setConfirmExpiry(false);
        manualGuard.markClean();
      },
    );
  };

  return (
    <div className="node-form">
      <h2 className="form-title">{t('inv.list.scanTitle')}</h2>
      <div className="form-grid">
        <select className="chip" aria-label={t('inv.list.round')} value={round} onChange={(e) => onRound(Number(e.target.value))}>
          {[1, 2, 3].map((r) => (
            <option key={r} value={r}>
              {t('inv.list.roundN', { round: r })}
            </option>
          ))}
        </select>
        <input
          className="cell-input"
          placeholder={t('inv.list.code')}
          aria-label={t('inv.list.code')}
          value={code}
          autoFocus={autoFocus}
          onChange={(e) => setCode(e.target.value)}
          onKeyDown={(e) => {
            if (e.key === 'Enter') {
              void scan();
            }
          }}
        />
        <input
          className="cell-input num"
          placeholder={t('inv.list.qtyOptional')}
          aria-label={t('inv.list.qtyOptional')}
          value={scanQty}
          onChange={(e) => setScanQty(e.target.value)}
        />
        <button type="button" className="btn" disabled={code.trim() === ''} onClick={() => void scan()}>
          {t('inv.list.scan')}
        </button>
      </div>
      <h3>{t('inv.list.manualTitle')}</h3>
      <div className="form-grid">
        <VariantPicker value={variant} onChange={setVariant} />
        <input
          className="cell-input"
          placeholder={t('inv.list.lotCode')}
          aria-label={t('inv.list.lotCode')}
          value={lotCode}
          onChange={(e) => setLotCode(e.target.value)}
        />
        <label className="picker">
          <span className="muted small">{t('inv.list.expiry')}</span>
          <DateInput value={expiry} onChange={setExpiry} />
        </label>
        <label className="chip">
          <input type="checkbox" checked={confirmExpiry} onChange={(e) => setConfirmExpiry(e.target.checked)} /> {t('inv.list.confirmExpiry')}
        </label>
        <input
          className="cell-input"
          placeholder={t('inv.list.serial')}
          aria-label={t('inv.list.serial')}
          value={serial}
          onChange={(e) => setSerial(e.target.value)}
        />
        <input
          className="cell-input num"
          placeholder={t('inv.prop.qty')}
          aria-label={t('inv.prop.qty')}
          value={qty}
          disabled={zero}
          onChange={(e) => setQty(e.target.value)}
        />
        <label className="chip">
          <input type="checkbox" checked={zero} onChange={(e) => setZero(e.target.checked)} /> {t('inv.list.zeroConfirmed')}
        </label>
        <button type="button" className="btn" disabled={variant === undefined || (!zero && quantityForApi(qty) === null)} onClick={() => void manual()}>
          {t('inv.list.record')}
        </button>
      </div>
      <div className="banner dashed">{t('inv.list.hint')}</div>
    </div>
  );
}

function CloseListButton({ countId, listNo, closed }: { readonly countId: number; readonly listNo: number; readonly closed: boolean }) {
  const { run } = useToastDocumentAction(countKeys.all);
  return (
    <div className="chips-row">
      <button
        type="button"
        className={closed ? 'btn ghost' : 'btn'}
        onClick={() => void run(() => countsApi.closeList(countId, listNo, closed), closed ? 'inv.list.reopened' : 'inv.list.closed')}
      >
        {t(closed ? 'inv.list.reopen' : 'inv.list.close')}
      </button>
    </div>
  );
}
