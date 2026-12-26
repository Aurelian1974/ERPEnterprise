import { useState } from 'react';
import { useQueryClient } from '@tanstack/react-query';
import { problemMessage } from '../api/problem';
import { ErrorBanner } from '../components/Field';
import { LoadError } from '../components/LoadError';
import { useNotifier } from '../components/Notifier';
import { t } from '../i18n';
import { canLabel, copiesOf, labelKeys, printLabels, useLabelHistory, type LabelOutput } from './labelsApi';
import type { AssetDetail } from './registerApi';
import { useExclusive } from '../components/useExclusive';

/** Tab-ul „Etichete” al fisei (M2 3.10): tiparirea in formatul grupei (PDF sau ZPL) si jurnalul tiparirilor. */
export function AssetLabelsTab({ asset, canPrint }: { readonly asset: AssetDetail; readonly canPrint: boolean }) {
  const exclusive = useExclusive();
  const history = useLabelHistory(asset.id);
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const [copies, setCopies] = useState('1');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | undefined>();
  const count = copiesOf(copies);
  const printable = canPrint && canLabel(asset.status) && asset.inventoryNumber != null;

  const print = exclusive(async (output: LabelOutput) => {
    if (count === undefined || asset.inventoryNumber == null) {
      return;
    }
    setBusy(true);
    setError(undefined);
    try {
      await printLabels([asset.id], [asset.inventoryNumber], output, count);
      await queryClient.invalidateQueries({ queryKey: labelKeys.history(asset.id) });
      notify(t('fa.label.printed'));
    } catch (e) {
      setError(problemMessage(e));
    } finally {
      setBusy(false);
    }
  });

  return (
    <div className="stack">
      {error !== undefined && <ErrorBanner message={error} />}
      {printable ? (
        <div className="toolbar">
          <label>
            {t('fa.label.copies')}{' '}
            <input
              type="number"
              min={1}
              max={100}
              value={copies}
              onChange={(e) => setCopies(e.target.value)}
              aria-invalid={count === undefined}
              style={{ width: '5em' }}
            />
          </label>
          <button type="button" className="btn" disabled={busy || count === undefined} onClick={() => void print(1)}>
            {t('fa.label.pdf')}
          </button>
          <button type="button" className="btn ghost" disabled={busy || count === undefined} onClick={() => void print(2)}>
            {t('fa.label.zpl')}
          </button>
          {count === undefined && <span className="field-error">{t('fa.label.copiesInvalid')}</span>}
        </div>
      ) : (
        <p className="muted">{canPrint ? t('fa.label.notPrintable') : t('fa.label.noRight')}</p>
      )}
      <h3>{t('fa.label.history')}</h3>
      {history.isError && <LoadError message={problemMessage(history.error)} onRetry={() => void history.refetch()} />}
      {history.data !== undefined && history.data.length === 0 && <p className="muted">{t('fa.label.historyEmpty')}</p>}
      {history.data !== undefined && history.data.length > 0 && (
        <table className="simple">
          <thead>
            <tr>
              <th>{t('fa.label.when')}</th>
              <th>{t('fa.label.who')}</th>
              <th>{t('fa.label.format')}</th>
              <th>{t('fa.label.output')}</th>
              <th className="num">{t('fa.label.copies')}</th>
              <th>{t('fa.label.kind')}</th>
            </tr>
          </thead>
          <tbody>
            {history.data.map((h, index) => (
              <tr key={`${h.printedAt}-${String(index)}`}>
                <td>{new Date(h.printedAt).toLocaleString('ro-RO')}</td>
                <td>{h.printedBy}</td>
                <td className="mono">{h.labelFormatCode}</td>
                <td>{h.output === 2 ? 'ZPL' : 'PDF'}</td>
                <td className="num">{h.copies}</td>
                <td>{h.isReprint ? <span className="pill warn">{t('fa.label.reprint')}</span> : t('fa.label.first')}</td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
    </div>
  );
}
