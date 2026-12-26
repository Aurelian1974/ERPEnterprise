import { useState } from 'react';
import { useForm, type Resolver, type UseFormReturn } from 'react-hook-form';
import { zodResolver } from '@hookform/resolvers/zod';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { z } from 'zod';
import { api } from '../api/client';
import { ApiError, unwrap } from '../api/problem';
import type { components } from '../api/schema';
import { ErrorBanner, TextField } from '../components/Field';
import { LoadError } from '../components/LoadError';
import { useNotifier } from '../components/Notifier';
import { applyServerErrors, required } from '../components/forms';
import { useServerAction } from '../components/useServerAction';
import { t, type TextKey } from '../i18n';

type TwoFactorStatus = components['schemas']['TwoFactorStatusDto'];

const statusKey = ['account', 'two-factor'] as const;

/** Parola contului si codul din aplicatie: la fel la activare, la codurile de rezerva noi si la dezactivare. */
const confirmSchema = z.object({ password: required, code: required.refine((v) => /^[0-9]{6}$/.test(v.replace(/[\s-]/g, '')), t('twoFactor.codeFormat')) });
type ConfirmValues = z.infer<typeof confirmSchema>;

function downloadCodes(codes: readonly string[]) {
  const blob = new Blob([`${t('twoFactor.codesFile')}\r\n\r\n${codes.join('\r\n')}\r\n`], { type: 'text/plain;charset=utf-8' });
  const link = document.createElement('a');
  link.href = URL.createObjectURL(blob);
  link.download = 'erp-coduri-rezerva.txt';
  link.click();
  // Revocarea imediata poate anula descarcarea in unele browsere.
  setTimeout(() => URL.revokeObjectURL(link.href), 1000);
}

/**
 * Trimiterea comuna a celor trei formulare: o singura cerere odata, starea recitita (`refreshes`), eroarea pe camp sau in banner si parola golita
 * dupa un refuz.
 */
function useConfirmedAction(form: UseFormReturn<ConfirmValues>, refreshes: boolean) {
  const { notify } = useNotifier();
  const { error, setError, run } = useServerAction(...(refreshes ? [statusKey] : []));
  const send = async <R,>(action: () => Promise<R>, done: TextKey, onDone: (result: R) => void) => {
    await run<R>(
      async () => {
        try {
          return await action();
        } catch (e) {
          const message = applyServerErrors(e, form.setError, ['password', 'code']);
          setError(message);
          notify(message ?? t('common.notSaved'), 'error');
          form.resetField('password');
          return false;
        }
      },
      done,
      onDone,
    );
  };
  return { error, send };
}

/** Contul meu › Autentificare în doi pași (02.01, 11.2): activare si dezactivare cu parola contului, coduri de rezerva noi. */
export function TwoFactorPage() {
  const queryClient = useQueryClient();
  const status = useQuery({
    queryKey: statusKey,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/account/two-factor', { signal })),
    // Cheia TOTP nu trebuie schimbata intre afisarea codului QR si confirmare.
    staleTime: Infinity,
    refetchOnWindowFocus: false,
  });
  const [codes, setCodes] = useState<readonly string[] | undefined>();

  const refresh = () => queryClient.invalidateQueries({ queryKey: statusKey });
  const data: TwoFactorStatus | undefined = status.data;

  return (
    <div className="page">
      <div className="crumb">
        {t('user.account')} › {t('twoFactor.title')}
      </div>
      <div className="head">
        <div>
          <h1>{t('twoFactor.title')}</h1>
          <div className="sub2">{t('twoFactor.subtitle')}</div>
        </div>
        {data !== undefined && <span className={data.enabled ? 'pill ok' : 'pill off'}>{data.enabled ? t('twoFactor.enabled') : t('twoFactor.disabled')}</span>}
      </div>
      <section className="card detail-card">
        {codes !== undefined ? (
          <div className="form-body">
            <h2>{t('twoFactor.codesTitle')}</h2>
            <p className="muted">{t('twoFactor.codesHelp')}</p>
            <div className="bk" aria-label={t('twoFactor.codesTitle')}>
              {codes.map((code) => (
                <span key={code}>{code}</span>
              ))}
            </div>
            <div className="actions">
              <button type="button" className="btn secondary" onClick={() => downloadCodes(codes)}>
                {t('twoFactor.download')}
              </button>
              <button
                type="button"
                className="btn primary"
                onClick={() => {
                  setCodes(undefined);
                  void refresh();
                }}
              >
                {t('twoFactor.done')}
              </button>
            </div>
          </div>
        ) : data === undefined ? (
          status.isPending ? (
            <p className="muted" role="status">
              {t('app.loading')}
            </p>
          ) : (
            <LoadError onRetry={() => void status.refetch()} />
          )
        ) : data.enabled ? (
          <>
            <RecoveryCodesForm onGenerated={setCodes} />
            <DisableForm required={data.required} />
          </>
        ) : (
          <EnableForm status={data} onEnabled={setCodes} />
        )}
      </section>
    </div>
  );
}

