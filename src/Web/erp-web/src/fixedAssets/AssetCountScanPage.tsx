import { useCallback, useEffect, useRef, useState } from 'react';
import { useQueryClient } from '@tanstack/react-query';
import { problemMessage, unwrap } from '../api/problem';
import { BarcodeCamera } from '../components/BarcodeCamera';
import { LoadError } from '../components/LoadError';
import { useNotifier } from '../components/Notifier';
import { t, type TextKey } from '../i18n';
import { formatDateTime } from '../format/date';
import { inputNumber } from '../format/money';
import { dateText } from '../sales/salesApi';
import {
  applyScan,
  downloadLists,
  matchesSearch,
  newScan,
  readQueue,
  rejectedScans,
  scanApi,
  scanCounters,
  scanKeys,
  storedList,
  storedScope,
  storeList,
  useScanScope,
  writeQueue,
  type QueuedScan,
  type ScanLine,
  type ScanList,
  type ScanScope,
} from './scanApi';
import { useExclusive } from '../components/useExclusive';
import { unsavedChanges, useUnsavedChanges } from '../components/UnsavedChanges';
import { useDraftGuard } from '../components/useDraftGuard';

const conditionKey = (c: number) => `fa.scan.condition.${String(c)}` as TextKey;

/**
 * Mijloace fixe › Inventariere › Scanare (m7-02, pasul M7.2): pagina de telefon a comisiei. Alegerea locației (din locațiile comisiei sau scanând
 * codul locației), lista așteptată, câmpul de scanare (terminalul trimite codul ca tastatură, Enter) și camera (ZXing), starea tehnică, cantitatea
 * numărată pe pozițiile OB, bunul fără etichetă și poza. Lista se păstrează pe telefon, scanările stau într-o coadă locală și pleacă la reconectare.
 * Pasul M7.7a: căutarea după cod, denumire sau serie (eticheta deteriorată), „Găsit, etichetă de reînnoit” și „Încheie locația”.
 */
export function AssetCountScanPage() {
  const scope = useScanScope();
  const [place, setPlace] = useState<ScanScope | undefined>();
  const [code, setCode] = useState('');
  const [downloading, setDownloading] = useState(false);
  const { notify } = useNotifier();
  // Fără legătură cu serverul: locațiile salvate la ultima încărcare (plan 5.1, E20).
  const places = scope.data ?? (scope.isError ? storedScope() : undefined);

  const downloadAll = async () => {
    if (scope.data === undefined) return;
    setDownloading(true);
    try {
      notify(t('fa.scan.downloaded', { count: await downloadLists(scope.data) }), 'success');
    } catch (e) {
      notify(problemMessage(e), 'error');
    } finally {
      setDownloading(false);
    }
  };

  const pick = () => {
    const key = code.trim().toUpperCase();
    const match = (places ?? []).find((s) => s.locationCode.toUpperCase() === key);
    if (match === undefined) notify(t('fa.scan.locationUnknown'), 'error');
    else {
      setPlace(match);
      setCode('');
    }
  };

  if (place !== undefined) return <ScanLocation place={place} onBack={() => setPlace(undefined)} />;
  return (
    <div className="page scan-page">
      <div className="crumb">
        {t('module.FixedAssets')} › {t('fa.menu.counting')} › {t('menu.faScan')}
      </div>
      <div className="head">
        <div>
          <h1>{t('menu.faScan')}</h1>
          <div className="sub2">{t('fa.scan.subtitle')}</div>
        </div>
      </div>
      <section className="card">
        {scope.isError && places === undefined && <LoadError message={scope.error.message} onRetry={() => void scope.refetch()} />}
        {scope.data === undefined && places !== undefined && <p className="muted small">{t('fa.scan.offlineScope')}</p>}
        {places?.length === 0 && <p className="muted">{t('fa.scan.noScope')}</p>}
        {places !== undefined && places.length > 0 && (
          <>
            <div className="toolbar-row">
              <input
                className="cell-input"
                placeholder={t('fa.scan.locationCode')}
                aria-label={t('fa.scan.locationCode')}
                value={code}
                onChange={(e) => setCode(e.target.value)}
                onKeyDown={(e) => {
                  if (e.key === 'Enter') pick();
                }}
              />
              <button type="button" className="btn" disabled={code.trim() === ''} onClick={pick}>
                {t('fa.scan.open')}
              </button>
              <button type="button" className="btn ghost" disabled={downloading || scope.data === undefined} onClick={() => void downloadAll()}>
                {t('fa.scan.downloadAll')}
              </button>
            </div>
            <ul className="plain-list">
              {places.map((s) => (
                <li key={`${String(s.assetCountId)}-${String(s.locationId)}`}>
                  <button type="button" className="link" onClick={() => setPlace(s)}>{`${s.locationCode} · ${s.locationName}`}</button>
                  {` — ${s.number} din ${dateText(s.countDate)} · ${t('fa.scan.committee', { no: s.committeeNo })} · `}
                  {t('fa.scan.foundOf', { found: s.found, expected: s.expected })}
                  {s.finishedAt != null && ` · ${t('fa.scan.finishedAt', { time: formatDateTime(s.finishedAt) })}`}
                  {storedList(s.assetCountId, s.locationId) !== undefined && ` · ${t('fa.scan.saved')}`}
                </li>
              ))}
            </ul>
          </>
        )}
      </section>
    </div>
  );
}

