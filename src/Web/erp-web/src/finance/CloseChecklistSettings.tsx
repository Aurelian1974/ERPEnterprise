import { useState } from 'react';
import { useQueryClient } from '@tanstack/react-query';
import { api } from '../api/client';
import { ApiError, unwrap } from '../api/problem';
import type { components } from '../api/schema';
import { ErrorBanner } from '../components/Field';
import { useNotifier } from '../components/Notifier';
import { useUnsavedChanges } from '../components/UnsavedChanges';
import { useExclusive } from '../components/useExclusive';
import { t, type TextKey } from '../i18n';

type Checklist = components['schemas']['CloseChecklistDto'];
type Definition = components['schemas']['CloseStepDefinitionDto'];

export const checklistKey = ['finance', 'close-checklist'] as const;

const days = Array.from({ length: 28 }, (_, i) => i + 1);

/**
 * Configurarea listei de verificari (C3 3.2–3.3, macheta c3-02): oprirea pasilor neblocanti, pasii proprii ai clientului (blocanti pana la
 * confirmarea pe luna) si ziua inchiderii operative automate a firmei.
 */
export function CloseChecklistSettings({ checklist }: { readonly checklist: Checklist }) {
  const exclusive = useExclusive();
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const [error, setError] = useState<string | undefined>();
  const [code, setCode] = useState('');
  const [name, setName] = useState('');
  const [description, setDescription] = useState('');
  useUnsavedChanges(code !== '' || name !== '' || description !== '');

  const save = exclusive(async (action: () => Promise<Checklist>, message: TextKey, after?: () => void) => {
    setError(undefined);
    try {
      queryClient.setQueryData(checklistKey, await action());
      notify(t(message));
      after?.();
      await queryClient.invalidateQueries({ queryKey: ['finance', 'close-run'] });
    } catch (e) {
      setError(e instanceof ApiError ? e.message : t('common.notSaved'));
      await queryClient.invalidateQueries({ queryKey: checklistKey });
    }
  });

  const toggle = (s: Definition) =>
    void save(
      async () =>
        unwrap(
          await api.PUT('/api/finance/close-checklist/steps', {
            body: { code: s.code, name: s.name, description: s.description, sortOrder: s.sortOrder, isActive: !s.isActive, rowVersion: s.rowVersion },
          }),
        ),
      'close.stepSaved',
    );

  const nextOrder = Math.min(10000, Math.max(0, ...checklist.steps.map((s) => s.sortOrder)) + 10);
  const add = () =>
    void save(
      async () =>
        unwrap(
          await api.PUT('/api/finance/close-checklist/steps', {
            body: {
              code: code.trim().toUpperCase(),
              name: name.trim(),
              description: description.trim() === '' ? null : description.trim(),
              sortOrder: nextOrder,
              isActive: true,
              rowVersion: null,
            },
          }),
        ),
      'close.stepSaved',
      () => {
        setCode('');
        setName('');
        setDescription('');
      },
    );

  const setDay = (value: string) =>
    void save(
      async () =>
        unwrap(
          await api.PUT('/api/finance/close-checklist/auto-soft-close', {
            body: { day: value === '' ? null : Number(value) },
          }),
        ),
      'close.autoSoftCloseSaved',
    );

  return (
    <section className="card" aria-label={t('close.settings')}>
      <h2>{t('close.settings')}</h2>
      <p className="muted small">{t('close.settingsHint')}</p>
      <ErrorBanner message={error} />
      <label>
        {t('close.autoSoftClose')}{' '}
        <select className="cell-input" value={checklist.autoSoftCloseDay ?? ''} onChange={(e) => setDay(e.target.value)}>
          <option value="">{t('close.autoSoftCloseOff')}</option>
          {days.map((d) => (
            <option key={d} value={d}>
              {d}
            </option>
          ))}
        </select>
      </label>
      <table className="partner-list cash-list">
        <thead>
          <tr>
            <th>{t('close.stepCode')}</th>
            <th>{t('close.stepName')}</th>
            <th />
            <th>{t('close.stepActive')}</th>
          </tr>
        </thead>
        <tbody>
          {checklist.steps.map((s) => (
            <tr key={s.code}>
              <td className="mono">{s.code}</td>
              <td>
                <span className="strong">{s.name}</span>
                {s.description != null && <div className="muted small">{s.description}</div>}
              </td>
              <td className="small muted">{s.isSystem ? t('close.stepSystem') : t('close.manualStep')}</td>
              <td>
                <input
                  type="checkbox"
                  aria-label={`${t('close.stepActive')} ${s.name}`}
                  checked={s.isActive}
                  disabled={!s.canDeactivate && s.isActive}
                  onChange={() => toggle(s)}
                />
              </td>
            </tr>
          ))}
        </tbody>
      </table>
      <div className="settings-form">
        <label>
          {t('close.stepCode')}
          <input className="cell-input" maxLength={40} value={code} onChange={(e) => setCode(e.target.value)} />
        </label>
        <label>
          {t('close.stepName')}
          <input className="cell-input wide-input" maxLength={200} value={name} onChange={(e) => setName(e.target.value)} />
        </label>
        <label>
          {t('close.stepDescription')}
          <input className="cell-input wide-input" maxLength={500} value={description} onChange={(e) => setDescription(e.target.value)} />
        </label>
        <div className="actions">
          <button type="button" className="btn" disabled={code.trim() === '' || name.trim() === ''} onClick={add}>
            {t('close.addStep')}
          </button>
        </div>
      </div>
    </section>
  );
}
