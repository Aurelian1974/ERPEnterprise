import { useId, useState } from 'react';
import { ApiError } from '../api/problem';
import { ErrorBanner } from '../components/Field';
import { unsavedChanges, useUnsavedChanges } from '../components/UnsavedChanges';
import { useErrorStop } from '../components/useErrorStop';
import { useServerAction } from '../components/useServerAction';
import { VariantPicker } from '../inventory/LotPickers';
import { t } from '../i18n';
import { useItem } from '../items/itemApi';
import { CostTargetFields } from './CostTargetFields';
import { catalogKeys } from './catalogApi';
import { PATTERN_LENGTH, commonProposal, commonTargets, commonUom, lineUnits, suggestPattern, type PickedItem } from './inboxMatch';
import { MATCH_STEP_LABEL, VAT_CATEGORY_LABEL, invoiceApi, invoiceKeys, type InboxDetail, type InboxLine } from './invoicesApi';
import { priceText, qtyText } from './pricesApi';
import { UomReadError, UomSelect } from './UomSelect';

/** Raza gărzii formularului de potrivire: debifarea ultimei linii întreabă numai de el, nu și de motivul ignorării. */
const MATCH_FORM = 'card:inbox-match';

/**
 * Liniile elementului deschis din inbox (A5 4.1, ecranul a5-01), cu articolul găsit, pasul care l-a găsit și sursa propusă. Cu `canMatch`, liniile se bifează și se
 * potrivesc împreună cu un articol (R312): și cele deja potrivite, pentru confirmarea unei propuneri sau corectarea unei greșeli. `round` golește formularul după
 * o acțiune a elementului; bifele rămân.
 */
export function InboxLines({
  detail,
  canMatch,
  canRule,
  round,
  onMatched,
}: {
  readonly detail: InboxDetail;
  readonly canMatch: boolean;
  readonly canRule: boolean;
  readonly round: number;
  readonly onMatched: () => void;
}) {
  const [chosen, setChosen] = useState<ReadonlySet<number>>(new Set());
  const lines = detail.lines;
  const picked = canMatch ? lines.filter((l) => chosen.has(l.id)) : [];
  /** Fără nicio linie aleasă formularul dispare, deci ce e scris în el se pierde numai cu acordul utilizatorului. */
  const choose = (ids: readonly number[]) => {
    const apply = () => setChosen(new Set(ids));
    if (ids.length > 0) apply();
    else unsavedChanges.whenDiscarded(apply, MATCH_FORM);
  };
  const pickedIds = picked.map((l) => l.id);
  const toggle = (id: number) => choose(pickedIds.includes(id) ? pickedIds.filter((x) => x !== id) : [...pickedIds, id]);
  const isAll = lines.length > 0 && picked.length === lines.length;
  return (
    <>
      <table className="simple">
        <thead>
          <tr>
            {canMatch && (
              <th scope="col">
                <input type="checkbox" aria-label={t('purch.inbox.match.all')} checked={isAll} onChange={() => choose(isAll ? [] : lines.map((l) => l.id))} />
              </th>
            )}
            <th scope="col">#</th>
            <th scope="col">{t('purch.inbox.col.supplierItem')}</th>
            <th scope="col" className="num">
              {t('purch.invoice.col.qty')}
            </th>
            <th scope="col" className="num">
              {t('purch.invoice.col.price')}
            </th>
            <th scope="col">{t('purch.inbox.col.vat')}</th>
            <th scope="col">{t('purch.inbox.col.item')}</th>
            <th scope="col">{t('purch.inbox.col.source')}</th>
          </tr>
        </thead>
        <tbody>
          {lines.map((l) => (
            <tr key={l.id}>
              {canMatch && (
                <td>
                  <input
                    type="checkbox"
                    aria-label={t('purch.inbox.match.line', { line: l.lineNo, name: l.name })}
                    checked={chosen.has(l.id)}
                    onChange={() => toggle(l.id)}
                  />
                </td>
              )}
              <td>{l.lineNo}</td>
              <td>
                {l.name} <span className="muted small">{l.sellerItemCode ?? l.gtin ?? ''}</span>
              </td>
              <td className="num">
                {qtyText(l.qty)} {l.uneceCode ?? ''}
              </td>
              <td className="num">{priceText(l.unitPrice)}</td>
              <td>
                <InboxLineVat line={l} />
              </td>
              <td>
                <InboxLineItem line={l} />
              </td>
              <td>{l.sourceNumber ?? '—'}</td>
            </tr>
          ))}
        </tbody>
      </table>
      {picked.length > 0 && (
        <MatchForm
          key={round}
          detail={detail}
          lines={picked}
          canRule={canRule}
          onMatched={() => {
            setChosen(new Set());
            onMatched();
          }}
        />
      )}
    </>
  );
}