function EnableForm({ status, onEnabled }: { readonly status: TwoFactorStatus; readonly onEnabled: (codes: readonly string[]) => void }) {
  const { notify } = useNotifier();
  const form = useForm<ConfirmValues>({ resolver: zodResolver(confirmSchema) as Resolver<ConfirmValues>, defaultValues: { password: '', code: '' } });
  const { error, send } = useConfirmedAction(form, false);

  const submit = form.handleSubmit(
    (values) =>
      send(
        async () => unwrap(await api.POST('/api/account/two-factor/enable', { body: values })),
        'twoFactor.enabledNotice',
        (result) => onEnabled(result.codes),
      ),
    () => notify(t('common.notSaved'), 'error'),
  );

  return (
    <form className="node-form" noValidate onSubmit={(e) => void submit(e)}>
      <ErrorBanner message={error} />
      <div className="form-body">
        <h3 className="section">{t('twoFactor.scan')}</h3>
        {/* SVG generat de server din cheia contului curent. */}
        <div className="qr" role="img" aria-label={t('twoFactor.scan')} dangerouslySetInnerHTML={{ __html: status.qrSvg ?? '' }} />
        <p className="muted">
          {t('twoFactor.manualKey')} <code>{status.sharedKey}</code>
        </p>
        <h3 className="section">{t('twoFactor.confirm')}</h3>
        <div className="grid g2">
          <TextField control={form.control} name="password" label={t('twoFactor.password')} password autoComplete="current-password" />
          <TextField control={form.control} name="code" label={t('twoFactor.code')} autoComplete="one-time-code" />
        </div>
      </div>
      <div className="form-footer">
        <span className="muted" />
        <div className="actions">
          <button type="submit" className="btn primary" disabled={form.formState.isSubmitting}>
            {t('twoFactor.enable')}
          </button>
        </div>
      </div>
    </form>
  );
}

/** Coduri de rezervă noi fără dezactivarea 2FA: cu parola contului și cu un cod din aplicație; cele vechi nu mai sunt valabile. */
function RecoveryCodesForm({ onGenerated }: { readonly onGenerated: (codes: readonly string[]) => void }) {
  const { notify } = useNotifier();
  const form = useForm<ConfirmValues>({ resolver: zodResolver(confirmSchema) as Resolver<ConfirmValues>, defaultValues: { password: '', code: '' } });
  const { error, send } = useConfirmedAction(form, false);

  const submit = form.handleSubmit(
    async (values) => {
      if (!window.confirm(t('twoFactor.regenConfirm'))) {
        return;
      }
      await send(
        async () => unwrap(await api.POST('/api/account/two-factor/recovery-codes', { body: values })),
        'twoFactor.regeneratedNotice',
        (result) => {
          form.reset();
          onGenerated(result.codes);
        },
      );
    },
    () => notify(t('common.notSaved'), 'error'),
  );

  return (
    <form className="node-form" noValidate onSubmit={(e) => void submit(e)}>
      <ErrorBanner message={error} />
      <div className="form-body">
        <h3 className="section">{t('twoFactor.regenTitle')}</h3>
        <p className="muted">{t('twoFactor.regenHint')}</p>
        <div className="grid g2">
          <TextField control={form.control} name="password" label={t('twoFactor.password')} password autoComplete="current-password" />
          <TextField control={form.control} name="code" label={t('twoFactor.code')} autoComplete="one-time-code" />
        </div>
      </div>
      <div className="form-footer">
        <span className="muted" />
        <div className="actions">
          <button type="submit" className="btn secondary" disabled={form.formState.isSubmitting}>
            {t('twoFactor.regenerate')}
          </button>
        </div>
      </div>
    </form>
  );
}

function DisableForm({ required: mandatory }: { readonly required: boolean }) {
  const { notify } = useNotifier();
  const form = useForm<ConfirmValues>({ resolver: zodResolver(confirmSchema) as Resolver<ConfirmValues>, defaultValues: { password: '', code: '' } });
  const { error, send } = useConfirmedAction(form, true);

  const submit = form.handleSubmit(
    async (values) => {
      if (!window.confirm(t('twoFactor.disableConfirm'))) {
        return;
      }
      await send(
        async () => {
          const result = await api.POST('/api/account/two-factor/disable', { body: values });
          if (!result.response.ok) {
            throw new ApiError(result.response.status, (result as { error?: unknown }).error);
          }
        },
        'twoFactor.disabledNotice',
        () => form.reset(),
      );
    },
    () => notify(t('common.notSaved'), 'error'),
  );

  if (mandatory) {
    return <div className="banner warn">{t('twoFactor.required')}</div>;
  }

  return (
    <form className="node-form" noValidate onSubmit={(e) => void submit(e)}>
      <ErrorBanner message={error} />
      <div className="form-body">
        <p className="muted">{t('twoFactor.disableHint')}</p>
        <div className="grid g2">
          <TextField control={form.control} name="password" label={t('twoFactor.password')} password autoComplete="current-password" />
          <TextField control={form.control} name="code" label={t('twoFactor.code')} autoComplete="one-time-code" />
        </div>
      </div>
      <div className="form-footer">
        <span className="muted" />
        <div className="actions">
          <button type="submit" className="btn primary" disabled={form.formState.isSubmitting}>
            {t('twoFactor.disable')}
          </button>
        </div>
      </div>
    </form>
  );
}
