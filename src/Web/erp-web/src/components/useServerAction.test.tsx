import { useState } from 'react';
import { fireEvent, screen, waitFor } from '@testing-library/react';
import { useQuery } from '@tanstack/react-query';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { api } from '../api/client';
import { ApiError, unwrap } from '../api/problem';
import { t } from '../i18n';
import {
  answerLeave,
  changeReads,
  expectClean,
  expectDirty,
  expectLockedUntil,
  expectSaveCycle,
  held,
  noQuestion,
  showScreen,
  writes,
} from '../testing/formHarness';
import { unsavedChanges } from './UnsavedChanges';
import { useDraftGuard } from './useDraftGuard';
import { useDocumentAction, useServerAction, useToastAction, useToastDocumentAction } from './useServerAction';

const notify = vi.hoisted(() => vi.fn());
vi.mock('../api/client', async () => (await import('../testing/formHarness')).clientMock);
vi.mock('./Notifier', () => ({ useNotifier: () => ({ notify }) }));

afterEach(() => {
  unsavedChanges.clear();
  notify.mockClear();
});

const PATH = '/api/proba';
/** Clientul API pe o cale de probă, care nu e în contract. */
const client = api as unknown as Record<'GET' | 'POST', (path: string, init?: object) => Promise<{ data?: unknown; response: Response }>>;
const KEY = ['proba'];

/** O fișă cu un câmp: „salvează” trimite schița, „validează” pleacă de la documentul salvat, „renunță” e o acțiune oprită de utilizator. */
function Sheet() {
  const [text, setText] = useState('');
  const guard = useDraftGuard(text);
  const read = useQuery({ queryKey: KEY, queryFn: async () => unwrap(await client.GET(PATH)) });
  const saving = useServerAction(KEY);
  const document = useDocumentAction(KEY);
  const send = () => client.POST(PATH, { body: { text } }).then(unwrap);
  const clear = () => {
    setText('');
    guard.markClean();
  };
  return (
    <>
      <output>{JSON.stringify(read.data)}</output>
      <input aria-label="text" className="num" value={text} onChange={(e) => setText(e.target.value)} />
      <button onClick={() => void saving.run(send, 'common.saved', clear)}>salvează</button>
      <button onClick={() => void saving.run(() => Promise.resolve(false), 'common.saved', clear)}>renunță</button>
      <button onClick={() => void document.run(send, () => 'Validat 900')}>validează</button>
      <p role="alert">{saving.error ?? document.error}</p>
    </>
  );
}
const press = (name: string) => fireEvent.click(screen.getByRole('button', { name }));
const write = (value: string) => fireEvent.change(screen.getByLabelText('text'), { target: { value } });

describe('scrierea pe server cu tot ce o însoțește', () => {
  it('eșecul păstrează schița și arată motivul; reușita golește câmpurile, recitește și anunță', async () => {
    showScreen(<Sheet />, { reads: { [PATH]: ['vechi'] } });
    await screen.findByText('["vechi"]');
    changeReads({ [PATH]: ['nou'] });
    write('ceva');
    await expectSaveCycle(async () => {
      press('salvează');
      if (writes.length === 0) {
        expect(await screen.findByText('Refuzat de server.')).toBeInTheDocument();
        expect(notify).not.toHaveBeenCalled();
      }
    });
    expect(await screen.findByText('["nou"]')).toBeInTheDocument();
    expect(screen.getByLabelText('text')).toHaveValue('');
    expect(screen.getByRole('alert')).toBeEmptyDOMElement();
    await waitFor(() => expect(notify).toHaveBeenCalledExactlyOnceWith(t('common.saved')));
  });

  it('câmpurile se golesc înaintea recitirii, iar ecranul rămâne blocat până la sfârșitul ei', async () => {
    showScreen(<Sheet />, { reads: { [PATH]: ['vechi'] } });
    await screen.findByText('["vechi"]');
    const { gate, open } = held();
    changeReads({ [PATH]: () => gate });
    write('ceva');
    press('salvează');
    await expectClean();
    expect(notify).not.toHaveBeenCalled();
    await expectLockedUntil(open);
    expect(notify).toHaveBeenCalledOnce();
  });

  it('o acțiune la care utilizatorul a renunțat nu golește, nu recitește și nu anunță', async () => {
    showScreen(<Sheet />, { reads: { [PATH]: ['vechi'] } });
    await screen.findByText('["vechi"]');
    changeReads({ [PATH]: ['nou'] });
    write('ceva');
    press('renunță');
    await new Promise((resolve) => setTimeout(resolve, 20));
    expect(screen.getByLabelText('text')).toHaveValue('ceva');
    expect(screen.getByText('["vechi"]')).toBeInTheDocument();
    expect(notify).not.toHaveBeenCalled();
  });
});