/** Articolul nostru și UM-ul lui, cu pasul care l-a găsit („sigur” sau numai propus) și cu centrul de cost și proiectul aduse de regula pe denumire. */
function InboxLineItem({ line }: { readonly line: InboxLine }) {
  if (line.itemVariantId === null) return <span className="pill warn">{t('purch.inbox.unmatched')}</span>;
  const isCertain = line.confidence === 2;
  const details = [
    t(MATCH_STEP_LABEL[line.matchStep ?? 0] ?? 'purch.inbox.step.0'),
    line.costCenterCode === null ? null : t('purch.inbox.costCenter', { code: line.costCenterCode }),
    line.projectCode === null ? null : t('purch.inbox.project', { code: line.projectCode }),
  ].filter((x) => x !== null);
  return (
    <>
      <strong>{line.variantCode}</strong> {line.variantName}
      {line.uomCode === null ? ' ' : ` · ${line.uomCode} `}
      <span className={isCertain ? 'pill ok' : 'pill info'}>{t(isCertain ? 'purch.inbox.certain' : 'purch.inbox.probable')}</span>
      <div className="muted small">{details.join(' · ')}</div>
    </>
  );
}

/**
 * TVA-ul scris de furnizor pe linie (A5 4.7, R303): procentul sau categoria, motivul scutirii, avertizarea când articolul de stoc are altă cotă (rămâne cea a
 * furnizorului) și cota care lipsește din nomenclator, din cauza căreia factura nu se poate înregistra. La furnizorul din altă țară serverul nu trimite niciuna:
 * linia ia cota sursei sau a articolului.
 */
function InboxLineVat({ line }: { readonly line: InboxLine }) {
  const category = VAT_CATEGORY_LABEL[line.vatCategory];
  const reason = [line.vatExemptionReasonCode, line.vatExemptionReason].filter((x) => x !== null).join(' · ');
  return (
    <>
      {category === undefined ? `${qtyText(line.vatRatePct)}%` : t(category)}
      {reason !== '' && <div className="muted small">{reason}</div>}
      {!line.vatRateKnown && (
        <div>
          <span className="pill bad nowrap">{t('purch.inbox.vat.unknown')}</span>
        </div>
      )}
      {line.itemVatRatePct !== null && (
        <div>
          <span className="pill warn nowrap">{t('purch.inbox.vat.itemRate', { pct: qtyText(line.itemVatRatePct) })}</span>
        </div>
      )}
    </>
  );
}

/** Un UM și articolul pentru care e valabil: la alt articol (ales sau adus de alte bife) nu se mai folosește. */
interface ItemUom {
  readonly variantId: number;
  readonly uomId: number | null;
}

/** UM-ul ales de om, cu unitățile liniilor de atunci: la marfă, o linie bifată apoi în altă unitate cere alegerea din nou. */
interface ChosenUom extends ItemUom {
  readonly units: readonly string[];
}

/** Ce a ales sau a scris omul; `undefined` = neatins, deci se arată propunerea (articolul, UM-ul și centrul de cost ale liniilor, bifa firmei, tiparul). */
interface MatchDraft {
  readonly item: PickedItem | null | undefined;
  readonly uom: ChosenUom | undefined;
  readonly remember: boolean | undefined;
  readonly isPattern: boolean;
  readonly pattern: string | undefined;
  readonly costCenterId: number | null | undefined;
  readonly projectId: number | null | undefined;
}
const untouched: MatchDraft = {
  item: undefined,
  uom: undefined,
  remember: undefined,
  isPattern: false,
  pattern: undefined,
  costCenterId: undefined,
  projectId: undefined,
};

