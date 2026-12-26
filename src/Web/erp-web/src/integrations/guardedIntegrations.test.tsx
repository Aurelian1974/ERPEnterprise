import { act, fireEvent, screen, waitFor, within } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import type { CurrentUser } from '../api/session';
import { screenLock } from '../components/screenLock';
import { unsavedChanges } from '../components/UnsavedChanges';
import { t, type TextKey } from '../i18n';
import {
  answerLeave,
  changeReads,
  expectClean,
  expectDirty,
  expectLockedUntil,
  expectSaveCycle,
  failWrites,
  held,
  noQuestion,
  rereadAll,
  showScreen,
  writes,
} from '../testing/formHarness';
import { AnafConnectionsTab } from './AnafConnectionsTab';
import { browser } from './integrationsApi';
import { SpvMessagesPage } from './SpvMessagesPage';
import { XmlValidationPage } from './XmlValidationPage';

// Integrări: formularele ANAF rămân pe ecran cu ce s-a scris în ele, iar descărcările nu blochează ecranul (UI-18).

vi.mock('../api/client', async () => (await import('../testing/formHarness')).clientMock);
vi.mock('../components/DateInput', async () => (await import('../testing/formHarness')).dateInputMock);
vi.mock('../components/Notifier', async () => (await import('../testing/formHarness')).notifierMock);
const files = vi.hoisted(() => ({ download: vi.fn(), save: vi.fn() }));
vi.mock('../api/download', () => ({ downloadFile: files.download, saveBlob: files.save }));
vi.mock('../api/session', async (original) => ({
  ...(await original<object>()),
  useCurrentUser: () => ({ data: { companyId: 1, permissions: ['Intg.Message.View', 'Intg.Message.Retry'], modules: [] } }),
}));

afterEach(() => {
  unsavedChanges.clear();
  vi.restoreAllMocks();
  files.download.mockReset();
  files.save.mockReset();
});

const connectionsPath = '/api/integrations/anaf/connections';
const companiesPath = '/api/integrations/anaf/companies';
const settingsPath = '/api/integrations/anaf/settings';
const connection = (id: number, name: string, patch: object = {}) => ({
  id,
  name,
  environment: 2,
  clientId: `client-${id}`,
  redirectUri: 'https://erp.exemplu.ro/api/integrations/anaf/callback',
  status: 2,
  isAuthorized: true,
  accessTokenExpiresAt: null,
  refreshTokenExpiresAt: null,
  authorizedByName: null,
  authorizedAt: null,
  companyCount: 1,
  rowVersion: `C${id}`,
  ...patch,
});
const company = {
  companyId: 1,
  companyName: 'Exemplu SRL',
  fiscalCode: '18547290',
  connectionId: 3,
  connectionName: 'Reprezentant',
  eInvoiceSendEnabled: true,
  eInvoiceInboxEnabled: false,
  eTransportEnabled: false,
  inboxSyncedUntil: null,
  rowVersion: 'F1',
};
const settings = {
  callsPerMinute: 500,
  accessRefreshDays: 14,
  reauthorizeAlertDays: 30,
  maxAttempts: 24,
  javaPath: null,
  dukIntegratorFolder: null,
  dukTimeoutSeconds: 120,
  rowVersion: 'S1',
};
const user = { companyId: 1, permissions: ['Intg.Connection.View', 'Intg.Connection.Manage'], modules: [] } as unknown as CurrentUser;

async function showTab(answers: Readonly<Record<string, unknown>> = {}, readsOf: Readonly<Record<string, unknown>> = {}) {
  const view = showScreen(<AnafConnectionsTab user={user} />, {
    reads: {
      [connectionsPath]: [connection(3, 'Prima'), connection(4, 'A doua')],
      [companiesPath]: [company],
      [settingsPath]: settings,
      [`${connectionsPath}/{id}/authorize`]: { authorizeUrl: 'https://logincert.anaf.ro/autorizare' },
      ...readsOf,
    },
    writes: answers,
  });
  await screen.findByText('A doua', { selector: 'td' });
  await screen.findByText(t('intg.company.current', { name: 'Exemplu SRL' }));
  await screen.findByLabelText(label('intg.settings.calls'));
  return view;
}

