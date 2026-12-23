import { useMemo, useState, useRef } from 'react';
import { NEW_MODE, useGuardedSelection } from '../components/useGuardedSelection';
import { useQueryClient } from '@tanstack/react-query';
import { useSearchParams } from 'react-router';
import { Plus, Trash2 } from 'lucide-react';
import { DateInput } from '../components/DateInput';
import { ErrorBanner } from '../components/Field';
import { useNotifier } from '../components/Notifier';
import { useUnsavedChanges } from '../components/UnsavedChanges';
import { PartnerPicker, VariantPicker } from '../inventory/LotPickers';
import { t, type TextKey } from '../i18n';
import { isoToRo } from '../partners/partnerModel';
import { currencyOptions, useCurrencies } from '../rates/ratesApi';
import { ImportPanel } from './ImportPanel';
import { UomSelect } from './UomSelect';
import {
  PriceListStatus,
  copyOfList,
  draftOfList,
  emptyLine,
  hasErrors,
  newDraft,
  priceApi,
  priceKeys,
  priceText,
  qtyText,
  toSaveList,
  usePriceList,
  usePriceLists,
  validateList,
  type LineDraft,
  type ListDraft,
  type ListErrors,
  type PriceListRow,
  type ProposedPrice,
} from './pricesApi';
import { parseDecimal, problemText } from './purchasingApi';
import { todayIso } from '../format/date';
import { LoadError } from '../components/LoadError';

/** Starea formularului fara campurile de ajutor (cheia liniei, articolul din selector), ca sa nu conteze ca modificare completarea lor automata. */
const signature = (d: ListDraft) => JSON.stringify({ header: d.header, lines: d.lines.map((line) => ({ ...line, key: 0, itemId: null })) });

const today = () => todayIso();

const STATUS_LABEL: Record<number, TextKey> = {
  [PriceListStatus.draft]: 'purch.price.status.1',
  [PriceListStatus.active]: 'purch.price.status.2',
  [PriceListStatus.expired]: 'purch.price.status.3',
  [PriceListStatus.replaced]: 'purch.price.status.4',
};
const STATUS_PILL: Record<number, string> = { 1: 'pill info', 2: 'pill ok', 3: 'pill off', 4: 'pill off' };

type Filter = 'active' | 'draft' | 'all';
const FILTER_STATUS: Record<Filter, number | undefined> = { active: PriceListStatus.active, draft: PriceListStatus.draft, all: undefined };

/**
 * Achizitii › Furnizori › Preturi furnizori (02.04, A1 3.6; macheta a1-05): listele de preturi cu praguri de cantitate, activarea cu
 * inlocuirea listei precedente, simularea pretului propus si importul din Excel. Pretul din lista nu schimba costul din stoc.
 */
