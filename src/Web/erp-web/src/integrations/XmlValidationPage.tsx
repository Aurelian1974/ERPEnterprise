import { useId, useState } from 'react';
import { ErrorBanner } from '../components/Field';
import { useAnnouncedAction, useDownload } from '../components/useServerAction';
import { t } from '../i18n';
import { EInvoiceStandard, downloadEInvoicePdf, standardOf, validateEInvoiceXml, type EInvoiceStandardValue, type EInvoiceValidation } from './integrationsApi';

/**
 * Integrari › Validare XML (i4-01, 02.14 sectiunea 11): un XML e-Factura incarcat se valideaza la ANAF (FACT1 factura, FCN nota de credit UBL 381) si i se
 * cere PDF-ul (validat sau, pentru afisare, fara validare). Nimic nu se salveaza in aplicatie.
 */
export function XmlValidationPage() {
  const fileId = useId();
  const standardId = useId();
  const [fileName, setFileName] = useState<string>();
  const [xml, setXml] = useState<string>();
  const [standard, setStandard] = useState<EInvoiceStandardValue>(EInvoiceStandard.Fact1);
  const [result, setResult] = useState<EInvoiceValidation>();
  // Validarea blochează ecranul, deși nu salvează nimic: rezultatul ei e al fișierului ales la pornire.
  const validation = useAnnouncedAction();
  const file = useDownload();
  const busy = validation.busy || file.busy;
  const clearErrors = () => {
    validation.setError(undefined);
    file.setError(undefined);
  };

  const choose = async (chosen: File | undefined) => {
    if (chosen === undefined) {
      return;
    }
    setResult(undefined);
    clearErrors();
    const text = await chosen.text();
    setFileName(chosen.name);
    setXml(text);
    setStandard(standardOf(text));
  };

  const validate = () => {
    clearErrors();
    void validation.run(
      () => validateEInvoiceXml(standard, xml ?? ''),
      (r) => (r.isValid ? t('intg.xml.valid') : t('intg.xml.invalidCount', { count: r.messages.length })),
      setResult,
    );
  };

  const pdf = (validated: boolean) => {
    const base = (fileName ?? 'factura').replace(/\.xml$/i, '');
    clearErrors();
    void file.run(() => downloadEInvoicePdf(standard, xml ?? '', validated, `${base}${validated ? '' : '-nevalidat'}.pdf`), 'intg.xml.pdfReady');
  };

  return (
    <div className="page">
      <div className="crumb">
        {t('module.Integrations')} › {t('menu.xmlValidation')}
      </div>
      <div className="head">
        <div>
          <h1>{t('intg.xml.title')}</h1>
          <div className="sub2">{t('intg.xml.subtitle')}</div>
        </div>
      </div>
      <ErrorBanner message={validation.error ?? file.error} />
      <section className="card">
        <div className="field-row">
          <div className="field">
            <label htmlFor={fileId}>{t('intg.xml.file')}</label>
            <input
              id={fileId}
              type="file"
              accept=".xml,application/xml,text/xml"
              onChange={(e) => {
                const chosen = e.target.files?.[0];
                // Altfel același fișier, corectat și ales din nou, nu mai pornește citirea; numele lui se arată dedesubt.
                e.target.value = '';
                void choose(chosen);
              }}
            />
            {fileName !== undefined && <span className="muted small">{fileName}</span>}
          </div>
          <div className="field">
            <label htmlFor={standardId}>{t('intg.xml.standard')}</label>
            <select id={standardId} className="cell-input" value={standard} onChange={(e) => setStandard(Number(e.target.value) as EInvoiceStandardValue)}>
              <option value={EInvoiceStandard.Fact1}>{t('intg.xml.standard.fact1')}</option>
              <option value={EInvoiceStandard.Fcn}>{t('intg.xml.standard.fcn')}</option>
            </select>
          </div>
        </div>
        <div className="actions">
          <button type="button" className="btn primary" disabled={busy || xml === undefined} onClick={validate}>
            {t('intg.xml.validate')}
          </button>
          <button type="button" className="btn" disabled={busy || xml === undefined} onClick={() => pdf(true)}>
            {t('intg.xml.pdf')}
          </button>
          <button type="button" className="btn" disabled={busy || xml === undefined} onClick={() => pdf(false)} title={t('intg.xml.pdfUnvalidatedHint')}>
            {t('intg.xml.pdfUnvalidated')}
          </button>
        </div>
      </section>
      {result !== undefined && (
        <section className="card" aria-live="polite">
          <h2>{t('intg.xml.result')}</h2>
          {result.isValid ? (
            <p>
              <span className="pill ok">{t('intg.xml.valid')}</span>
            </p>
          ) : (
            <>
              <p>
                <span className="pill bad">{t('intg.xml.invalid')}</span>
              </p>
              <ul>
                {result.messages.map((m, i) => (
                  <li key={i}>{m}</li>
                ))}
              </ul>
            </>
          )}
        </section>
      )}
      <p className="muted small">{t('intg.xml.help')}</p>
    </div>
  );
}