const label = (key: TextKey) => new RegExp(`^${t(key).replace(/[.*+?^${}()|[\]\\]/g, '\\$&')}`);
const type = (key: TextKey, value: string) => fireEvent.change(screen.getByLabelText(label(key)), { target: { value } });
const valueOf = (key: TextKey) => screen.getByLabelText<HTMLInputElement>(label(key)).value;
const rowOf = (name: string) => within(screen.getByText(name, { selector: 'td' }).closest('tr') as HTMLElement);
const edit = (name: string) => fireEvent.click(rowOf(name).getByRole('button', { name: t('common.edit') }));
const add = () => fireEvent.click(screen.getByRole('button', { name: t('intg.connection.add') }));
const connectionCard = () => within(screen.getByLabelText(label('intg.connection.clientId')).closest('.card') as HTMLElement);
const saveConnection = () => {
  fireEvent.click(connectionCard().getByRole('button', { name: t('common.save') }));
};
const companyCard = () => within(screen.getByText(t('intg.company.current', { name: 'Exemplu SRL' })).closest('.card') as HTMLElement);
const box = (key: TextKey) => companyCard().getByLabelText<HTMLInputElement>(t(key));
const saveCompany = () => {
  fireEvent.click(companyCard().getByRole('button', { name: t('common.save') }));
};
const settingsCard = () => within(screen.getByText(t('intg.settings'), { selector: 'legend' }).closest('fieldset') as HTMLElement);
const saveSettings = () => {
  fireEvent.click(settingsCard().getByRole('button', { name: t('common.save') }));
};
const sentVersions = () => writes.map((w) => (w.body as { rowVersion: unknown }).rowVersion);

