import { useRef, useState } from 'react';
import { Download, Upload } from 'lucide-react';
import { ErrorBanner } from '../components/Field';
import { useNotifier } from '../components/Notifier';
import { useExclusive } from '../components/useExclusive';
import { t } from '../i18n';
import { downloadFile, fileToBase64, priceApi, type HeaderDraft, type ImportFile, type ImportResult } from './pricesApi';
import { problemText } from './purchasingApi';

/** Rezumatul unei verificari sau al unui import: randurile bune, actualizate si cu erori, mesajele si fisierul cu erori (4.4). */
export function ImportSummary({ result, confirmed }: { readonly result: ImportResult; readonly confirmed: boolean }) {
  return (
    <div className="import-summary" role="status">
      <p>
        {t(confirmed ? 'purch.import.done' : 'purch.import.checked', {
          total: result.totalRows,
          valid: result.validRows,
          updated: result.updatedRows,
          errors: result.errorRows,
          imported: result.importedRows,
        })}
      </p>
      {result.errors.length > 0 && (
        <table className="simple">
          <thead>
            <tr>
              <th scope="col">{t('purch.import.row')}</th>
              <th scope="col">{t('purch.import.key')}</th>
              <th scope="col">{t('purch.import.message')}</th>
            </tr>
          </thead>
          <tbody>
            {result.errors.slice(0, 50).map((e) => (
              <tr key={`${e.row}-${e.key}-${e.message}`}>
                <td className="num">{e.row}</td>
                <td>{e.key}</td>
                <td>{e.message}</td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
      {result.errors.length > 50 && <p className="muted small">{t('purch.import.moreErrors', { count: result.errors.length - 50 })}</p>}
      {result.warnings.length > 0 && (
        <ul className="muted small">
          {result.warnings.slice(0, 20).map((w) => (
            <li key={`${w.row}-${w.message}`}>{`${w.row}: ${w.message}`}</li>
          ))}
        </ul>
      )}
      {result.errorFile !== null && result.errorFile !== undefined && (
        <button type="button" className="btn ghost" onClick={() => downloadFile(result.errorFile as ImportFile)}>
          <Download size={16} aria-hidden="true" /> {t('purch.import.errorFile')}
        </button>
      )}
    </div>
  );
}

/** Selectorul fisierului Excel si pasii „Verifica” → „Importa”, comun importurilor din Achizitii; `run` primeste continutul si „confirm”. */
export function ImportRunner({
  template,
  run,
  disabled,
  onImported,
}: {
  readonly template: () => Promise<ImportFile>;
  readonly run: (file: { fileName: string; fileBase64: string }, confirm: boolean) => Promise<ImportResult>;
  readonly disabled?: boolean;
  /** Recitirea datelor de după import; cât durează, zona de lucru rămâne blocată. */
  readonly onImported: (result: ImportResult) => void | Promise<void>;
}) {
  const { notify } = useNotifier();
  const input = useRef<HTMLInputElement>(null);
  const [file, setFile] = useState<{ fileName: string; fileBase64: string } | undefined>();
  const [result, setResult] = useState<{ value: ImportResult; confirmed: boolean } | undefined>();
  const [error, setError] = useState<string | undefined>();
  const [busy, setBusy] = useState(false);
  const exclusive = useExclusive();

  const call = exclusive(async (confirm: boolean) => {
    if (file === undefined) return;
    setError(undefined);
    setBusy(true);
    try {
      const value = await run(file, confirm);
      setResult({ value, confirmed: confirm });
      if (confirm) {
        notify(t('purch.import.notify', { count: value.importedRows }));
        await onImported(value);
      }
    } catch (e) {
      setError(problemText(e));
    } finally {
      setBusy(false);
    }
  });

  return (
    <div className="import-runner">
      <div className="actions">
        <button
          type="button"
          className="btn ghost"
          onClick={() =>
            void template()
              .then(downloadFile)
              .catch((e: unknown) => setError(problemText(e)))
          }
        >
          <Download size={16} aria-hidden="true" /> {t('purch.import.template')}
        </button>
        <input
          ref={input}
          type="file"
          accept=".xlsx"
          className="sr-only"
          aria-label={t('purch.import.choose')}
          onChange={(e) => {
            const picked = e.target.files?.[0];
            // Altfel același fișier, corectat și ales din nou, nu se mai citește și pleacă conținutul vechi.
            e.target.value = '';
            setResult(undefined);
            setError(undefined);
            if (picked === undefined) {
              setFile(undefined);
              return;
            }
            void fileToBase64(picked)
              .then((fileBase64) => setFile({ fileName: picked.name, fileBase64 }))
              .catch(() => setError(t('purch.import.unreadable')));
          }}
        />
        <button type="button" className="btn ghost" onClick={() => input.current?.click()}>
          <Upload size={16} aria-hidden="true" /> {file?.fileName ?? t('purch.import.choose')}
        </button>
        <button type="button" className="btn ghost" disabled={file === undefined || busy || disabled === true} onClick={() => void call(false)}>
          {t('purch.import.check')}
        </button>
        <button
          type="button"
          className="btn primary"
          disabled={file === undefined || busy || disabled === true || result === undefined || result.confirmed || result.value.validRows === 0}
          onClick={() => void call(true)}
        >
          {t('purch.import.run')}
        </button>
      </div>
      <ErrorBanner message={error} />
      {result !== undefined && <ImportSummary result={result.value} confirmed={result.confirmed} />}
    </div>
  );
}

/** Importul Excel al unei liste de preturi (4.4): antetul vine din formular (furnizor, cod, denumire, moneda, perioada), liniile din fisier. */
export function ImportPanel({ header, onDone }: { readonly header: HeaderDraft; readonly onDone: (priceListId: number | null) => void | Promise<void> }) {
  const ready = header.partnerId !== null && header.code.trim() !== '' && header.name.trim() !== '' && header.validFrom !== '';
  return (
    <div className="simulation">
      <h3>{t('purch.import.priceTitle')}</h3>
      <p className="muted small">{t(ready ? 'purch.import.priceHelp' : 'purch.import.priceNeedHeader')}</p>
      <ImportRunner
        template={priceApi.template}
        disabled={!ready}
        run={(file, confirm) =>
          priceApi.importFile({
            ...file,
            partnerId: header.partnerId ?? 0,
            code: header.code.trim(),
            name: header.name.trim(),
            currencyCode: header.currencyCode,
            pricesIncludeVat: header.pricesIncludeVat,
            validFrom: header.validFrom,
            validTo: header.validTo === '' ? null : header.validTo,
            activate: false,
            confirm,
          })
        }
        onImported={(result) => onDone(result.priceListId ?? null)}
      />
    </div>
  );
}