export function PricesPage() {
  // ?lista=<id>: lista abia creată din oferta acceptată (ciornă), deschisă direct.
  const opened = Number(useSearchParams()[0].get('lista'));
  const [filter, setFilter] = useState<Filter>(opened > 0 ? 'draft' : 'active');
  const [search, setSearch] = useState('');
  const [draftSource, setDraftSource] = useState<ListDraft | undefined>();
  const lists = usePriceLists(FILTER_STATUS[filter]);
  const rows = useMemo(() => {
    const needle = search.trim().toLowerCase();
    return (lists.data ?? []).filter(
      (r) => needle === '' || r.code.toLowerCase().includes(needle) || r.name.toLowerCase().includes(needle) || r.partnerName.toLowerCase().includes(needle),
    );
  }, [lists.data, search]);
  const { selected, current, select, set } = useGuardedSelection<number, 'new'>(
    rows.map((r) => r.id),
    NEW_MODE,
    opened > 0 ? opened : undefined,
  );
  const partners = new Set(rows.map((r) => r.partnerId)).size;
  /** UI-18: altă listă sau o listă nouă înlocuiește fișa deschisă numai cu acordul utilizatorului, dacă are modificări nesalvate. */
  const open = (id: number) => void select(id, () => setDraftSource(undefined));
  const openDraft = (source: () => ListDraft) => void select('new', () => setDraftSource(source()));

  return (
    <div className="page wide purchasing-page">
      <div className="crumb">
        {t('module.Purchasing')} › {t('purch.menu.suppliers')} › {t('menu.supplierPrices')}
      </div>
      <div className="head">
        <div>
          <h1>{t('menu.supplierPrices')}</h1>
          <div className="sub2">{t('purch.price.subtitle')}</div>
        </div>
        <div className="actions">
          <button
            type="button"
            className="btn primary"
            onClick={() => {
              // Lista nouă deja deschisă rămâne cum e.
              if (selected !== 'new') {
                openDraft(() => newDraft(today()));
              }
            }}
          >
            <Plus size={16} aria-hidden="true" /> {t('purch.price.new')}
          </button>
        </div>
      </div>
      <div className="split">
        <section className="card list-card" aria-label={t('menu.supplierPrices')}>
          <div className="filter-row">
            <input
              className="cell-input"
              type="search"
              value={search}
              placeholder={t('purch.price.search')}
              aria-label={t('purch.price.search')}
              onChange={(e) => setSearch(e.target.value)}
            />
            {(['active', 'draft', 'all'] as const).map((f) => (
              <button key={f} type="button" className={filter === f ? 'chip on' : 'chip'} aria-pressed={filter === f} onClick={() => setFilter(f)}>
                {t(`purch.price.filter.${f}`)}
              </button>
            ))}
          </div>
          {lists.data === undefined &&
            (lists.isError ? (
              <LoadError message={problemText(lists.error)} onRetry={() => void lists.refetch()} />
            ) : (
              <p className="muted" role="status">
                {t('app.loading')}
              </p>
            ))}
          {lists.data !== undefined && rows.length === 0 && <p className="muted">{t('purch.price.none')}</p>}
          {rows.length > 0 && (
            <table className="simple pick-list">
              <thead>
                <tr>
                  <th scope="col">{t('purch.price.col.list')}</th>
                  <th scope="col">{t('purch.price.col.validity')}</th>
                  <th scope="col">{t('purch.price.col.currency')}</th>
                  <th scope="col">{t('purch.price.col.status')}</th>
                </tr>
              </thead>
              <tbody>
                {rows.map((r) => (
                  <ListRow key={r.id} row={r} current={selected !== 'new' && r.id === current} onOpen={() => open(r.id)} />
                ))}
              </tbody>
            </table>
          )}
          <p className="muted small">{t('purch.price.count', { lists: rows.length, partners })}</p>
        </section>
        {selected === 'new' && draftSource !== undefined ? (
          <ListEditor
            key={`new-${draftSource.lines.length}-${draftSource.header.code}`}
            initial={draftSource}
            onSaved={(id) => {
              setDraftSource(undefined);
              set(id);
              setFilter('all');
            }}
            onCancel={() => {
              setDraftSource(undefined);
              set(undefined);
            }}
          />
        ) : (
          <OpenedList id={current} onCopy={(d) => openDraft(() => copyOfList(d, today()))} onGone={() => set(undefined)} />
        )}
      </div>
    </div>
  );
}

function ListRow({ row, current, onOpen }: { readonly row: PriceListRow; readonly current: boolean; readonly onOpen: () => void }) {
  return (
    <tr className={current ? 'current' : ''} onClick={onOpen}>
      <td>
        <button type="button" className="link-button" aria-current={current} onClick={onOpen}>
          {row.code}
        </button>
        <div className="muted small">{row.partnerName}</div>
      </td>
      <td className="small">
        {isoToRo(row.validFrom)}
        {' – '}
        {row.validTo === null ? t('purch.price.openEnded') : isoToRo(row.validTo)}
      </td>
      <td>{row.currencyCode}</td>
      <td>
        <span className={STATUS_PILL[row.status] ?? 'pill'}>{t(STATUS_LABEL[row.status] ?? 'purch.price.status.1')}</span>
      </td>
    </tr>
  );
}

function OpenedList({ id, onCopy, onGone }: { readonly id: number | undefined; readonly onCopy: (d: ListDraft) => void; readonly onGone: () => void }) {
  const detail = usePriceList(id);
  if (id === undefined)
    return (
      <section className="card">
        <p className="muted">{t('purch.price.pick')}</p>
      </section>
    );
  if (detail.data === undefined) {
    return (
      <section className="card">
        {detail.isError ? (
          <LoadError message={problemText(detail.error)} onRetry={() => void detail.refetch()} />
        ) : (
          <p className="muted" role="status">
            {t('app.loading')}
          </p>
        )}
      </section>
    );
  }
  return (
    <ListEditor key={`${id}-${detail.data.header.rowVersion}`} initial={draftOfList(detail.data)} onSaved={() => undefined} onGone={onGone} onCopy={onCopy} />
  );
}