describe('acțiunea unui document salvat', () => {
  it('cu o schiță nesalvată întreabă: „Rămân” nu trimite nimic, „Renunț” continuă', async () => {
    showScreen(<Sheet />, { reads: {} });
    write('ceva');
    await expectDirty();
    press('validează');
    await answerLeave(false);
    expect(writes).toHaveLength(0);
    expect(screen.getByLabelText('text')).toHaveValue('ceva');
    press('validează');
    await answerLeave(true);
    await waitFor(() => expect(writes).toHaveLength(1));
    await waitFor(() => expect(notify).toHaveBeenCalledExactlyOnceWith('Validat 900'));
  });

  it('un număr ambiguu din schiță nu oprește acțiunea după „Renunț”: ea nu trimite schița', async () => {
    showScreen(<Sheet />, { reads: {} });
    write('1.500');
    press('salvează');
    expect(writes).toHaveLength(0);
    expect(notify).toHaveBeenCalledTimes(1);
    press('validează');
    press('validează');
    await answerLeave(true);
    await waitFor(() => expect(writes).toHaveLength(1));
    await waitFor(() => expect(notify).toHaveBeenLastCalledWith('Validat 900'));
    expect(notify).toHaveBeenCalledTimes(2);
  });

  it('fără modificări pleacă fără întrebare', async () => {
    showScreen(<Sheet />, { reads: {} });
    press('validează');
    await waitFor(() => expect(writes).toHaveLength(1));
    noQuestion();
  });
});

/** Aceeași fișă, cu erorile ca notificări. */
function ToastSheet({ send }: { readonly send: () => Promise<{ id: number }> }) {
  const [text, setText] = useState('');
  const [opened, setOpened] = useState(0);
  const guard = useDraftGuard(text);
  const saving = useToastAction(KEY);
  const document = useToastDocumentAction(KEY);
  const done = (saved: { id: number }) => {
    setOpened(saved.id);
    guard.markClean();
  };
  return (
    <>
      <output>{opened}</output>
      <input aria-label="text" value={text} onChange={(e) => setText(e.target.value)} />
      <button onClick={() => void saving.run(send, 'common.saved', done)}>salvează</button>
      <button onClick={() => void document.run(send, (saved) => `Validat ${saved.id}`, done)}>validează</button>
    </>
  );
}

describe('acțiunile cu eroarea ca notificare', () => {
  const refused = new ApiError(400, { detail: 'Datele trimise nu sunt valide.', errors: { Qty: ['Cantitatea e obligatorie.'] } });

  it('arată erorile pe câmp ale serverului și textul erorilor proprii ale ecranului; schița rămâne', async () => {
    const send = vi.fn<() => Promise<{ id: number }>>().mockRejectedValueOnce(refused).mockRejectedValueOnce(new Error('Suma nu e validă.'));
    showScreen(<ToastSheet send={send} />, { reads: {} });
    write('ceva');
    press('salvează');
    await waitFor(() => expect(notify).toHaveBeenLastCalledWith('Cantitatea e obligatorie.', 'error'));
    await waitFor(() => {
      press('salvează');
      expect(notify).toHaveBeenLastCalledWith('Suma nu e validă.', 'error');
    });
    expect(screen.getByLabelText('text')).toHaveValue('ceva');
    await expectDirty();
  });

  it('`onDone` primește răspunsul; acțiunea documentului întreabă întâi', async () => {
    const send = vi.fn(() => Promise.resolve({ id: 7 }));
    showScreen(<ToastSheet send={send} />, { reads: {} });
    write('ceva');
    press('validează');
    await answerLeave(false);
    expect(send).not.toHaveBeenCalled();
    press('validează');
    await answerLeave(true);
    expect(await screen.findByText('7')).toBeInTheDocument();
    await waitFor(() => expect(notify).toHaveBeenCalledExactlyOnceWith('Validat 7'));
    await expectClean();
  });
});
