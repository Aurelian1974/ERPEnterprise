import { t } from '../i18n';

export type ExportFormat = 'Excel' | 'Csv' | 'Pdf';

const FORMATS: readonly { readonly format: ExportFormat; readonly label: 'reports.export.excel' | 'reports.export.csv' | 'reports.export.pdf' }[] = [
  { format: 'Excel', label: 'reports.export.excel' },
  { format: 'Csv', label: 'reports.export.csv' },
  { format: 'Pdf', label: 'reports.export.pdf' },
];

/** Exportul unui raport in formatele motorului comun (A4.2): Excel, CSV, PDF; fisierul il produce serverul. */
export function ExportButtons({
  onExport,
  busy,
  small,
}: {
  readonly onExport: (format: ExportFormat) => void;
  readonly busy: boolean;
  readonly small?: boolean;
}) {
  return (
    <>
      {FORMATS.map((f) => (
        <button key={f.format} type="button" className={small === true ? 'btn small' : 'btn'} disabled={busy} onClick={() => onExport(f.format)}>
          {t(f.label)}
        </button>
      ))}
    </>
  );
}
