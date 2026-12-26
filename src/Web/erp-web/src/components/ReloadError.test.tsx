import { useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { act, fireEvent, screen, waitFor } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { t } from '../i18n';
import { showScreen } from '../testing/formHarness';
import { LoadError } from './LoadError';
import { reloadErrorDelay } from './ReloadError';
import { unsavedChanges } from './UnsavedChanges';

vi.mock('../api/client', async () => (await import('../testing/formHarness')).clientMock);

afterEach(() => unsavedChanges.clear());

let online = true;
const read = () => (online ? Promise.resolve('date') : Promise.reject(new Error('Fără rețea')));

function Page({ background = false, ownError = false }: { readonly background?: boolean; readonly ownError?: boolean }) {
  const query = useQuery({ queryKey: ['proba'], queryFn: read, meta: { background } });
  return (
    <>
      <p>{query.data}</p>
      {ownError && query.isError && <LoadError message="Eroarea ecranului" onRetry={() => void query.refetch()} />}
    </>
  );
}
const show = async (page: React.ReactElement) => {
  online = true;
  const view = showScreen(page, { reads: {} });
  await screen.findByText('date');
  expect(screen.queryByRole('alert')).toBeNull();
  online = false;
  await act(() => view.client.invalidateQueries());
  return view;
};

/** Trece de intarzierea anuntului: abia atunci absenta lui spune ceva. */
const pastDelay = () => act(() => new Promise((resolve) => setTimeout(resolve, reloadErrorDelay + 100)));

describe('datele de pe ecran care nu s-au putut reciti (UI-12, UI-18)', () => {
  it('se anunță, datele rămân, iar reîncercarea reușită scoate anunțul', async () => {
    await show(<Page />);
    expect(await screen.findByRole('alert')).toHaveTextContent(t('app.reloadError'));
    expect(screen.getByText('date')).toBeInTheDocument();
    online = true;
    act(() => screen.getByRole('button', { name: t('app.retry') }).click());
    await waitFor(() => expect(screen.queryByRole('alert')).toBeNull());
  });

  it('ecranul care își arată singur eroarea nu o primește de două ori', async () => {
    await show(<Page ownError />);
    expect(await screen.findByRole('alert')).toHaveTextContent('Eroarea ecranului');
    await pastDelay();
    expect(screen.getAllByRole('alert')).toHaveLength(1);
    expect(screen.getByRole('alert')).toHaveTextContent('Eroarea ecranului');
  });

  it('eroarea altei citiri, vizibilă sau rămasă într-un tab ascuns, nu ține locul anunțului; după reîncărcare dispar amândouă', async () => {
    let failsOther = true;
    function Tabs() {
      const [tab, setTab] = useState('general');
      const main = useQuery({ queryKey: ['fisa'], queryFn: read });
      const other = useQuery({ queryKey: ['subventii'], queryFn: () => (failsOther ? Promise.reject(new Error('Fără rețea')) : Promise.resolve('subvenții')) });
      return (
        <>
          <p>{main.data}</p>
          <button type="button" onClick={() => setTab(tab === 'general' ? 'altul' : 'general')}>
            schimbă
          </button>
          <div hidden={tab !== 'altul'}>{other.isError && <LoadError message="Eroarea subvențiilor" onRetry={() => void other.refetch()} />}</div>
        </>
      );
    }
    online = true;
    const { client } = showScreen(<Tabs />, { reads: {} });
    await screen.findByText('date');
    // Fișa e la zi: eroarea tabului ascuns o spune tabul, când se deschide.
    await pastDelay();
    expect(screen.queryByText(t('app.reloadError'))).toBeNull();
    online = false;
    await act(() => client.invalidateQueries());
    expect(await screen.findByText(t('app.reloadError'))).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'schimbă' }));
    await pastDelay();
    expect(screen.getByText('Eroarea subvențiilor')).toBeVisible();
    expect(screen.getByText(t('app.reloadError'))).toBeInTheDocument();
    online = true;
    failsOther = false;
    await act(() => client.invalidateQueries());
    await waitFor(() => expect(screen.queryAllByRole('alert', { hidden: true })).toHaveLength(0));
  });

  it('datele vechi dintr-un tab ascuns se anunță, chiar dacă tabul are eroarea lui; la deschiderea tabului rămâne numai ea', async () => {
    function Tabs() {
      const [open, setOpen] = useState(false);
      return (
        <>
          <button type="button" onClick={() => setOpen(true)}>
            deschide
          </button>
          <div hidden={!open}>
            <Page ownError />
          </div>
        </>
      );
    }
    await show(<Tabs />);
    expect(await screen.findByText(t('app.reloadError'))).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'deschide' }));
    await waitFor(() => expect(screen.queryByText(t('app.reloadError'))).toBeNull());
    expect(screen.getByText('Eroarea ecranului')).toBeVisible();
  });

  it('o citire din fundal a cadrului nu privește ecranul', async () => {
    const { client } = await show(<Page background />);
    expect(client.getQueryState(['proba'])?.status).toBe('error');
    await pastDelay();
    expect(screen.queryByRole('alert')).toBeNull();
  });
});