/**
 * Potrivirea liniilor bifate cu un articol al nostru (A1 4.3, R312). Se ține minte codul sau denumirea fiecărei linii ori, pentru cine scrie catalogul furnizorului,
 * un tipar de denumire cu centrul de cost și proiectul lui.
 */
function MatchForm({
  detail,
  lines,
  canRule,
  onMatched,
}: {
  readonly detail: InboxDetail;
  readonly lines: readonly InboxLine[];
  readonly canRule: boolean;
  readonly onMatched: () => void;
}) {
  const [draft, setDraft] = useState(untouched);
  /** UM-ul de bază pus de listă la articolul ales; nu e o alegere a omului, deci nu intră în gardă. */
  const [offered, setOffered] = useState<ItemUom>();
  const [showErrors, setShowErrors] = useState(false);
  /** Refuzul serverului pentru tiparul trimis (nu prinde o linie aleasă), arătat la câmpul lui cât tiparul și liniile sunt cele refuzate. */
  const [refused, setRefused] = useState<{ readonly sent: string; readonly message: string }>();
  const patternErrorId = useId();
  const stopped = useErrorStop();
  const partnerId = detail.header.partnerId ?? 0;
  const { busy, error, run } = useServerAction(invoiceKeys.all, catalogKeys.items(partnerId).slice(0, 2), catalogKeys.rules(partnerId));
  const proposal = commonProposal(lines);
  const item = draft.item === undefined ? proposal : (draft.item ?? undefined);
  // Articolul care nu ține stoc ia UM-ul lui oricare ar fi unitatea furnizorului; la marfă, un singur UM pentru unități diferite se alege de om.
  const isStockable = useItem(item?.itemId).data?.isStockable !== false;
  const known = item === undefined ? undefined : commonUom(lines, item.id);
  const isMixed = known === 'mixed' && isStockable;
  const uomOf = (uom: ItemUom | undefined) => (uom !== undefined && uom.variantId === item?.id ? uom.uomId : null);
  const usualUomId = typeof known === 'number' ? known : isMixed ? null : uomOf(offered);
  const units = lineUnits(lines);
  const isChoiceValid = !isStockable || units.every((unit) => draft.uom?.units.includes(unit));
  const chosen = uomOf(draft.uom);
  // Ales pentru o parte dintre liniile de acum, care sunt în unități diferite: se cere din nou, nu se înlocuiește pe tăcute cu propunerea.
  const isAskedAgain = chosen !== null && !isChoiceValid && new Set(units).size > 1;
  const uomId = isAskedAgain ? null : ((isChoiceValid ? chosen : null) ?? usualUomId);
  const remember = draft.remember ?? detail.rememberMatches;
  const isPattern = remember && canRule && draft.isPattern;
  const suggested = suggestPattern(lines.map((l) => l.name));
  const pattern = draft.pattern ?? suggested;
  const targets = commonTargets(lines);
  const costCenterId = draft.costCenterId === undefined ? targets.costCenterId : draft.costCenterId;
  const projectId = draft.projectId === undefined ? targets.projectId : draft.projectId;
  // Alegerea adusă înapoi la propunere (articolul șters, bifa pusă la loc) nu e o modificare de care să se întrebe.
  const isChanged =
    item?.id !== proposal?.id ||
    uomId !== usualUomId ||
    remember !== detail.rememberMatches ||
    isPattern ||
    pattern !== suggested ||
    costCenterId !== targets.costCenterId ||
    projectId !== targets.projectId;
  const guard = useUnsavedChanges(isChanged, MATCH_FORM);
  const set = (patch: Partial<MatchDraft>) => setDraft((old) => ({ ...old, ...patch }));
  const setUom = (put: (uom: ChosenUom) => void) => (id: number | null) => {
    if (item !== undefined) put({ variantId: item.id, uomId: id, units });
  };
  const isPatternEmpty = isPattern && pattern.replaceAll('*', '').trim() === '';
  const sent = JSON.stringify([pattern, lines.map((l) => l.id)]);
  const refusal = refused?.sent === sent ? refused.message : undefined;
  const patternError = refusal ?? (showErrors && isPatternEmpty ? t('purch.inbox.match.err.pattern') : undefined);
  const missing =
    item === undefined
      ? 'purch.inbox.match.err.item'
      : uomId !== null
        ? undefined
        : isMixed || isAskedAgain
          ? 'purch.inbox.match.err.mixedUom'
          : 'purch.inbox.match.err.uom';

  const save = () => {
    setShowErrors(true);
    setRefused(undefined);
    if (stopped(missing !== undefined || isPatternEmpty) || item === undefined) return;
    void run(
      async () => {
        try {
          return await invoiceApi.matchInbox({
            itemId: detail.header.id,
            lineIds: lines.map((l) => l.id),
            itemVariantId: item.id,
            uomId,
            remember,
            pattern: isPattern ? pattern.trim() : null,
            costCenterId: isPattern ? costCenterId : null,
            projectId: isPattern ? projectId : null,
          });
        } catch (e) {
          if (!(e instanceof ApiError) || Object.keys(e.fieldErrors).join() !== 'pattern') throw e;
          // Refuzul stă numai la câmp; în bara de sus ar rămâne și după corectarea tiparului.
          setRefused({ sent, message: e.message });
          return false;
        }
      },
      'purch.inbox.match.done',
      () => {
        guard.markClean();
        onMatched();
      },
    );
  };

  return (
    <div className="simulation" role="group" aria-label={t('purch.inbox.match.title')}>
      <h3>{t('purch.inbox.match.title')}</h3>
      <p className="muted small">{t('purch.inbox.match.help', { lines: lines.map((l) => l.lineNo).join(', ') })}</p>
      <ErrorBanner message={error} />
      <div className="form-grid">
        <label>
          {t('purch.inbox.col.item')}
          <VariantPicker kind="all" value={item} onChange={(v) => set({ item: v ?? null, uom: undefined })} />
        </label>
        <label>
          {t('purch.cat.col.uom')}
          <UomSelect
            itemId={item?.itemId ?? null}
            value={uomId}
            disabled={item === undefined}
            label={t('purch.cat.col.uom')}
            invalid={showErrors && item !== undefined && uomId === null}
            mustChoose={isMixed || isAskedAgain}
            onChange={setUom((uom) => set({ uom }))}
            onSuggest={setUom(setOffered)}
          />
        </label>
        <label className="check">
          <input type="checkbox" checked={remember} onChange={(e) => set({ remember: e.target.checked })} />
          {t('purch.inbox.match.remember')}
        </label>
        {remember && canRule && (
          <label>
            {t('purch.inbox.match.how')}
            <select className="cell-input" value={isPattern ? 'pattern' : 'line'} onChange={(e) => set({ isPattern: e.target.value === 'pattern' })}>
              <option value="line">{t('purch.inbox.match.how.line')}</option>
              <option value="pattern">{t('purch.inbox.match.how.pattern')}</option>
            </select>
          </label>
        )}
        {isPattern && (
          <>
            <div>
              <label>
                {t('purch.cat.rule.pattern')}
                <input
                  className="cell-input"
                  maxLength={PATTERN_LENGTH}
                  placeholder={t('purch.cat.rule.patternExample')}
                  value={pattern}
                  aria-invalid={patternError !== undefined}
                  aria-describedby={patternError === undefined ? undefined : patternErrorId}
                  onChange={(e) => set({ pattern: e.target.value })}
                />
              </label>
              {patternError !== undefined && (
                <p id={patternErrorId} className="field-error" role="alert">
                  {patternError}
                </p>
              )}
            </div>
            <CostTargetFields value={{ costCenterId, projectId }} saved={targets} onChange={set} />
          </>
        )}
      </div>
      <UomReadError itemIds={[item?.itemId]} />
      {showErrors && missing !== undefined && (
        <p className="field-error" role="alert">
          {t(missing)}
        </p>
      )}
      <div className="actions">
        <button type="button" className="btn primary" disabled={busy} onClick={save}>
          {t('purch.inbox.match.act')}
        </button>
      </div>
    </div>
  );
}