describe('conexiunile ANAF', () => {
  it('conexiunea nouă: curată la deschidere, păstrată la refuz, închisă de salvare; adresa propusă nu e o modificare', async () => {
    await showTab({ [connectionsPath]: connection(9, 'Nouă') });
    add();
    expect(unsavedChanges.any()).toBe(false);
    type('intg.connection.name', 'Nouă');
    await expectSaveCycle(saveConnection);
    expect(screen.queryByLabelText(label('intg.connection.clientId'))).toBeNull();
    expect(screen.getByText('Nouă', { selector: 'td' })).toBeInTheDocument();
  });

  it('numele nou al conexiunii se vede și în tabelul firmelor, iar numărul de firme se recitește după schimbarea firmei', async () => {
    await showTab({
      [`${connectionsPath}/{id}`]: connection(3, 'Redenumită'),
      [`${companiesPath}/current`]: { ...company, connectionId: 4, rowVersion: 'F2' },
    });
    edit('Prima');
    type('intg.connection.name', 'Redenumită');
    changeReads({
      [companiesPath]: [{ ...company, connectionName: 'Redenumită' }],
      [connectionsPath]: [connection(3, 'Redenumită', { companyCount: 0 }), connection(4, 'A doua', { companyCount: 77 })],
    });
    saveConnection();
    await waitFor(() => expect(screen.getAllByText('Redenumită', { selector: 'td' })).toHaveLength(2));
    fireEvent.click(box('intg.company.inbox'));
    saveCompany();
    expect(await screen.findByText('77', { selector: 'td' })).toBeInTheDocument();
  });

  it('secretul scris e o modificare, iar „Anulează” închide fără întrebare', async () => {
    await showTab();
    edit('Prima');
    type('intg.connection.secret', 'S3CRET');
    await expectDirty();
    fireEvent.click(connectionCard().getByRole('button', { name: t('common.cancel') }));
    noQuestion();
    await expectClean();
  });

  it('altă conexiune întreabă numai de formularul conexiunii; același rând nu face nimic', async () => {
    await showTab();
    fireEvent.click(box('intg.company.inbox'));
    type('intg.settings.calls', '77');
    edit('Prima');
    await expectDirty();
    edit('A doua');
    noQuestion();
    expect(valueOf('intg.connection.name')).toBe('A doua');

    type('intg.connection.name', 'Scris');
    edit('A doua');
    noQuestion();
    edit('Prima');
    await answerLeave(false);
    expect(valueOf('intg.connection.name')).toBe('Scris');
    edit('Prima');
    await answerLeave(true);
    await waitFor(() => expect(valueOf('intg.connection.name')).toBe('Prima'));
    expect(box('intg.company.inbox').checked).toBe(true);
    expect(valueOf('intg.settings.calls')).toBe('77');
  });

  it('oprirea conexiunii din listă îi dă formularului deschis versiunea nouă, cu ce era scris în el', async () => {
    await showTab({
      [`${connectionsPath}/{id}/enabled`]: connection(3, 'Prima', { status: 5, rowVersion: 'C3b' }),
      [`${connectionsPath}/{id}`]: connection(3, 'Scris', { status: 5, rowVersion: 'C3c' }),
    });
    edit('Prima');
    type('intg.connection.name', 'Scris');
    fireEvent.click(rowOf('Prima').getByRole('button', { name: t('intg.connection.disable') }));
    await rowOf('Prima').findByRole('button', { name: t('intg.connection.enable') });
    await waitFor(() => expect(screenLock.isLocked()).toBe(false));
    expect(valueOf('intg.connection.name')).toBe('Scris');
    saveConnection();
    await waitFor(() => expect(writes).toHaveLength(2));
    expect(writes[1]?.body).toMatchObject({ id: 3, name: 'Scris', clientId: 'client-3', rowVersion: 'C3b' });
  });

  it('un coleg care schimbă conexiunea: câmpul neatins ia valoarea lui, cel scris și de el pleacă cu versiunea veche', async () => {
    const { client } = await showTab();
    edit('Prima');
    type('intg.connection.name', 'Scris');
    changeReads({ [connectionsPath]: [connection(3, 'Coleg', { clientId: 'client-coleg', rowVersion: 'C3b' }), connection(4, 'A doua')] });
    await rereadAll(client);
    expect([valueOf('intg.connection.name'), valueOf('intg.connection.clientId')]).toEqual(['Scris', 'client-coleg']);
    failWrites(true);
    saveConnection();
    await waitFor(() => expect(sentVersions()).toEqual(['C3']));
    expect(await screen.findByText('Refuzat de server.')).toBeInTheDocument();
  });

  it('un coleg schimbă conexiunea cât aici e scris un secret: nu se vede dacă și el l-a schimbat, deci pleacă versiunea veche', async () => {
    const { client } = await showTab();
    edit('Prima');
    type('intg.connection.secret', 'secretul meu');
    changeReads({ [connectionsPath]: [connection(3, 'Prima', { rowVersion: 'C3b' }), connection(4, 'A doua')] });
    await rereadAll(client);
    failWrites(true);
    saveConnection();
    await waitFor(() => expect(sentVersions()).toEqual(['C3']));
    failWrites(false);
    await waitFor(() => expect(screenLock.isLocked()).toBe(false));
    // Fără secret scris, salvarea pornește de la datele noi.
    type('intg.connection.secret', '');
    type('intg.connection.name', 'Scris');
    saveConnection();
    await waitFor(() => expect(sentVersions()).toEqual(['C3', 'C3b']));
  });

  it('autorizarea pleacă de pe ecran: întreabă de orice e nesalvat, apoi browserul nu mai întreabă', async () => {
    const asked: boolean[] = [];
    const go = vi.spyOn(browser, 'go').mockImplementation(() => asked.push(unsavedChanges.any()));
    const { gate, open } = held();
    await showTab({}, { [`${connectionsPath}/{id}/authorize`]: () => gate.then(() => ({ authorizeUrl: 'https://logincert.anaf.ro/autorizare' })) });
    type('intg.settings.calls', '77');
    await expectDirty();
    const authorize = () => fireEvent.click(rowOf('Prima').getByRole('button', { name: t('intg.connection.authorize') }));
    authorize();
    await answerLeave(false);
    expect(go).not.toHaveBeenCalled();
    authorize();
    await answerLeave(true);
    // Formularul rămas pe ecran se anunță din nou înaintea răspunsului.
    await expectDirty();
    await open();
    await waitFor(() => expect(go).toHaveBeenCalledWith('https://logincert.anaf.ro/autorizare'));
    expect(asked).toEqual([false]);
  });
});

