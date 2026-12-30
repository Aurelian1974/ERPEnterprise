import { useState } from 'react';
import { t } from '../i18n';

/** Stornarea unui document de achiziții (NIR, retur) cere numai motivul: închiderea formularului nu întreabă (UI-18). */
export function ReverseForm({
  note,
  busy,
  onReverse,
  onClose,
}: {
  readonly note: string;
  readonly busy: boolean;
  readonly onReverse: (reason: string) => void;
  readonly onClose: () => void;
}) {
  const [reason, setReason] = useState('');
  return (
    <div className="banner warn reason-form">
      <label className="stacked">
        {t('purch.reverse.reason')}
        <textarea className="cell-input" rows={2} value={reason} maxLength={500} onChange={(e) => setReason(e.target.value)} />
      </label>
      <div className="actions">
        <button type="button" className="btn" disabled={busy} onClick={onClose}>
          {t('common.cancel')}
        </button>
        <button type="button" className="btn danger" disabled={busy || reason.trim() === ''} onClick={() => onReverse(reason)}>
          {t('purch.reverse.act')}
        </button>
      </div>
      <p className="muted small">{note}</p>
    </div>
  );
}