function ListEditor({
  initial,
  onSaved,
  onCancel,
  onGone,
  onCopy,
}: {
  readonly initial: ListDraft;
  readonly onSaved: (id: number) => void;
  readonly onCancel?: () => void;
  readonly onGone?: () => void;
  readonly onCopy?: (d: ListDraft) => void;
}) {
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const currencies = useCurrencies();
  const [draft, setDraft] = useState<ListDraft>(initial);
  const [error, setError] = useState<string | undefined>();
  const [busy, setBusy] = useState(false);
  // Un dublu clic nu trimite cererea de doua ori: starea „ocupat” se aplica abia la urmatoarea randare.
  const running = useRef(false);
  const [tab, setTab] = useState<'lines' | 'header'>('lines');
  const [closing, setClosing] = useState<string | undefined>();
  const h = draft.header;
  const isNew = h.id === null;
  const editable = h.status === PriceListStatus.draft;
  const dirty = signature(draft) !== signature(initial);
  useUnsavedChanges(dirty);
  const errors = validateList(draft);
  const [showErrors, setShowErrors] = useState(false);
  const shown: ListErrors = showErrors ? errors : { header: {}, lines: new Map() };
  const setHeader = (patch: Partial<ListDraft['header']>) => setDraft({ ...draft, header: { ...h, ...patch } });
  const setLine = (key: number, patch: Partial<LineDraft>) => setDraft({ ...draft, lines: draft.lines.map((l) => (l.key === key ? { ...l, ...patch } : l)) });
  const refresh = () => queryClient.invalidateQueries({ queryKey: priceKeys.all });

  // Selectorul isi declanseaza onChange si la montare: alegerea aceleiasi variante doar completeaza articolul (pentru setul de UM), fara sa
  // goleasca UM-ul si fara sa conteze ca modificare; abia o alta varianta reseteaza UM-ul.
  const pickVariant = (l: LineDraft, v: { id: number; label: string; itemId?: number } | undefined) => {
    if (v !== undefined && v.id === l.itemVariantId) {
      if (l.itemId !== (v.itemId ?? null)) setLine(l.key, { itemId: v.itemId ?? null });
      return;
    }
    setLine(l.key, { itemVariantId: v?.id ?? null, itemId: v?.itemId ?? null, variantLabel: v?.label ?? '', uomId: null });
  };

  const run = async (action: () => Promise<void>) => {
    if (running.current) return;
    running.current = true;
    setError(undefined);
    setBusy(true);
    try {
      await action();
    } catch (e) {
      setError(problemText(e));
    } finally {
      running.current = false;
      setBusy(false);
    }
  };

  const save = () => {
    setShowErrors(true);
    if (hasErrors(errors)) return;
    void run(async () => {
      const saved = await priceApi.save(toSaveList(draft));
      await refresh();
      notify(t('purch.price.saved'));
      onSaved(saved.id);
    });
  };
  const activate = () =>
    void run(async () => {
      const change = await priceApi.activate(h.id ?? 0);
      await refresh();
      notify(change.replacedLists > 0 ? t('purch.price.activatedReplaced', { count: change.replacedLists }) : t('purch.price.activated'));
    });
  const close = () =>
    void run(async () => {
      await priceApi.close(h.id ?? 0, closing ?? today());
      setClosing(undefined);
      await refresh();
      notify(t('purch.price.closed'));
    });
  const remove = () =>
    void run(async () => {
      await priceApi.remove(h.id ?? 0);
      await refresh();
      notify(t('purch.price.deleted'));
      onGone?.();
    });

  const headerError = (key: keyof ListErrors['header']) =>
    shown.header[key] === undefined ? null : (
      <span className="field-error" role="alert">
        {t(shown.header[key] === 'order' ? 'purch.price.err.order' : 'common.required')}
      </span>
    );

  return (
    <section className="card price-editor" aria-labelledby="price-title">
      <div className="card-head">
        <h2 id="price-title">
          {isNew ? (
            t('purch.price.new')
          ) : (
            <>
              <span className="code">{h.code}</span> {h.partnerName}
            </>
          )}{' '}
          {!isNew && <span className={STATUS_PILL[h.status] ?? 'pill'}>{t(STATUS_LABEL[h.status] ?? 'purch.price.status.1')}</span>}
        </h2>
      </div>
      {!isNew && (
        <p className="muted small">
          {`${h.currencyCode}, ${t(h.pricesIncludeVat ? 'purch.price.withVat' : 'purch.price.withoutVat')} · ${isoToRo(h.validFrom)} – ${h.validTo === '' ? t('purch.price.openEnded') : isoToRo(h.validTo)}`}
        </p>
      )}
      <div className="tabs" role="tablist">
        {(['lines', 'header'] as const).map((id) => (
          <button key={id} type="button" role="tab" aria-selected={tab === id} className={tab === id ? 'tab on' : 'tab'} onClick={() => setTab(id)}>
            {t(`purch.price.tab.${id}`)}
            {id === 'lines' && <span className="muted"> {draft.lines.length}</span>}
          </button>
        ))}
      </div>
      {tab === 'header' && (
        <div className="form-grid">
          <label>
            {t('purch.price.partner')}
            {isNew && editable ? (
              <PartnerPicker
                value={h.partnerId === null ? undefined : { id: h.partnerId, name: h.partnerName }}
                placeholder={t('purch.price.partner')}
                onChange={(p) => setHeader({ partnerId: p?.id ?? null, partnerName: p?.name ?? '' })}
              />
            ) : (
              <input className="cell-input" value={h.partnerName} disabled readOnly />
            )}
            {headerError('partnerId')}
          </label>
          <label>
            {t('purch.price.code')}
            <input className="cell-input" value={h.code} maxLength={30} disabled={!editable} onChange={(e) => setHeader({ code: e.target.value })} />
            {headerError('code')}
          </label>
          <label>
            {t('purch.price.name')}
            <input className="cell-input" value={h.name} maxLength={200} disabled={!editable} onChange={(e) => setHeader({ name: e.target.value })} />
            {headerError('name')}
          </label>
          <label>
            {t('purch.price.currency')}
            <select className="cell-input" value={h.currencyCode} disabled={!editable} onChange={(e) => setHeader({ currencyCode: e.target.value })}>
              {currencyOptions(currencies.data, h.currencyCode).map((o) => (
                <option key={o.value} value={o.value}>
                  {o.text}
                </option>
              ))}
            </select>
          </label>
          <label className="check">
            <input type="checkbox" checked={h.pricesIncludeVat} disabled={!editable} onChange={(e) => setHeader({ pricesIncludeVat: e.target.checked })} />
            {t('purch.price.includesVat')}
          </label>
          <label>
            {t('purch.price.validFrom')}
            <DateInput
              value={h.validFrom}
              required
              disabled={!editable}
              onChange={(v) => setHeader({ validFrom: v })}
              aria-label={t('purch.price.validFrom')}
            />
            {headerError('validFrom')}
          </label>
          <label>
            {t('purch.price.validTo')}
            <DateInput value={h.validTo} disabled={!editable} onChange={(v) => setHeader({ validTo: v })} aria-label={t('purch.price.validTo')} />
            {headerError('validTo')}
          </label>
          <label className="wide">
            {t('purch.price.notes')}
            <textarea
              className="cell-input"
              rows={2}
              value={h.notes}
              maxLength={1000}
              disabled={!editable}
              onChange={(e) => setHeader({ notes: e.target.value })}
            />
          </label>
        </div>
      )}
      {tab === 'lines' && (
        <>
          <table className="inline-table price-lines">
            <thead>
              <tr>
                <th scope="col">{t('purch.price.col.item')}</th>
                <th scope="col">{t('purch.price.col.uom')}</th>
                <th scope="col" className="num">
                  {t('purch.price.col.minQty')}
                </th>
                <th scope="col" className="num">
                  {t('purch.price.col.unitPrice')}
                </th>
                <th scope="col" className="num">
                  {t('purch.price.col.discount')}
                </th>
                <th scope="col">
                  <span className="sr-only">{t('purch.price.col.actions')}</span>
                </th>
              </tr>
            </thead>
            <tbody>
              {draft.lines.map((l) => {
                const e = shown.lines.get(l.key);
                return (
                  <tr key={l.key} className={e === undefined ? '' : 'invalid'}>
                    <td>
                      {editable ? (
                        <VariantPicker
                          value={l.itemVariantId === null ? undefined : { id: l.itemVariantId, label: l.variantLabel }}
                          onChange={(v) => pickVariant(l, v)}
                        />
                      ) : (
                        l.variantLabel
                      )}
                      {e?.duplicate === true && (
                        <span className="field-error" role="alert">
                          {t('purch.price.err.duplicate')}
                        </span>
                      )}
                    </td>
                    <td>
                      <UomSelect
                        itemId={l.itemId}
                        value={l.uomId}
                        disabled={!editable}
                        invalid={e?.uom === true}
                        label={t('purch.price.col.uom')}
                        onChange={(id) => setLine(l.key, { uomId: id })}
                      />
                    </td>
                    <td className="num">
                      <input
                        className="cell-input num"
                        inputMode="decimal"
                        value={l.minQty}
                        disabled={!editable}
                        aria-label={t('purch.price.col.minQty')}
                        aria-invalid={e?.minQty === true}
                        onChange={(ev) => setLine(l.key, { minQty: ev.target.value })}
                      />
                    </td>
                    <td className="num">
                      <input
                        className="cell-input num"
                        inputMode="decimal"
                        value={l.unitPrice}
                        disabled={!editable}
                        aria-label={t('purch.price.col.unitPrice')}
                        aria-invalid={e?.unitPrice === true}
                        onChange={(ev) => setLine(l.key, { unitPrice: ev.target.value })}
                      />
                    </td>
                    <td className="num">
                      <input
                        className="cell-input num"
                        inputMode="decimal"
                        value={l.discountPct}
                        disabled={!editable}
                        aria-label={t('purch.price.col.discount')}
                        aria-invalid={e?.discountPct === true}
                        onChange={(ev) => setLine(l.key, { discountPct: ev.target.value })}
                      />
                    </td>
                    <td>
                      {editable && (
                        <button
                          type="button"
                          className="icon-btn"
                          aria-label={t('purch.price.removeLine')}
                          onClick={() => setDraft({ ...draft, lines: draft.lines.filter((x) => x.key !== l.key) })}
                        >
                          <Trash2 size={16} aria-hidden="true" />
                        </button>
                      )}
                    </td>
                  </tr>
                );
              })}
            </tbody>
          </table>
          {editable && (
            <button type="button" className="btn ghost" onClick={() => setDraft({ ...draft, lines: [...draft.lines, emptyLine()] })}>
              <Plus size={16} aria-hidden="true" /> {t('purch.price.addLine')}
            </button>
          )}
          {!editable && <p className="muted small">{t('purch.price.readOnly')}</p>}
        </>
      )}
      <ErrorBanner message={error} />
      {showErrors && hasErrors(errors) && (
        <p className="field-error" role="alert">
          {t('purch.price.err.fix')}
        </p>
      )}
      {closing !== undefined && (
        <div className="inline-confirm" role="group" aria-label={t('purch.price.close')}>
          <label>
            {t('purch.price.closeOn')}
            <DateInput value={closing} required onChange={setClosing} aria-label={t('purch.price.closeOn')} />
          </label>
          <button type="button" className="btn primary" disabled={busy} onClick={close}>
            {t('purch.price.close')}
          </button>
          <button type="button" className="btn ghost" onClick={() => setClosing(undefined)}>
            {t('common.cancel')}
          </button>
        </div>
      )}
      <div className="d-foot actions">
        {onCancel !== undefined && (
          <button type="button" className="btn ghost" onClick={onCancel}>
            {t('common.cancel')}
          </button>
        )}
        {!isNew && onCopy !== undefined && (
          <button type="button" className="btn ghost" onClick={() => onCopy(draft)}>
            {t('purch.price.copy')}
          </button>
        )}
        {!isNew && editable && (
          <button type="button" className="btn ghost" disabled={busy} onClick={remove}>
            {t('common.delete')}
          </button>
        )}
        {!isNew && h.status === PriceListStatus.active && closing === undefined && (
          <button type="button" className="btn ghost" disabled={busy} onClick={() => setClosing(today())}>
            {t('purch.price.close')}
          </button>
        )}
        {!isNew && editable && (
          <button type="button" className="btn ghost" disabled={busy || dirty} title={dirty ? t('purch.price.saveFirst') : undefined} onClick={activate}>
            {t('purch.price.activate')}
          </button>
        )}
        {editable && (
          <button type="button" className="btn primary" disabled={busy || !dirty} onClick={save}>
            {t('common.save')}
          </button>
        )}
      </div>
      {!isNew && <Simulation draft={draft} />}
      {editable && (
        <ImportPanel
          header={draft.header}
          onDone={(id) => {
            void refresh();
            if (id !== null) onSaved(id);
          }}
        />
      )}
    </section>
  );
}

