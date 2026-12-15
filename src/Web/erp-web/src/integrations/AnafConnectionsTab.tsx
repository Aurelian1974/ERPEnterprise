import { useState } from 'react';
import { useQueryClient } from '@tanstack/react-query';
import { useSearchParams } from 'react-router';
import { ApiError, problemMessage } from '../api/problem';
import type { CurrentUser } from '../api/session';
import { ErrorBanner } from '../components/Field';
import { LoadError } from '../components/LoadError';
import { useNotifier } from '../components/Notifier';
import { formatDate } from '../format/date';
import { t, type TextKey } from '../i18n';
import {
  AnafStatus,
  browser,
  callbackUrl,
  integrationsKeys,
  saveAnafCompany,
  saveAnafConnection,
  saveIntegrationSettings,
  setAnafConnectionEnabled,
  startAnafAuthorization,
  useAnafCompanies,
  useAnafConnections,
  useIntegrationSettings,
  type AnafConnection,
  type AnafServedCompany,
  type IntegrationSettings,
} from './integrationsApi';

const statusLabels: Record<number, TextKey> = {
  1: 'intg.status.1',
  2: 'intg.status.2',
  3: 'intg.status.3',
  4: 'intg.status.4',
  5: 'intg.status.5',
};

const date = (value: string | null) => (value === null ? '—' : formatDate(new Date(value)));

/** Mesajul afisat la intoarcerea de la ANAF (callback-ul redirectioneaza aici cu ?anaf=ok sau ?anaf=error&code=...). */
function callbackMessage(code: string | null): string {
  switch (code) {
    case 'INTG_OAUTH_STATE_INVALID':
      return t('intg.oauth.stateInvalid');
    case 'INTG_OAUTH_REFUSED':
      return t('intg.oauth.refused');
    default:
      return t('intg.oauth.failed');
  }
}

/**
 * Configurare › Integrări ANAF (02.14, ecranul i1-01): conexiunile OAuth (secretul nu se afișează niciodată), autorizarea la ANAF, serviciile pornite pe
 * firma curentă și setările integrărilor. Secretul se introduce doar la creare sau la schimbare.
 */
export function AnafConnectionsTab({ user }: { readonly user: CurrentUser }) {
  const canManage = user.permissions.includes('Intg.Connection.Manage');
  const connections = useAnafConnections();
  const [params, setParams] = useSearchParams();
  const outcome = params.get('anaf');

  if (connections.data === undefined) {
    return connections.isError ? (
      <LoadError message={connections.error.message} onRetry={() => void connections.refetch()} />
    ) : (
      <p className="muted" role="status">
        {t('app.loading')}
      </p>
    );
  }

  const dismiss = () =>
    setParams(
      (p) => {
        p.delete('anaf');
        p.delete('code');
        p.delete('connection');
        return p;
      },
      { replace: true },
    );

  return (
    <section aria-label={t('intg.title')}>
      {outcome === 'ok' && (
        <div className="banner info" role="status">
          {t('intg.oauth.ok')}{' '}
          <button type="button" className="btn link" onClick={dismiss}>
            {t('intg.oauth.dismiss')}
          </button>
        </div>
      )}
      {outcome === 'error' && <ErrorBanner message={callbackMessage(params.get('code'))} />}
      <ConnectionsSection connections={connections.data} canManage={canManage} />
      <CompaniesSection connections={connections.data} canManage={canManage} companyId={user.companyId} />
      <SettingsSection canManage={canManage} />
    </section>
  );
}

