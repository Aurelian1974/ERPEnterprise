import { useState } from 'react';
import { downloadFile } from '../api/download';
import { ApiError } from '../api/problem';
import { useExclusive } from '../components/useExclusive';
import { useNotifier } from '../components/Notifier';
import { ErrorBanner } from '../components/Field';
import { t } from '../i18n';
import { ExportButtons, type ExportFormat } from '../reports/ExportButtons';

/**
 * Butoanele de export ale rapoartelor contabile (balanta, fisa, cartea mare; C5 3.2, 3.3): Excel, CSV, PDF prin motorul comun, cu aceiasi
 * parametri ca ecranul; notificare la reusita, eroarea serverului deasupra (de exemplu fisa prea mare sau PDF peste limita de randuri).
 */
export function ReportExport({
  path,
  query,
  fileName,
}: {
  readonly path: string;
  readonly query: Record<string, string | number | boolean>;
  readonly fileName: string;
}) {
  const { notify } = useNotifier();
  const exclusive = useExclusive({ blocksScreen: false });
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | undefined>();
  const run = exclusive(async (format: ExportFormat) => {
    setError(undefined);
    setBusy(true);
    try {
      await downloadFile(path, { ...query, format }, `${fileName}.${format === 'Excel' ? 'xlsx' : format.toLowerCase()}`);
      notify(t('reportExport.done'));
    } catch (e) {
      setError(e instanceof ApiError ? e.message : t('common.notSaved'));
    } finally {
      setBusy(false);
    }
  });
  return (
    <>
      {error !== undefined && <ErrorBanner message={error} />}
      <div className="actions">
        <ExportButtons busy={busy} small onExport={(format) => void run(format)} />
      </div>
    </>
  );
}