describe('firma curentă și setările, care rămân pe ecran', () => {
  it('serviciile firmei: garda urmează salvarea', async () => {
    await showTab({ [`${companiesPath}/current`]: { ...company, eInvoiceInboxEnabled: true, rowVersion: 'F2' } });
    expect(unsavedChanges.any()).toBe(false);
    fireEvent.click(box('intg.company.inbox'));
    await expectSaveCycle(saveCompany);
    expect(box('intg.company.inbox').checked).toBe(true);
  });

  it('setările: garda urmează salvarea, iar „Anulează” readuce valorile citite fără întrebare', async () => {
    await showTab({ [settingsPath]: { ...settings, callsPerMinute: 77, rowVersion: 'S2' } });
    type('intg.settings.java', 'C:\\java');
    await expectDirty();
    fireEvent.click(settingsCard().getByRole('button', { name: t('common.cancel') }));
    noQuestion();
    await expectClean();
    expect(valueOf('intg.settings.java')).toBe('');
    type('intg.settings.calls', '77');
    await expectSaveCycle(saveSettings);
  });

  it('a doua salvare pleacă de la versiunea primită, iar ce s-a scris după prima rămâne la recitire', async () => {
    const { client } = await showTab({
      [`${companiesPath}/current`]: { ...company, eInvoiceInboxEnabled: true, rowVersion: 'F2' },
      [settingsPath]: { ...settings, callsPerMinute: 77, rowVersion: 'S2' },
    });
    fireEvent.click(box('intg.company.inbox'));
    saveCompany();
    await expectClean();
    type('intg.settings.calls', '77');
    saveSettings();
    await waitFor(() => expect(writes).toHaveLength(2));
    await expectClean();
    await waitFor(() => expect(screenLock.isLocked()).toBe(false));

    fireEvent.click(box('intg.company.etransport'));
    type('intg.settings.attempts', '5');
    await expectDirty();
    changeReads({
      [companiesPath]: [{ ...company, eInvoiceInboxEnabled: true, rowVersion: 'F2' }],
      [settingsPath]: { ...settings, callsPerMinute: 77, rowVersion: 'S2' },
    });
    await rereadAll(client);
    expect(box('intg.company.etransport').checked).toBe(true);
    expect(valueOf('intg.settings.attempts')).toBe('5');
    saveCompany();
    await waitFor(() => expect(writes).toHaveLength(3));
    await waitFor(() => expect(screenLock.isLocked()).toBe(false));
    saveSettings();
    await waitFor(() => expect(sentVersions()).toEqual(['F1', 'S1', 'F2', 'S2']));
    expect(writes[2]?.body).toMatchObject({ eInvoiceInboxEnabled: true, eTransportEnabled: true });
    expect(writes[3]?.body).toMatchObject({ callsPerMinute: 77, maxAttempts: 5 });
  });

  it('un coleg care schimbă setările: câmpurile neatinse iau valorile lui, iar cel atins de amândoi pleacă cu versiunea veche', async () => {
    const { client } = await showTab();
    type('intg.settings.calls', '77');
    type('intg.settings.attempts', '5');
    changeReads({ [settingsPath]: { ...settings, maxAttempts: 9, accessRefreshDays: 3, rowVersion: 'S2' } });
    await rereadAll(client);
    expect([valueOf('intg.settings.calls'), valueOf('intg.settings.attempts'), valueOf('intg.settings.refreshDays')]).toEqual(['77', '5', '3']);
    saveSettings();
    await waitFor(() => expect(sentVersions()).toEqual(['S1']));
  });

  it('un coleg care schimbă serviciile firmei: bifa pusă aici rămâne, cea pusă de el se vede', async () => {
    const { client } = await showTab({ [`${companiesPath}/current`]: { ...company, rowVersion: 'F3' } });
    fireEvent.click(box('intg.company.inbox'));
    changeReads({ [companiesPath]: [{ ...company, eTransportEnabled: true, rowVersion: 'F2' }] });
    await rereadAll(client);
    saveCompany();
    await waitFor(() => expect(writes).toHaveLength(1));
    expect(writes[0]?.body).toMatchObject({ eInvoiceInboxEnabled: true, eTransportEnabled: true, rowVersion: 'F2' });
  });

  it('recitirea eșuată nu ia formularele de pe ecran', async () => {
    const { client } = await showTab();
    type('intg.settings.calls', '77');
    fireEvent.click(box('intg.company.inbox'));
    edit('Prima');
    type('intg.connection.name', 'Scris');
    const refuse = () => {
      throw new Error('rețea');
    };
    changeReads({ [connectionsPath]: refuse, [companiesPath]: refuse, [settingsPath]: refuse });
    await rereadAll(client);
    expect([valueOf('intg.settings.calls'), valueOf('intg.connection.name'), box('intg.company.inbox').checked]).toEqual(['77', 'Scris', true]);
    expect(await screen.findByText(t('app.reloadError'), { exact: false })).toBeInTheDocument();
  });

  it('salvarea blochează ecranul până la răspuns', async () => {
    const { gate, open } = held();
    await showTab({ [settingsPath]: () => gate.then(() => ({ ...settings, callsPerMinute: 77, rowVersion: 'S2' })) });
    type('intg.settings.calls', '77');
    saveSettings();
    await expectLockedUntil(open);
  });
});