function ConnectionsSection({ connections, canManage }: { readonly connections: readonly AnafConnection[]; readonly canManage: boolean }) {
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const [editing, setEditing] = useState<AnafConnection | 'new' | undefined>();
  const [error, setError] = useState<string | undefined>();
  const [busy, setBusy] = useState(false);

  const run = async (work: () => Promise<void>) => {
    setError(undefined);
    setBusy(true);
    try {
      await work();
    } catch (e) {
      setError(problemMessage(e));
    } finally {
      setBusy(false);
    }
  };

  const toggle = (c: AnafConnection) =>
    run(async () => {
      const saved = await setAnafConnectionEnabled(c.id, c.status === AnafStatus.Disabled);
      queryClient.setQueryData(
        integrationsKeys.connections,
        connections.map((x) => (x.id === saved.id ? saved : x)),
      );
      notify(t(saved.status === AnafStatus.Disabled ? 'intg.connection.disabled' : 'intg.connection.enabled'));
    });

  const authorize = (c: AnafConnection) =>
    run(async () => {
      const start = await startAnafAuthorization(c.id);
      browser.go(start.authorizeUrl);
    });

  return (
    <fieldset>
      <legend>{t('intg.connections')}</legend>
      <p className="muted small">{t('intg.connections.hint')}</p>
      <ErrorBanner message={error} />
      {connections.length === 0 ? (
        <p className="muted">{t('intg.connections.empty')}</p>
      ) : (
        <table className="simple">
          <thead>
            <tr>
              <th>{t('intg.connection.name')}</th>
              <th>{t('intg.connection.environment')}</th>
              <th>{t('intg.connection.status')}</th>
              <th>{t('intg.connection.accessExpires')}</th>
              <th>{t('intg.connection.refreshExpires')}</th>
              <th>{t('intg.connection.authorizedBy')}</th>
              <th className="num">{t('intg.connection.companies')}</th>
              {canManage && <th aria-label={t('common.actions')} />}
            </tr>
          </thead>
          <tbody>
            {connections.map((c) => (
              <tr key={c.id}>
                <td>{c.name}</td>
                <td>{t(c.environment === 2 ? 'intg.env.2' : 'intg.env.1')}</td>
                <td>{t(statusLabels[c.status] ?? 'intg.status.1')}</td>
                <td>{date(c.accessTokenExpiresAt)}</td>
                <td>{date(c.refreshTokenExpiresAt)}</td>
                <td>{c.authorizedByName === null ? '—' : `${c.authorizedByName} · ${date(c.authorizedAt)}`}</td>
                <td className="num">{c.companyCount}</td>
                {canManage && (
                  <td className="actions">
                    <button type="button" className="btn small" disabled={busy} onClick={() => setEditing(c)}>
                      {t('common.edit')}
                    </button>
                    {c.status !== AnafStatus.Disabled && (
                      <button type="button" className="btn small primary" disabled={busy} onClick={() => void authorize(c)}>
                        {t('intg.connection.authorize')}
                      </button>
                    )}
                    <button type="button" className="btn small" disabled={busy} onClick={() => void toggle(c)}>
                      {t(c.status === AnafStatus.Disabled ? 'intg.connection.enable' : 'intg.connection.disable')}
                    </button>
                  </td>
                )}
              </tr>
            ))}
          </tbody>
        </table>
      )}
      {canManage && editing === undefined && (
        <div className="actions">
          <button type="button" className="btn" onClick={() => setEditing('new')}>
            {t('intg.connection.add')}
          </button>
        </div>
      )}
      {editing !== undefined && (
        <ConnectionForm
          key={editing === 'new' ? 'new' : editing.rowVersion}
          connection={editing === 'new' ? undefined : editing}
          onDone={(saved) => {
            setEditing(undefined);
            if (saved !== undefined) {
              queryClient.setQueryData(
                integrationsKeys.connections,
                connections.some((x) => x.id === saved.id) ? connections.map((x) => (x.id === saved.id ? saved : x)) : [...connections, saved],
              );
            }
          }}
        />
      )}
    </fieldset>
  );
}