/** „Simulare: ce pret se propune pe comanda” (3.6): variantA, UM, cantitatea si data comenzii; raspunsul vine de la server. */
function Simulation({ draft }: { readonly draft: ListDraft }) {
  const isDraft = draft.header.status === PriceListStatus.draft;
  const [variant, setVariant] = useState<{ id: number; label: string; itemId?: number } | undefined>();
  const [uomId, setUomId] = useState<number | undefined>();
  const [qty, setQty] = useState('1');
  const [date, setDate] = useState(today());
  const [result, setResult] = useState<ProposedPrice | null | undefined>();
  const [error, setError] = useState<string | undefined>();
  const h = draft.header;
  const quantity = parseDecimal(qty);
  const ready = h.partnerId !== null && variant !== undefined && uomId !== undefined && !Number.isNaN(quantity) && quantity > 0 && date !== '';

  const run = async () => {
    setError(undefined);
    try {
      setResult(
        (await priceApi.propose(h.partnerId ?? 0, date, h.currencyCode, { itemVariantId: variant?.id ?? 0, uomId: uomId ?? 0, qty: quantity })) ?? null,
      );
    } catch (e) {
      setResult(undefined);
      setError(problemText(e));
    }
  };

  return (
    <div className="simulation">
      <h3>{t('purch.price.simulation')}</h3>
      <div className="form-grid four">
        <label>
          {t('purch.price.col.item')}
          <VariantPicker
            value={variant}
            onChange={(v) => {
              setVariant(v);
              setUomId(undefined);
              setResult(undefined);
            }}
          />
        </label>
        <label>
          {t('purch.price.col.uom')}
          <UomSelect
            itemId={variant?.itemId ?? null}
            value={uomId ?? null}
            label={t('purch.price.col.uom')}
            onChange={(id) => {
              setUomId(id ?? undefined);
              setResult(undefined);
            }}
          />
        </label>
        <label>
          {t('purch.price.qty')}
          <input
            className="cell-input num"
            inputMode="decimal"
            value={qty}
            onChange={(e) => {
              setQty(e.target.value);
              setResult(undefined);
            }}
          />
        </label>
        <label>
          {t('purch.price.orderDate')}
          <DateInput
            value={date}
            required
            onChange={(v) => {
              setDate(v);
              setResult(undefined);
            }}
            aria-label={t('purch.price.orderDate')}
          />
        </label>
      </div>
      <div className="actions">
        <button type="button" className="btn ghost" disabled={!ready} onClick={() => void run()}>
          {t('purch.price.propose')}
        </button>
      </div>
      <ErrorBanner message={error} />
      {isDraft && <p className="muted small">{t('purch.price.draftNote')}</p>}
      {result === null && (
        <p className="muted" role="status">
          {t(isDraft ? 'purch.price.noPriceDraft' : 'purch.price.noPrice')}
        </p>
      )}
      {result !== undefined && result !== null && (
        <p role="status" className="proposed">
          <strong>
            {priceText(result.unitPrice)} {result.currencyCode}
          </strong>
          {Number(result.discountPct) > 0 && <> · {t('purch.price.discountOf', { pct: qtyText(result.discountPct) })}</>}
          {' · '}
          {t(`purch.price.source.${result.source}` as TextKey)}
          {result.priceDate !== null && <> · {isoToRo(result.priceDate)}</>}
          {result.isConverted && <span className="pill warn">{t('purch.price.converted')}</span>}
        </p>
      )}
      <p className="muted small">{t('purch.price.order')}</p>
    </div>
  );
}
