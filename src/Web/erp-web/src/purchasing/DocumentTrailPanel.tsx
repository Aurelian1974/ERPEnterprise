import { compareDecimals } from '../format/money';
import { useState, type ReactNode } from 'react';
import { ArrowDown, ArrowUp } from 'lucide-react';
import { t, type TextKey } from '../i18n';
import { qtyText } from './pricesApi';
import { problemText } from './purchasingApi';
import { LinkState, groupTotals, trailSteps, useDocumentTrail, type DocumentRef, type TrailStep } from './trailApi';
import { LoadError } from '../components/LoadError';

const TYPE_LABEL: Record<string, TextKey> = {
  'Purchasing.PurchaseRequest': 'purch.docType.PurchaseRequest',
  'Purchasing.PurchaseNeed': 'purch.docType.PurchaseNeed',
  'Purchasing.RequestForQuotation': 'purch.docType.RequestForQuotation',
  'Purchasing.SupplierQuotation': 'purch.docType.SupplierQuotation',
  'Purchasing.PurchaseOrder': 'purch.docType.PurchaseOrder',
  'Purchasing.SupplierDeliveryNote': 'purch.docType.SupplierDeliveryNote',
  'Purchasing.GoodsReceipt': 'purch.docType.GoodsReceipt',
  'Purchasing.SupplierReturn': 'purch.docType.SupplierReturn',
  'Purchasing.SupplierInvoice': 'purch.docType.SupplierInvoice',
  'Purchasing.SupplierCreditNote': 'purch.docType.SupplierCreditNote',
  'Purchasing.SupplierProforma': 'purch.docType.SupplierProforma',
  'Purchasing.ImportCustomsDeclaration': 'purch.docType.ImportCustomsDeclaration',
  'Purchasing.LandedCostAllocation': 'purch.docType.LandedCostAllocation',
};

/** Denumirea tipului de document; un tip necunoscut (alt modul) se afiseaza cu codul lui. */
export const documentTypeLabel = (documentType: string) => (TYPE_LABEL[documentType] === undefined ? documentType : t(TYPE_LABEL[documentType]));

/**
 * Panoul „Drumul documentului” (Nucleu 3.6.5; macheta a1-03): documentele din amonte si din aval ale unui document, cu tranzactia care le-a
 * legat si cantitatile pe grupuri de consum (RECEIVE, INVOICE…). Sursa: core.DocumentLink, fara copii ale cantitatilor pe documente.
 * `label` da numarul si data documentului (le detine modulul lui); `onOpen` deschide documentul. Fara ele se afiseaza tipul si identificatorul.
 */
export function DocumentTrailPanel({
  document,
  label,
  onOpen,
}: {
  readonly document: DocumentRef;
  readonly label?: (ref: DocumentRef) => ReactNode;
  readonly onOpen?: (ref: DocumentRef) => void;
}) {
  const [onlyValidated, setOnlyValidated] = useState(false);
  const trail = useDocumentTrail(document, false);
  const steps = trail.data === undefined ? undefined : trailSteps(trail.data, onlyValidated);

  return (
    <section className="card trail-panel" aria-labelledby="trail-title">
      <div className="card-head">
        <h2 id="trail-title">{t('purch.trail.title')}</h2>
        <div className="chips-row">
          <button type="button" className={onlyValidated ? 'chip' : 'chip on'} aria-pressed={!onlyValidated} onClick={() => setOnlyValidated(false)}>
            {t('purch.trail.all')}
          </button>
          <button type="button" className={onlyValidated ? 'chip on' : 'chip'} aria-pressed={onlyValidated} onClick={() => setOnlyValidated(true)}>
            {t('purch.trail.validated')}
          </button>
        </div>
      </div>
      <p className="muted small">{t('purch.trail.subtitle')}</p>
      {steps === undefined &&
        (trail.isError ? (
          <LoadError message={problemText(trail.error)} onRetry={() => void trail.refetch()} />
        ) : (
          <p className="muted" role="status">
            {t('app.loading')}
          </p>
        ))}
      {steps !== undefined && steps.upstream.length === 0 && steps.downstream.length === 0 && <p className="muted">{t('purch.trail.none')}</p>}
      {steps !== undefined && (steps.upstream.length > 0 || steps.downstream.length > 0) && (
        <ol className="trail-steps">
          {steps.upstream.map((s) => (
            <Step key={`u-${s.other.documentType}-${s.other.documentId}`} step={s} label={label} onOpen={onOpen} />
          ))}
          <li className="trail-current" aria-current="true">
            <strong>{label === undefined ? `${documentTypeLabel(document.documentType)} #${document.documentId}` : label(document)}</strong>
            <span className="pill info">{t('purch.trail.thisDocument')}</span>
          </li>
          {steps.downstream.map((s) => (
            <Step key={`d-${s.other.documentType}-${s.other.documentId}`} step={s} label={label} onOpen={onOpen} />
          ))}
        </ol>
      )}
      <p className="muted small">{t('purch.trail.note')}</p>
    </section>
  );
}

function Step({
  step,
  label,
  onOpen,
}: {
  readonly step: TrailStep;
  readonly label: ((ref: DocumentRef) => ReactNode) | undefined;
  readonly onOpen: ((ref: DocumentRef) => void) | undefined;
}) {
  const text = label === undefined ? `${documentTypeLabel(step.other.documentType)} #${step.other.documentId}` : label(step.other);
  const draftOnly = step.links.every((l) => l.state === LinkState.draft);
  const transaction = step.links[0];
  return (
    <li className="trail-step" style={{ paddingInlineStart: `${(step.depth - 1) * 16}px` }}>
      {step.direction === -1 ? <ArrowUp size={16} aria-label={t('purch.trail.upstream')} /> : <ArrowDown size={16} aria-label={t('purch.trail.downstream')} />}
      <div>
        {onOpen === undefined ? (
          <strong>{text}</strong>
        ) : (
          <button type="button" className="link-button" onClick={() => onOpen(step.other)}>
            <strong>{text}</strong>
          </button>
        )}
        {draftOnly && <span className="pill warn">{t('purch.trail.draft')}</span>}
        <div className="muted small">{transaction !== undefined && `${transaction.transactionCode} · ${transaction.transactionName}`}</div>
        <div className="muted small">
          {groupTotals(step.links)
            .map((g) => `${g.group}: ${qtyText(g.active)}${compareDecimals(g.draft) > 0 ? ` (+${qtyText(g.draft)} ${t('purch.trail.inDraft')})` : ''}`)
            .join(' · ')}
        </div>
      </div>
    </li>
  );
}
