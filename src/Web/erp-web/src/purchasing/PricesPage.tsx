import { useMemo, useState } from 'react';
import { NEW_MODE, useGuardedSelection } from '../components/useGuardedSelection';
import { useErrorStop } from '../components/useErrorStop';
import { useQueryClient } from '@tanstack/react-query';
import { useSearchParams } from 'react-router';
import { Plus, Trash2 } from 'lucide-react';
import { DateInput } from '../components/DateInput';
import { ErrorBanner } from '../components/Field';
import { unsavedChanges } from '../components/UnsavedChanges';
import { useExclusive } from '../components/useExclusive';
import { useMergedDraft } from '../components/useMergedDraft';
import { useServerAction } from '../components/useServerAction';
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
  type PriceListDetail,
  type PriceListRow,
  type ProposedPrice,
} from './pricesApi';
import { parseDecimal, problemText } from './purchasingApi';
import { todayIso } from '../format/date';
import { LoadError } from '../components/LoadError';
import { ambiguousNumberMessage } from '../format/typedNumber';

/** Lista citită, cu cheile liniilor date de locul lor (negative, deci altele decât ale liniilor adăugate): recitirea ei nu e o modificare. */
const savedList = (detail: PriceListDetail): ListDraft => {
  const list = draftOfList(detail);
  return { ...list, lines: list.lines.map((line, index) => ({ ...line, key: -(index + 1) })) };
};
/** Textul liniei fără cheie: spune dacă o linie din formular e una dintre cele salvate. */
const lineText = (line: LineDraft) => JSON.stringify({ ...line, key: 0 });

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
  return <ListEditor key={id} initial={savedList(detail.data)} onSaved={() => undefined} onGone={onGone} onCopy={onCopy} />;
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
  const stopped = useErrorStop();
  const queryClient = useQueryClient();
  const currencies = useCurrencies();
  const { id, status, rowVersion, ...fields } = initial.header;
  const isNew = id === null;
  const editable = status === PriceListStatus.draft;
  const server = { ...fields, lines: initial.lines };
  const { draft: values, base, isDirty: dirty, set, version, saved, reset } = useMergedDraft(server, rowVersion, undefined, editable);
  const { lines, ...header } = values;
  const h = { ...header, id, status, rowVersion: version };
  const draft: ListDraft = { header: h, lines };
  // Articolul variantelor alese aici, pentru setul de UM: completarea lui nu e o modificare a listei.
  const [itemOfVariant, setItemOfVariant] = useState<Readonly<Record<number, number>>>(() =>
    Object.fromEntries(initial.lines.flatMap((l) => (l.itemVariantId === null || l.itemId === null ? [] : [[l.itemVariantId, l.itemId]]))),
  );
  const itemOf = (l: LineDraft) => (l.itemVariantId === null ? null : (itemOfVariant[l.itemVariantId] ?? null));
  const { busy, error, setError, run } = useServerAction(priceKeys.all);
  const [tab, setTab] = useState<'lines' | 'header'>('lines');
  const [closingDate, setClosing] = useState<string | undefined>();
  // Lista închisă între timp de altcineva nu se mai închide o dată.
  const closing = status === PriceListStatus.active ? closingDate : undefined;
  const savedLines = new Set(initial.lines.map(lineText));
  /** Importul scrie antetul din formular și liniile din fișier: liniile și notele nesalvate s-ar pierde. */
  const importLoses = dirty && (h.notes !== initial.header.notes || lines.some((l) => !savedLines.has(lineText(l))));
  const errors = validateList(draft);
  const ambiguous = lines.flatMap((l) => [l.minQty, l.unitPrice, l.discountPct].map(ambiguousNumberMessage)).find((message) => message !== undefined);
  const [showErrors, setShowErrors] = useState(false);
  const shown: ListErrors = showErrors ? errors : { header: {}, lines: new Map() };
  const setLine = (key: number, patch: Partial<LineDraft>) => set({ lines: lines.map((l) => (l.key === key ? { ...l, ...patch } : l)) });
  const refresh = () => queryClient.invalidateQueries({ queryKey: priceKeys.all });

  // Selectorul isi declanseaza onChange si la montare: alegerea aceleiasi variante doar completeaza articolul (pentru setul de UM), fara sa
  // goleasca UM-ul si fara sa conteze ca modificare; abia o alta varianta reseteaza UM-ul.
  const pickVariant = (l: LineDraft, v: { id: number; label: string; itemId?: number } | undefined) => {
    if (v?.itemId !== undefined) setItemOfVariant({ ...itemOfVariant, [v.id]: v.itemId });
    if (v !== undefined && v.id === l.itemVariantId) return;
    setLine(l.key, { itemVariantId: v?.id ?? null, variantLabel: v?.label ?? '', uomId: null });
  };

  const save = () => {
    setShowErrors(true);
    if (stopped(hasErrors(errors))) {
      // Câmpurile marcate pot fi în celălalt tab, scos din pagină.
      const inHeader = Object.keys(errors.header).length > 0;
      if (tab === 'lines' ? errors.lines.size === 0 : !inHeader) setTab(inHeader ? 'header' : 'lines');
      return;
    }
    void run(
      async () => {
        const answer = await priceApi.save(toSaveList(draft));
        saved(values, answer.rowVersion);
        return answer;
      },
      'purch.price.saved',
      (answer) => {
        setShowErrors(false);
        onSaved(answer.id);
      },
    );
  };
  const cancel = () => {
    reset();
    setError(undefined);
    setShowErrors(false);
  };
  const activate = () =>
    void run(
      () => priceApi.activate(id ?? 0),
      (change) => (change.replacedLists > 0 ? t('purch.price.activatedReplaced', { count: change.replacedLists }) : t('purch.price.activated')),
    );
  const close = () =>
    void run(
      () => priceApi.close(id ?? 0, closing ?? today()),
      'purch.price.closed',
      () => setClosing(undefined),
    );
  /** Se șterge lista salvată: de ce e scris și nesalvat în fișă se întreabă întâi (UI-18). */
  const remove = () =>
    unsavedChanges.whenDiscarded(() => {
      cancel();
      // Fișa trece pe altă listă numai după recitirea lor: altfel s-ar putea redeschide chiar cea ștearsă.
      void run(() => priceApi.remove(id ?? 0), 'purch.price.deleted').then((done) => done === true && onGone?.());
    }, 'form');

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
                onChange={(p) => set({ partnerId: p?.id ?? null, partnerName: p?.name ?? '' })}
              />
            ) : (
              <input className="cell-input" value={h.partnerName} disabled readOnly />
            )}
            {headerError('partnerId')}
          </label>
          <label>
            {t('purch.price.code')}
            <input className="cell-input" value={h.code} maxLength={30} disabled={!editable} onChange={(e) => set({ code: e.target.value })} />
            {headerError('code')}
          </label>
          <label>
            {t('purch.price.name')}
            <input className="cell-input" value={h.name} maxLength={200} disabled={!editable} onChange={(e) => set({ name: e.target.value })} />
            {headerError('name')}
          </label>
          <label>
            {t('purch.price.currency')}
            <select className="cell-input" value={h.currencyCode} disabled={!editable} onChange={(e) => set({ currencyCode: e.target.value })}>
              {currencyOptions(currencies.data, h.currencyCode).map((o) => (
                <option key={o.value} value={o.value}>
                  {o.text}
                </option>
              ))}
            </select>
          </label>
          <label className="check">
            <input type="checkbox" checked={h.pricesIncludeVat} disabled={!editable} onChange={(e) => set({ pricesIncludeVat: e.target.checked })} />
            {t('purch.price.includesVat')}
          </label>
          <label>
            {t('purch.price.validFrom')}
            <DateInput value={h.validFrom} required disabled={!editable} onChange={(v) => set({ validFrom: v })} aria-label={t('purch.price.validFrom')} />
            {headerError('validFrom')}
          </label>
          <label>
            {t('purch.price.validTo')}
            <DateInput value={h.validTo} disabled={!editable} onChange={(v) => set({ validTo: v })} aria-label={t('purch.price.validTo')} />
            {headerError('validTo')}
          </label>
          <label className="wide">
            {t('purch.price.notes')}
            <textarea className="cell-input" rows={2} value={h.notes} maxLength={1000} disabled={!editable} onChange={(e) => set({ notes: e.target.value })} />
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
                        itemId={itemOf(l)}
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
                          onClick={() => set({ lines: lines.filter((x) => x.key !== l.key) })}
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
            <button type="button" className="btn ghost" onClick={() => set({ lines: [...lines, emptyLine()] })}>
              <Plus size={16} aria-hidden="true" /> {t('purch.price.addLine')}
            </button>
          )}
          {!editable && <p className="muted small">{t('purch.price.readOnly')}</p>}
        </>
      )}
      <ErrorBanner message={error} />
      {showErrors && hasErrors(errors) && (
        <p className="field-error" role="alert">
          {t('purch.price.err.fix')} {ambiguous}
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
        {!isNew && editable && (
          <button type="button" className="btn ghost" disabled={busy || !dirty} onClick={cancel}>
            {t('common.cancel')}
          </button>
        )}
        {!isNew && onCopy !== undefined && (
          <button
            type="button"
            className="btn ghost"
            onClick={() => {
              // Cu modificări, copia pornește de la lista salvată: ultima citită sau cea trimisă de ultima salvare.
              const { lines: savedLines, ...savedHeader } = dirty ? base : values;
              onCopy({ header: { ...h, ...savedHeader }, lines: savedLines.map((l) => ({ ...l, itemId: itemOf(l) })) });
            }}
          >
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
      {!isNew && <Simulation key={rowVersion} draft={draft} />}
      {editable && (
        <>
          <div hidden={importLoses}>
            <ImportPanel
              header={h}
              onDone={(importedId) => {
                const reread = refresh();
                if (importedId !== null) onSaved(importedId);
                return reread;
              }}
            />
          </div>
          {importLoses && (
            <div className="simulation">
              <h3>{t('purch.import.priceTitle')}</h3>
              <p className="muted small">{t('purch.price.saveFirst')}</p>
            </div>
          )}
        </>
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

  const exclusive = useExclusive({ blocksScreen: false });
  const run = exclusive(async () => {
    setError(undefined);
    try {
      setResult(
        (await priceApi.propose(h.partnerId ?? 0, date, h.currencyCode, { itemVariantId: variant?.id ?? 0, uomId: uomId ?? 0, qty: quantity })) ?? null,
      );
    } catch (e) {
      setResult(undefined);
      setError(problemText(e));
    }
  });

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
