import { useState } from 'react';
import { fireEvent, screen, waitFor } from '@testing-library/react';
import { useQuery } from '@tanstack/react-query';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { api } from '../api/client';
import { unwrap } from '../api/problem';
import { ErrorBanner } from '../components/Field';
import { unsavedChanges } from '../components/UnsavedChanges';
import {
  answerLeave,
  changeReads,
  expectClean,
  expectDirty,
  expectLockedUntil,
  expectSaveCycle,
  failWrites,
  held,
  showScreen,
  writes,
} from '../testing/formHarness';
import { screenLock } from '../components/screenLock';
import { DocumentTrailPanel } from '../purchasing/DocumentTrailPanel';
import { ReasonForm, SendForm, useRunner } from './DocumentParts';
import { docKeys } from './documentsApi';

// Scrierile din Vânzări: o singură cerere odată, cu ecranul blocat, eroarea în pagină și ca notificare (UI-11, UI-18, R236-5).

const notify = vi.hoisted(() => vi.fn());
vi.mock('../api/client', async () => (await import('../testing/formHarness')).clientMock);
vi.mock('../components/Notifier', () => ({ useNotifier: () => ({ notify }) }));

afterEach(() => {
  unsavedChanges.clear();
  notify.mockClear();
});

const PATH = '/api/proba';
/** Clientul API pe o cale de probă, care nu e în contract. */
const client = api as unknown as Record<'GET' | 'POST', (path: string, init?: object) => Promise<{ data?: unknown; response: Response }>>;
const send = async (body: object) => unwrap(await client.POST(PATH, { body })) as { id: number };

function Sheet() {
  const [seen, setSeen] = useState('');
  const [returned, setReturned] = useState('');
  const read = useQuery({ queryKey: [...docKeys.all, 'proba'], queryFn: async () => unwrap(await client.GET(PATH)) });
  const shown = JSON.stringify(read.data);
  const { busy, error, run, download } = useRunner();
  const [reports] = useState(() => vi.fn(() => client.GET('/api/proba/pdf')));
  const save = async () => {
    const saved = await run(
      () => send({}),
      (r) => `Salvat ${r.id}`,
      (r) => setSeen(`după ${r.id}`),
    );
    setReturned(`întors ${saved?.id ?? 'nimic'}`);
  };
  return (
    <>
      <output>{shown}</output>
      <p>{seen}</p>
      <p>{returned}</p>
      <ErrorBanner message={error} />
      <button onClick={() => void save()}>salvează</button>
      <button onClick={() => void download(async () => unwrap(await reports()), 'Descărcat')}>descarcă</button>
      <span>{busy ? 'ocupat' : 'liber'}</span>
    </>
  );
}
/** O fișă cu drumul documentului și o acțiune; `version` e versiunea citită a documentului. */
function Card({ version }: { readonly version: string }) {
  const { error, run } = useRunner(version);
  return (
    <>
      <ErrorBanner message={error} />
      <button onClick={() => void run(() => send({}), 'Salvat')}>acționează</button>
      <DocumentTrailPanel document={{ module: 'sales', documentType: 'Sales.Invoice', documentId: 1 }} />
    </>
  );
}
const press = (name: string) => fireEvent.click(screen.getByRole('button', { name }));

describe('fișa care rămâne pe ecran după acțiune', () => {
  it('drumul documentului se recitește: acțiunea poate lega sau dezlega documente', async () => {
    const trail = vi.fn(() => ({ links: [] }));
    showScreen(<Card version="A" />, { reads: { '/api/core/document-links/trail': trail } });
    await waitFor(() => expect(trail).toHaveBeenCalledTimes(1));
    press('acționează');
    await waitFor(() => expect(trail).toHaveBeenCalledTimes(2));
  });

  it('eroarea ține de versiunea pe care s-a încercat', async () => {
    function Sheets() {
      const [version, setVersion] = useState('A');
      return (
        <>
          <Card version={version} />
          <button onClick={() => setVersion('B')}>altă versiune</button>
        </>
      );
    }
    showScreen(<Sheets />, { reads: { '/api/core/document-links/trail': { links: [] } } });
    failWrites(true);
    press('acționează');
    expect(await screen.findByText('Refuzat de server.')).toBeInTheDocument();
    press('altă versiune');
    await waitFor(() => expect(screen.queryByText('Refuzat de server.')).toBeNull());
    press('acționează');
    expect(await screen.findByText('Refuzat de server.')).toBeInTheDocument();
  });
});

describe('rularea unei acțiuni a documentului', () => {
  const open = async () => {
    showScreen(<Sheet />, { reads: { [PATH]: ['vechi'] } });
    await screen.findByText('["vechi"]');
  };

  it('urmarea rulează după recitire, cu rezultatul; al doilea clic nu trimite nimic', async () => {
    await open();
    const { gate, open: release } = held();
    changeReads({ [PATH]: () => gate.then(() => ['nou']) });
    press('salvează');
    press('salvează');
    expect(await screen.findByText('ocupat')).toBeInTheDocument();
    await waitFor(() => expect(writes).toHaveLength(1));
    expect(screen.queryByText('după 900')).toBeNull();
    await expectLockedUntil(release);
    expect(await screen.findByText('după 900')).toBeInTheDocument();
    expect(screen.getByText('["nou"]')).toBeInTheDocument();
    expect(await screen.findByText('întors 900')).toBeInTheDocument();
    expect(screen.getByText('liber')).toBeInTheDocument();
    expect(writes).toHaveLength(1);
    expect(notify).toHaveBeenCalledExactlyOnceWith('Salvat 900');
  });

  it('refuzul se vede în pagină și ca notificare, fără urmare; încercarea următoare îl șterge', async () => {
    await open();
    failWrites(true);
    press('salvează');
    expect(await screen.findByText('Refuzat de server.')).toBeInTheDocument();
    expect(await screen.findByText('întors nimic')).toBeInTheDocument();
    expect(notify).toHaveBeenCalledExactlyOnceWith('Refuzat de server.', 'error');
    expect(screen.queryByText('după 900')).toBeNull();
    failWrites(false);
    press('salvează');
    expect(await screen.findByText('după 900')).toBeInTheDocument();
    expect(screen.queryByText('Refuzat de server.')).toBeNull();
  });
});