function ScanLocation({ place, onBack }: { readonly place: ScanScope; readonly onBack: () => void }) {
  const exclusive = useExclusive();
  const countId = place.assetCountId;
  const locationId = place.locationId;
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const [list, setList] = useState<ScanList | undefined>(() => storedList(countId, locationId));
  const [pending, setPending] = useState(() => readQueue().filter((q) => q.countId === countId).length);
  const [code, setCode] = useState('');
  const [camera, setCamera] = useState(false);
  const [open, setOpen] = useState<number | undefined>();
  const [extra, setExtra] = useState(false);
  const [loadError, setLoadError] = useState<string | undefined>();
  const [search, setSearch] = useState('');
  // Căutarea în tot inventarul (plan 5.1, E9): bunul cu eticheta deteriorată poate fi așteptat în altă locație.
  const [remote, setRemote] = useState<{ text: string; rows: Awaited<ReturnType<typeof scanApi.search>> } | undefined>();
  const [searching, setSearching] = useState(false);
  const [finishedAt, setFinishedAt] = useState(place.finishedAt ?? null);
  const [finishing, setFinishing] = useState(false);
  // Cantitatile scrise si netrimise, pe linie: stau aici, nu in rand, ca nici cautarea din lista sa nu le piarda (UI-18).
  const [quantities, setQuantities] = useState<ReadonlyMap<number, string>>(new Map());
  useUnsavedChanges([...quantities.values()].some((v) => v.trim() !== ''));
  const input = useRef<HTMLInputElement>(null);
  // Trimiterea în curs: „Încheie locația” o așteaptă, altfel ar găsi coada încă plină (scanarea tocmai trimisă) și ar refuza ca offline.
  const sending = useRef<Promise<void> | null>(null);
  // Scanările făcute înainte să sosească lista: rezultatul lor se anunță la prima listă primită (UI-11), dacă nu l-a anunțat sau refuzat serverul.
  const unannounced = useRef<QueuedScan[]>([]);

  const keep = useCallback((next: ScanList) => {
    storeList(next);
    setList(next);
  }, []);

  const announce = useCallback(
    (applied: ReturnType<typeof applyScan>, scan: QueuedScan) => {
      if (scan.labelRenewal === true && applied.line !== undefined) notify(t('fa.scan.labelRenewalSaved', { label: applied.line.labelCode }));
      else if (applied.outcome === 'found') notify(t('fa.scan.found', { label: applied.line?.labelCode ?? '' }));
      else if (applied.outcome === 'otherLocation')
        notify(t('fa.scan.otherLocation', { label: applied.line?.labelCode ?? '', location: applied.line?.expectedLocationName ?? '—' }));
      else if (applied.outcome === 'unknown') notify(t('fa.scan.checking', { code: scan.code ?? '' }));
      else notify(t('fa.scan.unlabeledSaved'));
    },
    [notify],
  );

  const load = useCallback(async () => {
    try {
      const fresh = await scanApi.list(countId, locationId);
      // Scanările încă în coadă se reaplică peste lista serverului.
      const queued = readQueue().filter((q) => q.countId === countId && q.locationId === locationId);
      keep(queued.reduce((l, q) => applyScan(l, q).list, fresh));
      setLoadError(undefined);
      for (const scan of unannounced.current.splice(0)) announce(applyScan(fresh, scan), scan);
    } catch (e) {
      setLoadError(problemMessage(e));
    }
  }, [countId, locationId, keep, announce]);

  const send = useCallback(async () => {
    const batch = readQueue()
      .filter((q) => q.countId === countId)
      .slice(0, 500);
    if (batch.length === 0) return;
    try {
      const response = await scanApi.send(countId, batch);
      // Serverul indisponibil (5xx): coada rămâne; o problemă a cererii (4xx) nu se rezolvă la retrimitere și scoate lotul din coadă.
      if (response.response.status >= 500) throw new Error('retry');
      let results;
      let refused: unknown;
      try {
        results = unwrap(response);
      } catch (e) {
        refused = e;
      }
      // Scanările refuzate pe rând ies singure, cu mesajul lor; celelalte din lot rămân și pleacă la pasul următor al trimiterii (R137).
      const rejected = refused === undefined ? undefined : rejectedScans(refused, batch);
      const removed = new Set(rejected?.keys() ?? batch.map((b) => b.scanId));
      writeQueue(readQueue().filter((q) => !removed.has(q.scanId)));
      if (refused !== undefined) {
        // Scanarea refuzată nu s-a salvat: lista care sosește după ea nu are voie să spună „găsit”.
        unannounced.current = unannounced.current.filter((q) => !removed.has(q.scanId));
        if (rejected === undefined) notify(problemMessage(refused), 'error');
        for (const scan of batch.filter((b) => rejected?.has(b.scanId))) {
          const what = scan.code ?? scan.description ?? t('fa.scan.unlabeled');
          notify(t('fa.scan.rejected', { what, reason: [...new Set(rejected?.get(scan.scanId))].join(' ') }), 'error');
        }
      }
      if (results !== undefined) {
        // Rezultatul unei retrimiteri (duplicate) s-a spus deja, în afară de scanările care încă își așteaptă mesajul.
        const waiting = new Set(unannounced.current.map((q) => q.scanId));
        const news = results.filter((r) => !r.duplicate || waiting.has(r.scanId));
        // „Găsit” (1) se anunță la sosirea listei; pe celelalte le spun mesajele de mai jos.
        const told = new Set(news.filter((r) => r.resultKind !== 1).map((r) => r.scanId));
        unannounced.current = unannounced.current.filter((q) => !told.has(q.scanId));
        const other = news.filter((r) => r.resultKind === 2);
        for (const r of other) notify(t('fa.scan.otherLocation', { label: r.labelCode ?? '', location: r.expectedLocationName ?? '—' }));
        for (const r of news.filter((x) => x.alreadyFoundCommitteeNo !== null)) {
          notify(t('fa.scan.alreadyFound', { label: r.labelCode ?? '', no: r.alreadyFoundCommitteeNo ?? 0 }));
        }
        for (const r of news.filter((x) => x.resultKind === 5)) {
          notify(t('fa.scan.component', { code: r.code ?? '', label: r.labelCode ?? '', name: r.name ?? '' }));
        }
        const extras = news.filter((r) => r.resultKind === 3);
        for (const r of extras) notify(t('fa.scan.extra', { code: r.code ?? '' }));
      }
      await load();
      void queryClient.invalidateQueries({ queryKey: scanKeys.scope() });
    } catch {
      // Fără rețea: coada rămâne și pleacă la reconectare.
    } finally {
      setPending(readQueue().filter((q) => q.countId === countId).length);
    }
  }, [countId, load, notify, queryClient]);

  // Coada pleacă lot după lot cât timp fiecare trimitere o micșorează: scanarea făcută cât timp pleca cea dinainte pleacă imediat după ea,
  // nu la următoarea scanare sau la temporizator (R136). Fără progres (fără rețea, server indisponibil), se oprește până la următoarea încercare.
  const drain = useCallback(async () => {
    const waiting = () => readQueue().filter((q) => q.countId === countId).length;
    for (let before = waiting(); before > 0 && navigator.onLine;) {
      await send();
      const after = waiting();
      if (after >= before) return;
      before = after;
    }
  }, [countId, send]);

  const flush = useCallback(async () => {
    if (sending.current !== null) {
      await sending.current;
      // Ce s-a pus în coadă după ultima verificare a trimiterii de mai sus pleacă acum; altfel așteaptă trimiterea pornită de alt apel.
      if (sending.current !== null) {
        await sending.current;
        return;
      }
    }
    if (!navigator.onLine) return;
    sending.current = drain();
    try {
      await sending.current;
    } finally {
      sending.current = null;
    }
  }, [drain]);

  useEffect(() => {
    // Prima încărcare și trimiterea cozii pornesc din callback-uri (temporizator, reconectare), nu direct din efect.
    const first = window.setTimeout(() => void load().then(flush), 0);
    const online = () => void flush();
    window.addEventListener('online', online);
    const timer = window.setInterval(online, 30000);
    return () => {
      window.clearTimeout(first);
      window.removeEventListener('online', online);
      window.clearInterval(timer);
    };
  }, [load, flush]);

  const record = useCallback(
    (fields: Parameters<typeof newScan>[2]) => {
      const scan: QueuedScan = newScan(countId, locationId, fields);
      writeQueue([...readQueue(), scan]);
      // Serverul redeschide locația încheiată la o scanare nouă.
      setFinishedAt(null);
      setPending(readQueue().filter((q) => q.countId === countId).length);
      if (list !== undefined) {
        const applied = applyScan(list, scan);
        keep(applied.list);
        announce(applied, scan);
      } else if (scan.code === null) notify(t('fa.scan.unlabeledSaved'));
      else {
        unannounced.current.push(scan);
        notify(t('fa.scan.waitingList', { code: scan.code }));
      }
      void flush();
      return scan;
    },
    [countId, locationId, list, keep, notify, announce, flush],
  );

  const searchAll = async () => {
    const text = search.trim();
    setSearching(true);
    try {
      setRemote({ text, rows: await scanApi.search(countId, text) });
    } catch (e) {
      notify(problemMessage(e), 'error');
    } finally {
      setSearching(false);
    }
  };

  const scanCode = useCallback(
    (value: string) => {
      if (value.trim() !== '') record({ code: value });
    },
    [record],
  );

  const submit = () => {
    scanCode(code);
    setCode('');
    input.current?.focus();
  };

  // Fara `useExclusive`: poza si coada pleaca in fundal, iar scanarea trebuie sa continue cat raspunde serverul.
  const photo = async (scan: QueuedScan, file: File) => {
    await flush();
    if (readQueue().some((q) => q.scanId === scan.scanId)) {
      notify(t('fa.scan.photoOffline'), 'error');
      return;
    }
    try {
      await scanApi.photo(countId, scan.scanId, file);
      notify(t('fa.scan.photoSaved'));
      await load();
    } catch (e) {
      notify(problemMessage(e), 'error');
    }
  };

  const finish = async () => {
    if (!(await unsavedChanges.confirmDiscard('form'))) return;
    setQuantities(new Map());
    if (counters !== undefined && counters.missing > 0 && !window.confirm(t('fa.scan.finishConfirm', { count: counters.missing }))) return;
    setFinishing(true);
    try {
      await flush();
      if (!navigator.onLine || readQueue().some((q) => q.countId === countId)) {
        notify(t('fa.scan.finishOffline'), 'error');
        return;
      }
      const result = await scanApi.finish(countId, locationId);
      setFinishedAt(result.finishedAt);
      notify(t('fa.scan.finished', { found: result.found, expected: result.expected, missing: result.missing }));
      void queryClient.invalidateQueries({ queryKey: scanKeys.scope() });
    } catch (e) {
      notify(problemMessage(e), 'error');
    } finally {
      setFinishing(false);
    }
  };

  const counters = list === undefined ? undefined : scanCounters(list);
  const visible = list === undefined ? [] : list.lines.filter((l) => matchesSearch(l, search));
  return (
    <div className="page scan-page">
      <div className="crumb">
        {t('module.FixedAssets')} › {t('fa.menu.counting')} › {t('menu.faScan')}
      </div>
      <div className="scan-head">
        <div>
          <b>{place.locationName}</b>
          <div className="muted">
            {`${place.number} · ${t('fa.scan.committee', { no: place.committeeNo })} · ${place.committeeName}`}
            {finishedAt !== null && ` · ${t('fa.scan.finishedAt', { time: formatDateTime(finishedAt) })}`}
          </div>
        </div>
        <button type="button" className="btn small" onClick={() => unsavedChanges.whenDiscarded(onBack, 'form')}>
          {t('fa.scan.otherPlace')}
        </button>
      </div>
      {loadError !== undefined && list === undefined && <LoadError message={loadError} onRetry={() => void load()} />}
      {camera && <BarcodeCamera onCode={scanCode} />}
      <div className="toolbar-row">
        <input
          ref={input}
          className="cell-input"
          placeholder={t('fa.scan.code')}
          aria-label={t('fa.scan.code')}
          value={code}
          autoFocus
          onChange={(e) => setCode(e.target.value)}
          onKeyDown={(e) => {
            if (e.key === 'Enter') submit();
          }}
        />
        <button type="button" className="btn" disabled={code.trim() === ''} onClick={submit}>
          {t('fa.scan.scan')}
        </button>
        <button type="button" className={camera ? 'btn primary' : 'btn'} aria-pressed={camera} onClick={() => setCamera(!camera)}>
          {t('fa.scan.camera')}
        </button>
      </div>
      {counters !== undefined && (
        <div className="scan-counters">
          <span>
            <b>{t('fa.scan.foundOf', { found: counters.found, expected: counters.expected })}</b>
          </span>
          <span className={counters.missing > 0 ? 'neg' : undefined}>{t('fa.scan.missing', { count: counters.missing })}</span>
          <span className="muted">{t('fa.scan.pending', { count: pending })}</span>
        </div>
      )}
      {list !== undefined && (
        <input
          className="cell-input"
          type="search"
          placeholder={t('fa.scan.search')}
          aria-label={t('fa.scan.search')}
          value={search}
          onChange={(e) => setSearch(e.target.value)}
        />
      )}
      {list !== undefined && search.trim() !== '' && visible.length === 0 && <p className="muted">{t('fa.scan.noMatch')}</p>}
      {list !== undefined && search.trim().length >= 2 && (
        <div className="scan-actions">
          <button type="button" className="btn ghost" disabled={searching} onClick={() => void searchAll()}>
            {t('fa.scan.searchAll')}
          </button>
        </div>
      )}
      {remote !== undefined && remote.text === search.trim() && (
        <ul className="scan-list" aria-label={t('fa.scan.searchAllResults')}>
          {remote.rows.length === 0 && <li className="muted">{t('fa.scan.noMatch')}</li>}
          {remote.rows.map((r) => (
            <li key={r.lineId} className="scan-row">
              <div className="scan-text">
                <b>{r.labelCode}</b>
                <div className="muted">{[r.name, r.serialNumber, r.expectedLocationName].filter((v) => v != null && v !== '').join(' · ')}</div>
              </div>
              <button
                type="button"
                className="btn small"
                onClick={() => {
                  record({ code: r.labelCode, labelRenewal: true });
                  setRemote(undefined);
                  void flush().then(load);
                }}
              >
                {t('fa.scan.labelRenewalHere')}
              </button>
            </li>
          ))}
        </ul>
      )}
      {list !== undefined && (
        <ul className="scan-list" aria-label={t('fa.scan.listLabel')}>
          {visible.map((l) => (
            <ScanRow
              key={l.id}
              line={l}
              locationId={locationId}
              open={open === l.id}
              qty={quantities.get(l.id) ?? ''}
              onQty={(text) => setQuantities((current) => new Map(current).set(l.id, text))}
              onToggle={() => setOpen(open === l.id ? undefined : l.id)}
              onRecord={record}
              onPhoto={(s, f) => void photo(s, f)}
            />
          ))}
          {search.trim() === '' &&
            list.extras.map((x) => (
              <li key={x.scanId} className="scan-row">
                <span className="scan-mark warn">?</span>
                <div className="scan-text">
                  <b>{x.code ?? t('fa.scan.unlabeled')}</b>
                  <div className="muted">{x.description ?? t('fa.scan.extraHint')}</div>
                </div>
                <span className="scan-state warn">
                  {t(x.resultKind === 4 ? 'fa.scan.unlabeled' : 'fa.scan.extraState')}
                  {x.photoAttachmentId !== null ? ' · 📷' : ''}
                </span>
              </li>
            ))}
        </ul>
      )}
      {extra ? (
        <UnlabeledForm
          onCancel={() => setExtra(false)}
          onSave={(fields, file) => {
            const scan = record(fields);
            setExtra(false);
            if (file !== undefined) void photo(scan, file);
          }}
        />
      ) : (
        <div className="scan-actions">
          <button type="button" className="btn ghost" onClick={() => setExtra(true)}>
            {t('fa.scan.addUnlabeled')}
          </button>
          <button type="button" className="btn" disabled={finishing} onClick={() => void exclusive(finish)()}>
            {t('fa.scan.finish')}
          </button>
        </div>
      )}
    </div>
  );
}

