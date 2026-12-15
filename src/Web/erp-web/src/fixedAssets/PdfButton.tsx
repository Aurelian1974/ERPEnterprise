import { useState } from 'react';
import { downloadFile } from '../api/download';
import { problemMessage } from '../api/problem';
import { ErrorBanner } from '../components/Field';
import { useNotifier } from '../components/Notifier';
import { t } from '../i18n';

/** Butonul unui formular tipărit (PDF generat de server, pasul M4.10): descarcă fișierul și anunță rezultatul. */
export function PdfButton({ path, fileName, label }: { readonly path: string; readonly fileName: string; readonly label: string }) {
  const { notify } = useNotifier();
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | undefined>();
  const download = async () => {
    setBusy(true);
    setError(undefined);
    try {
      await downloadFile(path, {}, fileName);
      notify(t('fa.report.downloaded'));
    } catch (e) {
      setError(problemMessage(e));
    } finally {
      setBusy(false);
    }
  };
  return (
    <>
      <button type="button" className="btn ghost" disabled={busy} onClick={() => void download()}>
        {label}
      </button>
      {error !== undefined && <ErrorBanner message={error} />}
    </>
  );
}
