import { Link } from 'react-router';
import { t } from '../i18n';
import { useGroupInvoiceMatches, useGroupTransferOrigin } from './documentsApi';

/** Intrarea MFI-GRP: fisa vanzatorului pe fiecare linie (fisa e in firma vanzatoare, deci doar textul; plan 5.1, E13, M5.4). */
export function GroupTransferOrigin({ intakeId }: { readonly intakeId: number }) {
  const origin = useGroupTransferOrigin(intakeId, true);
  if (origin.data === undefined || origin.data.length === 0) return null;
  return (
    <fieldset>
      <legend>{t('fa.grp.origin')}</legend>
      <ul className="plain-list">
        {origin.data.map((o) => (
          <li key={o.intakeLineId}>
            {t('fa.grp.originLine', { inventoryNumber: o.inventoryNumber, name: o.assetName, company: o.sellerCompanyName, number: o.disposalNumber ?? '—' })}
          </li>
        ))}
      </ul>
    </fieldset>
  );
}

/**
 * Liniile facturilor de grup inchise prin MFI-GRP (M5.8): coada (toate) sau factura din Achizitii (invoiceId). Partea luata intr-o intrare inaintea
 * legarii apare cu avertisment, de verificat de utilizator.
 */
export function GroupInvoiceMatches({ invoiceId }: { readonly invoiceId?: number }) {
  const matches = useGroupInvoiceMatches(invoiceId);
  if (matches.data === undefined || matches.data.length === 0) return null;
  return (
    <section className="card">
      <h3>{t('fa.grp.matches')}</h3>
      <p className="muted small">{t('fa.grp.matchesHelp')}</p>
      <table className="simple">
        <thead>
          <tr>
            {invoiceId === undefined && <th scope="col">{t('fa.grp.invoice')}</th>}
            <th scope="col">{t('fa.grp.line')}</th>
            <th scope="col" className="num">
              {t('fa.grp.qty')}
            </th>
            <th scope="col">{t('fa.grp.intake')}</th>
            <th scope="col" className="num">
              {t('fa.grp.closed')}
            </th>
            <th scope="col">{t('fa.grp.takenBefore')}</th>
          </tr>
        </thead>
        <tbody>
          {matches.data.map((m) => (
            <tr key={m.lineId}>
              {invoiceId === undefined && (
                <td>
                  {m.invoiceNumber} · {m.partnerName}
                </td>
              )}
              <td>
                {m.lineNumber}. {m.variantName}
              </td>
              <td className="num">{qty(m.qty)}</td>
              <td>
                <Link to={`/mijloace-fixe/intrari?id=${String(m.intakeId)}`}>{m.intakeNumber ?? t('fa.doc.draftNumber')}</Link>
              </td>
              <td className="num">{qty(m.closedQty)}</td>
              <td>{Number(m.takenBeforeQty) > 0 ? <span className="pill warn">{t('fa.grp.takenWarning', { qty: qty(m.takenBeforeQty) })}</span> : '—'}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </section>
  );
}

const qty = (value: number | string) => String(value).replace('.', ',');