function ScanRow({
  line,
  locationId,
  open,
  qty,
  onQty,
  onToggle,
  onRecord,
  onPhoto,
}: {
  readonly line: ScanLine;
  readonly locationId: number;
  readonly open: boolean;
  /** Cantitatea scrisa si netrimisa a liniei. */
  readonly qty: string;
  readonly onQty: (text: string) => void;
  readonly onToggle: () => void;
  readonly onRecord: (fields: Parameters<typeof newScan>[2]) => QueuedScan;
  readonly onPhoto: (scan: QueuedScan, file: File) => void;
}) {
  const here = line.expectedLocationId === locationId;
  const scanned = line.scannedAt !== null;
  const elsewhere = scanned && line.foundLocationId !== null && line.foundLocationId !== locationId;
  const state = !scanned
    ? t('fa.scan.missingState')
    : !here
      ? t('fa.scan.otherState', { location: line.expectedLocationName ?? '—' })
      : line.lineKind === 2
        ? `${Number(line.foundQuantity ?? 0).toLocaleString('ro-RO')} / ${Number(line.expectedQuantity).toLocaleString('ro-RO')}`
        : t('fa.scan.foundState') + (line.condition !== null ? ` · ${t(conditionKey(line.condition))}` : '');
  const renewal = line.labelRenewal ? ` · ${t('fa.scan.labelRenewalState')}` : '';
  const mark = !scanned ? 'neg' : here && !elsewhere ? 'pos' : 'warn';
  return (
    <li className="scan-row">
      <span className={`scan-mark ${mark}`}>{!scanned ? '✕' : mark === 'pos' ? '✓' : '!'}</span>
      <button type="button" className="scan-text link" aria-expanded={open} onClick={onToggle}>
        <b>{line.labelCode}</b>
        <div className="muted">
          {line.name}
          {line.serialNumber != null ? ` · ${t('fa.scan.serial', { serial: line.serialNumber })}` : ''}
          {line.isConserved ? ` · ${t('fa.inv.conserved')}` : ''}
          {line.checkMode === 2 ? ` · ${t('fa.scan.documentary')}` : ''}
        </div>
      </button>
      <span className={`scan-state ${mark}`}>
        {state}
        {renewal}
      </span>
      {open && (
        <div className="scan-detail">
          <div className="chips-row">
            {[1, 2, 3, 4].map((c) => (
              <button
                key={c}
                type="button"
                className={line.condition === c ? 'chip on' : 'chip'}
                onClick={() => onRecord({ code: line.labelCode, condition: c })}
              >
                {t(conditionKey(c))}
              </button>
            ))}
          </div>
          {/* Plan 5.1 (E9b): și obiectul de inventar pe bucată (poziția cu un singur exemplar). */}
          {(line.lineKind === 1 || (line.lineKind === 2 && Number(line.expectedQuantity) === 1)) && (
            <button type="button" className="btn small" disabled={line.labelRenewal} onClick={() => onRecord({ code: line.labelCode, labelRenewal: true })}>
              {t('fa.scan.labelRenewal')}
            </button>
          )}
          {line.lineKind === 2 && (
            <div className="toolbar-row">
              <input
                className="cell-input num"
                inputMode="decimal"
                placeholder={t('fa.scan.countedQty')}
                aria-label={t('fa.scan.countedQty')}
                value={qty}
                onChange={(e) => onQty(e.target.value)}
              />
              <button
                type="button"
                className="btn small"
                disabled={!/^\d+([.,]\d+)?$/.test(qty.trim()) || Number.isNaN(inputNumber(Number(qty.trim().replace(',', '.'))))}
                onClick={() => {
                  onRecord({ code: line.labelCode, quantity: Number(qty.trim().replace(',', '.')) });
                  onQty('');
                }}
              >
                {t('fa.scan.setQty')}
              </button>
            </div>
          )}
          <label className="btn small">
            {t('fa.scan.photo')}
            <input
              type="file"
              accept="image/jpeg,image/png"
              capture="environment"
              hidden
              onChange={(e) => {
                const file = e.target.files?.[0];
                if (file !== undefined) onPhoto(onRecord({ code: line.labelCode }), file);
                e.target.value = '';
              }}
            />
          </label>
        </div>
      )}
    </li>
  );
}