describe('descărcarea unui fișier', () => {
  const FILE = '/api/proba/pdf';

  it('nu blochează ecranul și nu recitește nimic; al doilea clic nu cere fișierul din nou', async () => {
    const { gate, open: release } = held();
    let asked = 0;
    const file = () => {
      asked += 1;
      return gate;
    };
    showScreen(<Sheet />, { reads: { [PATH]: ['vechi'], [FILE]: file } });
    await screen.findByText('["vechi"]');
    changeReads({ [PATH]: ['nou'] });
    press('descarcă');
    press('descarcă');
    expect(await screen.findByText('ocupat')).toBeInTheDocument();
    expect(screenLock.isLocked()).toBe(false);
    await release();
    expect(await screen.findByText('liber')).toBeInTheDocument();
    expect(asked).toBe(1);
    expect(screen.getByText('["vechi"]')).toBeInTheDocument();
    expect(notify).toHaveBeenCalledExactlyOnceWith('Descărcat');
  });

  it('eroarea se vede în pagină și ca notificare; scrierea următoare o șterge', async () => {
    const down = () => {
      throw new Error('Fără rețea');
    };
    showScreen(<Sheet />, { reads: { [PATH]: ['vechi'], [FILE]: down } });
    await screen.findByText('["vechi"]');
    press('descarcă');
    expect(await screen.findByText('Fără rețea')).toBeInTheDocument();
    expect(notify).toHaveBeenCalledExactlyOnceWith('Fără rețea', 'error');
    press('salvează');
    expect(await screen.findByText('după 900')).toBeInTheDocument();
    expect(screen.queryByText('Fără rețea')).toBeNull();
  });
});

describe('formularele acțiunilor unui document', () => {
  const REASONS = '/api/sales/nomenclatures/{kind}';
  const reasons = [{ id: 4, code: 'M4', name: 'Motivul 4', isActive: true, reasonKind: 2 }];

  /** Motivul trimis duce la alt document, fără să închidă formularul. */
  function Cancel() {
    const { busy, run } = useRunner();
    return (
      <ReasonForm
        kind={2}
        title="Motivul"
        action="anulează"
        busy={busy}
        onCancel={() => undefined}
        onSubmit={(reasonId, note, markClean) => void run(() => send({ reasonId, note }), 'Anulat', markClean)}
      />
    );
  }

  it('motivul ales și nota rămân nesalvate până la trimiterea reușită', async () => {
    showScreen(<Cancel />, { reads: { [REASONS]: reasons } });
    await screen.findByRole('option', { name: /M4/ });
    await expectClean();
    fireEvent.change(screen.getByRole('combobox'), { target: { value: '4' } });
    await expectDirty();
    fireEvent.change(screen.getByRole('textbox'), { target: { value: 'nota' } });
    await expectSaveCycle(() => {
      press('anulează');
    });
    expect(writes.at(-1)?.body).toEqual({ reasonId: 4, note: 'nota' });
  });

  it('trimite numai la o adresă pe care o primește serverul', () => {
    const sent: (string | null)[] = [];
    showScreen(<SendForm defaultRecipient="<ion@exemplu.ro>" busy={false} onSend={(_, to) => sent.push(to)} onCancel={() => undefined} />, { reads: {} });
    const send = screen.getByRole('button', { name: 'Trimite' });
    expect(send).toBeDisabled();
    expect(screen.getByRole('textbox')).toBeInvalid();
    expect(screen.getByText('E-mailul nu este valid.')).toBeVisible();
    // Câmpul gol cere adresa prin butonul oprit, nu printr-o eroare.
    fireEvent.change(screen.getByRole('textbox'), { target: { value: '' } });
    expect(send).toBeDisabled();
    expect(screen.queryByText('E-mailul nu este valid.')).toBeNull();
    // Cât se scrie, adresa neterminată nu e o greșeală; la ieșirea din câmp, da.
    fireEvent.change(screen.getByRole('textbox'), { target: { value: 'ion@' } });
    expect(send).toBeDisabled();
    expect(screen.queryByText('E-mailul nu este valid.')).toBeNull();
    fireEvent.blur(screen.getByRole('textbox'));
    expect(screen.getByText('E-mailul nu este valid.')).toBeVisible();
    fireEvent.change(screen.getByRole('textbox'), { target: { value: ' ion@exemplu.ro ' } });
    fireEvent.blur(screen.getByRole('textbox'));
    expect(screen.queryByText('E-mailul nu este valid.')).toBeNull();
    fireEvent.click(send);
    expect(sent).toEqual(['ion@exemplu.ro']);
  });

  it('adresa propusă nu e o modificare, cea scrisă da', async () => {
    const { router } = showScreen(<SendForm defaultRecipient="a@b.ro" busy={false} onSend={() => undefined} onCancel={() => undefined} />, { reads: {} });
    await expectClean();
    fireEvent.change(screen.getByRole('textbox'), { target: { value: 'c@d.ro' } });
    await expectDirty();
    void router.navigate('/alt-ecran');
    await answerLeave(false);
    expect(screen.getByRole('textbox')).toHaveValue('c@d.ro');
  });
});