function ConnectionForm({ connection, onDone }: { readonly connection: AnafConnection | undefined; readonly onDone: (saved?: AnafConnection) => void }) {
  const { notify } = useNotifier();
  const [name, setName] = useState(connection?.name ?? '');
  const [environment, setEnvironment] = useState(connection?.environment ?? 1);
  const [clientId, setClientId] = useState(connection?.clientId ?? '');
  const [secret, setSecret] = useState('');
  const [redirectUri, setRedirectUri] = useState(connection?.redirectUri ?? callbackUrl());
  const [error, setError] = useState<string | undefined>();
  const [fields, setFields] = useState<Readonly<Record<string, readonly string[]>>>({});
  const [busy, setBusy] = useState(false);
  const fieldError = (key: string) => fields[key]?.join(' ');

  const save = async () => {
    setError(undefined);
    setFields({});
    setBusy(true);
    try {
      const saved = await saveAnafConnection({
        id: connection?.id ?? null,
        name,
        environment,
        clientId,
        clientSecret: secret === '' ? null : secret,
        redirectUri,
        rowVersion: connection?.rowVersion ?? null,
      });
      notify(t('intg.connection.saved'));
      onDone(saved);
    } catch (e) {
      setError(problemMessage(e));
      if (e instanceof ApiError) {
        setFields(e.fieldErrors);
      }
    } finally {
      setBusy(false);
    }
  };

  return (
    <div className="card">
      <h3 className="sec-h">{t(connection === undefined ? 'intg.connection.new' : 'intg.connection.edit')}</h3>
      <ErrorBanner message={error} />
      <fieldset disabled={busy}>
        <label className="setting-row">
          <span>
            <strong>{t('intg.connection.name')}</strong>
          </span>
          <input
            className="cell-input"
            value={name}
            maxLength={100}
            onChange={(e) => setName(e.target.value)}
            aria-invalid={fieldError('Name') !== undefined}
          />
        </label>
        <label className="setting-row">
          <span>
            <strong>{t('intg.connection.environment')}</strong>
            <span className="muted small block">{t('intg.connection.environmentHelp')}</span>
          </span>
          <select className="cell-input" value={environment} onChange={(e) => setEnvironment(Number(e.target.value))}>
            <option value={1}>{t('intg.env.1')}</option>
            <option value={2}>{t('intg.env.2')}</option>
          </select>
        </label>
        <label className="setting-row">
          <span>
            <strong>{t('intg.connection.clientId')}</strong>
          </span>
          <input className="cell-input" value={clientId} maxLength={200} onChange={(e) => setClientId(e.target.value)} />
        </label>
        <label className="setting-row">
          <span>
            <strong>{t('intg.connection.secret')}</strong>
            <span className="muted small block">{t(connection === undefined ? 'intg.connection.secretHelp' : 'intg.connection.secretKeep')}</span>
          </span>
          <input
            className="cell-input"
            type="password"
            autoComplete="new-password"
            value={secret}
            maxLength={500}
            onChange={(e) => setSecret(e.target.value)}
          />
        </label>
        <label className="setting-row">
          <span>
            <strong>{t('intg.connection.callback')}</strong>
            <span className="muted small block">{t('intg.connection.callbackHelp')}</span>
          </span>
          <input className="cell-input" value={redirectUri} maxLength={400} onChange={(e) => setRedirectUri(e.target.value)} />
        </label>
        {[fieldError('Name'), fieldError('ClientId'), fieldError('ClientSecret'), fieldError('RedirectUri')]
          .filter((m) => m !== undefined)
          .map((m) => (
            <p key={m} className="field-error">
              {m}
            </p>
          ))}
      </fieldset>
      <div className="actions">
        <button
          type="button"
          className="btn"
          disabled={busy}
          onClick={() => void navigator.clipboard?.writeText(redirectUri).then(() => notify(t('intg.connection.copied')))}
        >
          {t('intg.connection.copy')}
        </button>
        <button type="button" className="btn" disabled={busy} onClick={() => onDone()}>
          {t('common.cancel')}
        </button>
        <button type="button" className="btn primary" disabled={busy} onClick={() => void save()}>
          {t('common.save')}
        </button>
      </div>
    </div>
  );
}