describe('mesajele SPV', () => {
  const messagesPath = '/api/integrations/anaf/messages';
  const requestsPath = '/api/integrations/anaf/requests';
  const message = { id: 11, anafId: 3001, kind: 'E', createdAtAnaf: '2026-12-08T08:15:00Z', zipAttachmentId: 70, status: 2 };
  const request = {
    id: 21,
    sourceDocumentType: 'Sales.Invoice',
    sourceDocumentId: 9103,
    sourceAttempt: 1,
    status: 5,
    attempts: 3,
    createdAt: '2026-12-08T08:00:00Z',
  };

  it('retrimiterea și sincronizarea recitesc mesajele și cererile, cu ecranul blocat; refuzul se vede în pagină', async () => {
    const { gate, open } = held();
    let messageReads = 0;
    let requestReads = 0;
    showScreen(<SpvMessagesPage />, {
      reads: {
        [messagesPath]: () => {
          messageReads += 1;
          return [message];
        },
        [requestsPath]: () => {
          requestReads += 1;
          return [request];
        },
      },
      writes: { [`${requestsPath}/{id}/retry`]: () => gate, '/api/integrations/anaf/inbox/sync': { listed: 1, handedOver: 1, downloadErrors: 0, error: null } },
    });
    fireEvent.click(await screen.findByRole('button', { name: t('intg.spv.retry') }));
    await expectLockedUntil(open);
    expect([messageReads, requestReads]).toEqual([2, 2]);
    failWrites(true);
    fireEvent.click(screen.getByRole('button', { name: t('intg.spv.syncNow') }));
    expect(await screen.findByText('Refuzat de server.')).toBeInTheDocument();
  });

  it('ZIP-ul nu blochează ecranul, iar eroarea lui dispare la acțiunea următoare', async () => {
    let refuse: (e: Error) => void = () => undefined;
    files.download.mockReturnValue(new Promise((_, reject) => (refuse = reject)));
    showScreen(<SpvMessagesPage />, {
      reads: { [messagesPath]: [message], [requestsPath]: [request] },
      writes: { '/api/integrations/anaf/inbox/sync': { listed: 1, handedOver: 1, downloadErrors: 0, error: null } },
    });
    fireEvent.click(await screen.findByRole('button', { name: t('intg.spv.zip') }));
    await waitFor(() => expect(files.download).toHaveBeenCalledOnce());
    expect(screenLock.isLocked()).toBe(false);
    act(() => refuse(new Error('ZIP indisponibil')));
    expect(await screen.findByText('ZIP indisponibil')).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: t('intg.spv.syncNow') }));
    await waitFor(() => expect(screen.queryByText('ZIP indisponibil')).toBeNull());
    await waitFor(() => expect(screenLock.isLocked()).toBe(false));
  });
});

describe('validarea XML', () => {
  const choose = async (name: string) => {
    fireEvent.change(screen.getByLabelText(t('intg.xml.file')), { target: { files: [new File(['<Invoice/>'], name, { type: 'text/xml' })] } });
    expect(await screen.findByText(name)).toBeInTheDocument();
  };

  it('cât se validează fișierul, ecranul e blocat, deci rezultatul e al lui', async () => {
    const { gate, open } = held();
    showScreen(<XmlValidationPage />, {
      reads: {},
      writes: { '/api/integrations/anaf/xml/validate': () => gate.then(() => ({ isValid: true, messages: [] })) },
    });
    await choose('unu.xml');
    fireEvent.click(screen.getByRole('button', { name: t('intg.xml.validate') }));
    await expectLockedUntil(open);
    expect(await screen.findByText(t('intg.xml.valid'))).toBeInTheDocument();
    await choose('doi.xml');
    expect(screen.queryByText(t('intg.xml.valid'))).toBeNull();
  });
});
