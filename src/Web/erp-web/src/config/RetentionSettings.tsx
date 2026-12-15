import { useEffect, useState } from 'react';
import { useForm, type Resolver } from 'react-hook-form';
import { zodResolver } from '@hookform/resolvers/zod';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { z } from 'zod';
import { api } from '../api/client';
import { unwrap } from '../api/problem';
import type { components } from '../api/schema';
import { ErrorBanner, NumberField } from '../components/Field';
import { LoadError } from '../components/LoadError';
import { useNotifier } from '../components/Notifier';
import { useUnsavedChanges } from '../components/UnsavedChanges';
import { applyServerErrors } from '../components/forms';
import { t } from '../i18n';

type Retention = components['schemas']['RetentionSettingsDto'];
const retentionKey = ['core', 'settings', 'retention'] as const;

/** Limitele serverului (RetentionPolicy); jurnalul autentificarilor se poate doar prelungi peste un an. */
const limits = {
  outboxDays: [7, 365],
  idempotencyHours: [24, 720],
  loginEventDays: [365, 3650],
  readNotificationDays: [7, 3650],
  reportAttachmentDays: [7, 3650],
} as const;
type Field = keyof typeof limits;
const fields = Object.keys(limits) as Field[];

const between = (field: Field) =>
  z
    .number()
    .int()
    .min(limits[field][0], t('settings.retention.range', { min: limits[field][0], max: limits[field][1] }))
    .max(limits[field][1], t('settings.retention.range', { min: limits[field][0], max: limits[field][1] }));
const schema = z.object({
  outboxDays: between('outboxDays'),
  idempotencyHours: between('idempotencyHours'),
  loginEventDays: between('loginEventDays'),
  readNotificationDays: between('readNotificationDays'),
  reportAttachmentDays: between('reportAttachmentDays'),
});
type Values = z.infer<typeof schema>;

const toValues = (data: Retention): Values => ({
  outboxDays: data.outboxDays,
  idempotencyHours: data.idempotencyHours,
  loginEventDays: data.loginEventDays,
  readNotificationDays: data.readNotificationDays,
  reportAttachmentDays: data.reportAttachmentDays,
});

/** Păstrarea datelor tehnice (02.01, 4.9): duratele după care jobul zilnic din Worker șterge datele, cu valorile implicite din specificație. */
export function RetentionSettings() {
  const query = useQuery({ queryKey: retentionKey, queryFn: async ({ signal }) => unwrap(await api.GET('/api/core/settings/retention', { signal })) });
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const [error, setError] = useState<string | undefined>();
  const form = useForm<Values>({
    resolver: zodResolver(schema) as Resolver<Values>,
    defaultValues: { outboxDays: 30, idempotencyHours: 24, loginEventDays: 365, readNotificationDays: 90, reportAttachmentDays: 30 },
  });
  const data = query.data;
  useEffect(() => {
    if (data !== undefined) {
      form.reset(toValues(data));
    }
  }, [data, form]);
  const guard = useUnsavedChanges(form.formState.isDirty);

  if (data === undefined) {
    return query.isError ? (
      <LoadError message={query.error.message} onRetry={() => void query.refetch()} />
    ) : (
      <p className="muted" role="status">
        {t('app.loading')}
      </p>
    );
  }

  const submit = form.handleSubmit(
    async (values) => {
      setError(undefined);
      try {
        const saved = unwrap(await api.PUT('/api/core/settings/retention', { body: { ...values, rowVersion: data.rowVersion ?? null } }));
        form.reset(toValues(saved));
        guard.markClean();
        queryClient.setQueryData(retentionKey, saved);
        notify(t('common.saved'));
      } catch (e) {
        const message = applyServerErrors(e, form.setError, fields);
        setError(message);
        notify(message ?? t('common.notSaved'), 'error');
      }
    },
    () => notify(t('common.notSaved'), 'error'),
  );

  return (
    <section className="card settings-card" aria-labelledby="retention-settings-title">
      <form className="node-form" noValidate onSubmit={(e) => void submit(e)}>
        <h2 id="retention-settings-title" className="form-title">
          {t('settings.retention.title')}
        </h2>
        <ErrorBanner message={error} />
        <div className="form-body">
          <p className="muted">{t('settings.retention.hint')}</p>
          {fields.map((field) => (
            <div key={field}>
              <NumberField control={form.control} name={field} label={t(`settings.retention.${field}`)} min={limits[field][0]} max={limits[field][1]} />
              <span className="muted small">{t('settings.retention.default', { value: data.defaults[field] })}</span>
            </div>
          ))}
        </div>
        <div className="form-footer">
          <span className="muted" />
          <div className="actions">
            <button type="button" className="btn ghost" onClick={() => form.reset(toValues(data))}>
              {t('common.cancel')}
            </button>
            <button type="submit" className="btn primary" disabled={form.formState.isSubmitting}>
              {t('common.save')}
            </button>
          </div>
        </div>
      </form>
    </section>
  );
}