function CompaniesSection({
  connections,
  canManage,
  companyId,
}: {
  readonly connections: readonly AnafConnection[];
  readonly canManage: boolean;
  readonly companyId: number;
}) {
  const companies = useAnafCompanies();
  if (companies.data === undefined) {
    return companies.isError ? <LoadError message={companies.error.message} onRetry={() => void companies.refetch()} /> : null;
  }
  const current = companies.data.find((c) => c.companyId === companyId);
  return (
    <fieldset>
      <legend>{t('intg.companies')}</legend>
      {current !== undefined && (
        <CompanyForm key={current.rowVersion ?? 'none'} company={current} companies={companies.data} connections={connections} canManage={canManage} />
      )}
      <table className="simple">
        <thead>
          <tr>
            <th>{t('intg.company.name')}</th>
            <th>{t('intg.company.cif')}</th>
            <th>{t('intg.company.connection')}</th>
            <th>{t('intg.company.services')}</th>
          </tr>
        </thead>
        <tbody>
          {companies.data.map((c) => (
            <tr key={c.companyId}>
              <td>{c.companyName}</td>
              <td>{c.fiscalCode}</td>
              <td>{c.connectionName ?? t('intg.company.manual')}</td>
              <td>{services(c)}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </fieldset>
  );
}

function services(c: AnafServedCompany): string {
  const on = [
    c.eInvoiceSendEnabled ? t('intg.company.send') : undefined,
    c.eInvoiceInboxEnabled ? t('intg.company.inbox') : undefined,
    c.eTransportEnabled ? t('intg.company.etransport') : undefined,
  ].filter((s) => s !== undefined);
  return c.connectionId === null || on.length === 0 ? '—' : on.join(' · ');
}

function CompanyForm({
  company,
  companies,
  connections,
  canManage,
}: {
  readonly company: AnafServedCompany;
  readonly companies: readonly AnafServedCompany[];
  readonly connections: readonly AnafConnection[];
  readonly canManage: boolean;
}) {
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const [connectionId, setConnectionId] = useState<number | null>(company.connectionId);
  const [send, setSend] = useState(company.eInvoiceSendEnabled);
  const [inbox, setInbox] = useState(company.eInvoiceInboxEnabled);
  const [transport, setTransport] = useState(company.eTransportEnabled);
  const [error, setError] = useState<string | undefined>();
  const [busy, setBusy] = useState(false);
  const dirty =
    connectionId !== company.connectionId ||
    send !== company.eInvoiceSendEnabled ||
    inbox !== company.eInvoiceInboxEnabled ||
    transport !== company.eTransportEnabled;

  const save = async () => {
    setError(undefined);
    setBusy(true);
    try {
      const saved = await saveAnafCompany({
        connectionId,
        eInvoiceSendEnabled: send,
        eInvoiceInboxEnabled: inbox,
        eTransportEnabled: transport,
        rowVersion: company.rowVersion,
      });
      queryClient.setQueryData(
        integrationsKeys.companies,
        companies.map((c) => (c.companyId === saved.companyId ? saved : c)),
      );
      notify(t('intg.company.saved'));
    } catch (e) {
      setError(problemMessage(e));
    } finally {
      setBusy(false);
    }
  };

  const check = (label: TextKey, value: boolean, set: (v: boolean) => void) => (
    <label className="check setting-row">
      <input type="checkbox" checked={value} disabled={connectionId === null} onChange={(e) => set(e.target.checked)} /> {t(label)}
    </label>
  );

  return (
    <div className="card">
      <h3 className="sec-h">{t('intg.company.current', { name: company.companyName })}</h3>
      <p className="muted small">{t('intg.company.hint')}</p>
      <ErrorBanner message={error} />
      <fieldset disabled={!canManage || busy}>
        <label className="setting-row">
          <span>
            <strong>{t('intg.company.connection')}</strong>
          </span>
          <select className="cell-input" value={connectionId ?? ''} onChange={(e) => setConnectionId(e.target.value === '' ? null : Number(e.target.value))}>
            <option value="">{t('intg.company.manual')}</option>
            {connections.map((c) => (
              <option key={c.id} value={c.id}>
                {c.name}
              </option>
            ))}
          </select>
        </label>
        {check('intg.company.send', send, setSend)}
        {check('intg.company.inbox', inbox, setInbox)}
        {check('intg.company.etransport', transport, setTransport)}
      </fieldset>
      {canManage && (
        <div className="actions">
          <button type="button" className="btn primary" disabled={!dirty || busy} onClick={() => void save()}>
            {t('common.save')}
          </button>
        </div>
      )}
    </div>
  );
}

function SettingsSection({ canManage }: { readonly canManage: boolean }) {
  const settings = useIntegrationSettings();
  if (settings.data === undefined) {
    return settings.isError ? <LoadError message={settings.error.message} onRetry={() => void settings.refetch()} /> : null;
  }
  return <SettingsForm key={settings.data.rowVersion} initial={settings.data} canManage={canManage} />;
}

type NumberKey = 'callsPerMinute' | 'accessRefreshDays' | 'reauthorizeAlertDays' | 'maxAttempts' | 'dukTimeoutSeconds';

function SettingsForm({ initial, canManage }: { readonly initial: IntegrationSettings; readonly canManage: boolean }) {
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const [draft, setDraft] = useState(initial);
  const [error, setError] = useState<string | undefined>();
  const [busy, setBusy] = useState(false);
  const dirty = JSON.stringify(draft) !== JSON.stringify(initial);

  const save = async () => {
    setError(undefined);
    setBusy(true);
    try {
      const saved = await saveIntegrationSettings(draft);
      queryClient.setQueryData(integrationsKeys.settings, saved);
      notify(t('intg.settings.saved'));
    } catch (e) {
      setError(problemMessage(e));
    } finally {
      setBusy(false);
    }
  };

  const number = (label: TextKey, help: TextKey, key: NumberKey) => (
    <label className="setting-row">
      <span>
        <strong>{t(label)}</strong>
        <span className="muted small block">{t(help)}</span>
      </span>
      <input className="cell-input num" type="number" min={1} value={draft[key]} onChange={(e) => setDraft({ ...draft, [key]: Number(e.target.value) })} />
    </label>
  );
  const text = (label: TextKey, help: TextKey, key: 'javaPath' | 'dukIntegratorFolder') => (
    <label className="setting-row">
      <span>
        <strong>{t(label)}</strong>
        <span className="muted small block">{t(help)}</span>
      </span>
      <input
        className="cell-input"
        value={draft[key] ?? ''}
        maxLength={400}
        onChange={(e) => setDraft({ ...draft, [key]: e.target.value === '' ? null : e.target.value })}
      />
    </label>
  );

  return (
    <fieldset>
      <legend>{t('intg.settings')}</legend>
      <ErrorBanner message={error} />
      <fieldset disabled={!canManage || busy}>
        {number('intg.settings.calls', 'intg.settings.callsHelp', 'callsPerMinute')}
        {number('intg.settings.refreshDays', 'intg.settings.refreshDaysHelp', 'accessRefreshDays')}
        {number('intg.settings.alertDays', 'intg.settings.alertDaysHelp', 'reauthorizeAlertDays')}
        {number('intg.settings.attempts', 'intg.settings.attemptsHelp', 'maxAttempts')}
        {text('intg.settings.java', 'intg.settings.javaHelp', 'javaPath')}
        {text('intg.settings.duk', 'intg.settings.dukHelp', 'dukIntegratorFolder')}
        {number('intg.settings.dukTimeout', 'intg.settings.dukTimeoutHelp', 'dukTimeoutSeconds')}
      </fieldset>
      {canManage && (
        <div className="actions">
          <button type="button" className="btn" disabled={!dirty || busy} onClick={() => setDraft(initial)}>
            {t('common.cancel')}
          </button>
          <button type="button" className="btn primary" disabled={!dirty || busy} onClick={() => void save()}>
            {t('common.save')}
          </button>
        </div>
      )}
    </fieldset>
  );
}
