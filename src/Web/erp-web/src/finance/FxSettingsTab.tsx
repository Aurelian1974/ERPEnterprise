import { useState } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { api } from '../api/client';
import { problemMessage, unwrap } from '../api/problem';
import type { components } from '../api/schema';
import { ErrorBanner } from '../components/Field';
import { LoadError } from '../components/LoadError';
import { useNotifier } from '../components/Notifier';
import { useUnsavedChanges } from '../components/UnsavedChanges';
import { t, type TextKey } from '../i18n';
import { useExclusive } from '../components/useExclusive';
import { decimalForApi } from '../format/typedNumber';
import { decimalText } from '../format/money';

type Settings = components['schemas']['FxSettingsDto'];

/**
 * Configurare › Finanțe › Valută (02.02, F4 3.3, 4.6; macheta cf-08): regula implicită de curs încrucișat a firmei și marja, reevaluarea
 * avansurilor, blocarea alocărilor cu dată într-o lună reevaluată. Salvarea cere Fin.Fx.Settings.
 */
export function FxSettingsTab({ canSave }: { readonly canSave: boolean }) {
  const settings = useQuery({ queryKey: ['finance', 'fx', 'settings'], queryFn: async () => unwrap(await api.GET('/api/finance/fx/settings')) });
  if (settings.data === undefined)
    return settings.isError ? (
      <LoadError message={settings.error.message} onRetry={() => void settings.refetch()} />
    ) : (
      <p className="muted">{t('app.loading')}</p>
    );
  return <Form initial={settings.data} canSave={canSave} />;
}

const toDraft = (settings: Settings): Settings => ({ ...settings, crossCurrencyMarkupPercent: decimalText(settings.crossCurrencyMarkupPercent) });

function Form({ initial, canSave }: { readonly initial: Settings; readonly canSave: boolean }) {
  const exclusive = useExclusive();
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const [draft, setDraft] = useState<Settings>(() => toDraft(initial));
  const [error, setError] = useState<string | undefined>();
  const [busy, setBusy] = useState(false);
  const guard = useUnsavedChanges(JSON.stringify(draft) !== JSON.stringify(toDraft(initial)));

  const save = exclusive(async () => {
    setError(undefined);
    setBusy(true);
    try {
      const saved = unwrap(
        await api.PUT('/api/finance/fx/settings', { body: { ...draft, crossCurrencyMarkupPercent: decimalForApi(draft.crossCurrencyMarkupPercent) } }),
      );
      guard.markClean();
      setDraft(toDraft(saved));
      queryClient.setQueryData(['finance', 'fx', 'settings'], saved);
      notify(t('fx.set.saved'));
    } catch (e) {
      setError(problemMessage(e));
    } finally {
      setBusy(false);
    }
  });

  return (
    <section className="card settings-form" aria-labelledby="fx-settings-title">
      <h2 id="fx-settings-title">{t('fx.set.title')}</h2>
      <fieldset disabled={!canSave}>
        <legend className="strong">{t('fx.set.cross')}</legend>
        <p className="muted small">{t('fx.set.crossHelp')}</p>
        {[1, 2, 3].map((rule) => (
          <label key={rule} className="check">
            <input type="radio" name="cross-rule" checked={draft.crossCurrencyRule === rule} onChange={() => setDraft({ ...draft, crossCurrencyRule: rule })} />
            {t(`fx.set.rule.${rule}` as TextKey)}
          </label>
        ))}
        <label>
          {t('fx.set.markup')}
          <input
            className="cell-input num"
            value={draft.crossCurrencyMarkupPercent}
            onChange={(e) => setDraft({ ...draft, crossCurrencyMarkupPercent: e.target.value })}
          />
        </label>
        <label className="check">
          <input type="checkbox" checked={draft.revalueAdvances} onChange={(e) => setDraft({ ...draft, revalueAdvances: e.target.checked })} />
          {t('fx.set.revalueAdvances')}
        </label>
        <label className="check">
          <input
            type="checkbox"
            checked={draft.blockAllocationsInRevaluedMonth}
            onChange={(e) => setDraft({ ...draft, blockAllocationsInRevaluedMonth: e.target.checked })}
          />
          {t('fx.set.block')}
        </label>
        <label className="check">
          <input
            type="checkbox"
            checked={draft.realizeOnTreasuryOutflow ?? false}
            onChange={(e) => setDraft({ ...draft, realizeOnTreasuryOutflow: e.target.checked })}
          />
          {t('fx.set.realizeOutflow')}
        </label>
      </fieldset>
      <p className="muted small">{t('fx.set.fixed')}</p>
      <ErrorBanner message={error} />
      {canSave && (
        <div className="actions">
          <button type="button" className="btn primary" disabled={busy} onClick={() => void save()}>
            {t('common.save')}
          </button>
        </div>
      )}
    </section>
  );
}