function UnlabeledForm({
  onSave,
  onCancel,
}: {
  readonly onSave: (fields: Parameters<typeof newScan>[2], file: File | undefined) => void;
  readonly onCancel: () => void;
}) {
  const [description, setDescription] = useState('');
  const [condition, setCondition] = useState<number | null>(null);
  const [file, setFile] = useState<File | undefined>();
  // Poza facuta la fata locului nu se mai poate reface dupa plecare, deci intra si ea in garda.
  useDraftGuard([description, condition, file?.name]);
  return (
    <section className="card">
      <h2 className="form-title">{t('fa.scan.addUnlabeled')}</h2>
      <label className="field">
        <span>{t('fa.scan.description')}</span>
        <input className="cell-input" maxLength={400} value={description} onChange={(e) => setDescription(e.target.value)} />
      </label>
      <div className="chips-row">
        {[1, 2, 3, 4].map((c) => (
          <button key={c} type="button" className={condition === c ? 'chip on' : 'chip'} onClick={() => setCondition(condition === c ? null : c)}>
            {t(conditionKey(c))}
          </button>
        ))}
      </div>
      <label className="btn small">
        {file === undefined ? t('fa.scan.photo') : file.name}
        <input type="file" accept="image/jpeg,image/png" capture="environment" hidden onChange={(e) => setFile(e.target.files?.[0])} />
      </label>
      <div className="actions">
        <button type="button" className="btn primary" disabled={description.trim() === ''} onClick={() => onSave({ description, condition }, file)}>
          {t('common.save')}
        </button>
        <button type="button" className="btn ghost" onClick={onCancel}>
          {t('common.cancel')}
        </button>
      </div>
    </section>
  );
}
