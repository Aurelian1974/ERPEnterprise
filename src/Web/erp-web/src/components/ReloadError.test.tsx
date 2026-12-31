import { useEffect, useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { act, cleanup, fireEvent, screen, waitFor } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { ApiError } from '../api/problem';
import { t } from '../i18n';
import { showScreen } from '../testing/formHarness';
import { LoadError } from './LoadError';
import { reloadErrorDelay } from './ReloadError';
import { unsavedChanges } from './UnsavedChanges';
import { usePreview } from './usePreview';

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

/** O citire a ecranului, spusă de el cum cere testul: deloc, prin `LoadError` cu cauza ei sau cu un text propriu. */
function Read({ name, answer, says }: { readonly name: string; readonly answer: () => Promise<string>; readonly says?: 'cauza' | 'text propriu' }) {
  const query = useQuery({ queryKey: ['citire', name], queryFn: answer });
  return (
    <>
      <p>{query.data}</p>
      {says !== undefined && query.isError && (
        <LoadError message={says === 'cauza' ? query.error.message : `Nu s-a încărcat: ${name}`} onRetry={() => void query.refetch()} />
      )}
    </>
  );
}
const failed = (message: string) => () => Promise.reject(new Error(message));
const refused = (status: number, detail: string) => () => Promise.reject(new ApiError(status, { detail }));
/** Afișează citirile și așteaptă până trece și întârzierea anunțului. */
const showReads = async (page: React.ReactElement) => {
  const view = showScreen(page, { reads: {} });
  await waitFor(() => expect(view.client.isFetching()).toBe(0));
  await pastDelay();
  return view;
};
const notices = () => screen.queryAllByRole('alert').map((alert) => alert.textContent.replace(t('app.retry'), '').trim());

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

  it('datele vechi se anunță înaintea listelor necitite, iar reîncercarea le aduce pe amândouă', async () => {
    let works = true;
    const list = () => (works ? Promise.resolve('Gestiunea 1') : Promise.reject(new Error('Fără rețea')));
    function Form() {
      const [open, setOpen] = useState(false);
      return (
        <>
          <Page />
          {open && <Read name="gestiuni" answer={list} />}
          <button type="button" onClick={() => setOpen(true)}>
            deschide
          </button>
        </>
      );
    }
    works = false;
    await show(<Form />);
    fireEvent.click(screen.getByRole('button', { name: 'deschide' }));
    await pastDelay();
    expect(notices()).toEqual([t('app.reloadError')]);
    online = true;
    works = true;
    act(() => screen.getByRole('button', { name: t('app.retry') }).click());
    expect(await screen.findByText('Gestiunea 1')).toBeInTheDocument();
    await waitFor(() => expect(notices()).toEqual([]));
  });

  it('o citire din fundal a cadrului nu privește ecranul', async () => {
    const { client } = await show(<Page background />);
    expect(client.getQueryState(['proba'])?.status).toBe('error');
    await pastDelay();
    expect(screen.queryByRole('alert')).toBeNull();
  });
});

describe('citirile care nu au adus niciodată date (R241)', () => {
  it('lista de alegere necitită se anunță, iar reîncercarea o aduce', async () => {
    let works = false;
    await showReads(<Read name="gestiuni" answer={() => (works ? Promise.resolve('Gestiunea 1') : Promise.reject(new Error('Fără rețea')))} />);
    expect(notices()).toEqual([t('app.loadPartError')]);
    works = true;
    act(() => screen.getByRole('button', { name: t('app.retry') }).click());
    expect(await screen.findByText('Gestiunea 1')).toBeInTheDocument();
    await waitFor(() => expect(notices()).toEqual([]));
  });

  it('o eroare fără text se anunță și ea, oricare ar fi mesajul ecranului despre altă citire', async () => {
    await showReads(
      <>
        <Read name="gestiuni" answer={failed('')} />
        <Read name="fisa" answer={failed('Fără rețea')} says="cauza" />
      </>,
    );
    expect(notices().sort()).toEqual(['Fără rețea', t('app.loadPartError')]);
  });

  it.each([401, 403, 404])('refuzul %i al unei liste pe care utilizatorul nu are voie să o vadă nu e o eroare de arătat (UI-07)', async (status) => {
    const { client } = await showReads(<Read name="gestiuni" answer={refused(status, 'Fără drept')} />);
    expect(client.getQueryState(['citire', 'gestiuni'])?.status).toBe('error');
    expect(notices()).toEqual([]);
  });

  it('refuzul din alt motiv se anunță cu textul serverului, o singură dată', async () => {
    const reason = 'Vânzările nu sunt inițializate pentru firmă.';
    await showReads(
      <>
        <Read name="canale" answer={refused(409, reason)} />
        <Read name="zone" answer={refused(409, reason)} />
        <Read name="agenti" answer={refused(403, 'Fără drept')} />
      </>,
    );
    expect(notices()).toEqual([t('app.loadPartRefused', { reason })]);
  });

  it('ecranul care scrie cauza nu primește și anunțul, oricâte citiri au căzut din ea; altă cauză se anunță', async () => {
    const view = await showReads(
      <>
        <Read name="fisa" answer={failed('Fără rețea')} says="cauza" />
        <Read name="gestiuni" answer={failed('Fără rețea')} />
      </>,
    );
    expect(notices()).toEqual(['Fără rețea']);
    view.unmount();
    await showReads(
      <>
        <Read name="fisa" answer={failed('Fără rețea')} says="cauza" />
        <Read name="gestiuni" answer={failed('Timp depășit')} />
      </>,
    );
    expect(notices().sort()).toEqual(['Fără rețea', t('app.loadPartError')]);
  });

  it('un mesaj care cuprinde și altă cauză, mai scurtă, le acoperă pe amândouă', async () => {
    await showReads(
      <>
        <Read name="gestiuni" answer={failed('Eroare')} />
        <Read name="fisa" answer={failed('Eroare la citirea fișei')} says="cauza" />
      </>,
    );
    expect(notices()).toEqual(['Eroare la citirea fișei']);
  });

  it('textul propriu al ecranului ține locul unei singure cauze, iar pe cel al altei citiri nu îl ia', async () => {
    const view = await showReads(
      <>
        <Read name="drept" answer={refused(403, 'Fără drept')} />
        <Read name="fisa" answer={failed('Fără rețea')} says="text propriu" />
      </>,
    );
    expect(notices()).toEqual(['Nu s-a încărcat: fisa']);
    view.unmount();
    await showReads(
      <>
        <Read name="fisa" answer={failed('Fără rețea')} says="text propriu" />
        <Read name="gestiuni" answer={failed('Timp depășit')} />
      </>,
    );
    expect(notices().sort()).toEqual(['Nu s-a încărcat: fisa', t('app.loadPartError')]);
  });

  it('eroarea dintr-un tab ascuns acoperă numai citirea ei, chiar dacă lista vizibilă a căzut din aceeași cauză', async () => {
    const hiddenTab = (
      <div hidden>
        <Read name="istoric" answer={failed('Fără rețea')} says="cauza" />
      </div>
    );
    const view = await showReads(hiddenTab);
    expect(notices()).toEqual([]);
    view.unmount();
    await showReads(
      <>
        {hiddenTab}
        <Read name="gestiuni" answer={failed('Fără rețea')} />
      </>,
    );
    expect(notices()).toEqual([t('app.loadPartError')]);
  });

  it('mesajul propriu al ecranului nu e precedat de anunțul comun (UI-12)', async () => {
    const seen = new Set<string>();
    const observer = new MutationObserver(() => notices().forEach((text) => seen.add(text)));
    observer.observe(document.body, { childList: true, subtree: true });
    await showReads(<Read name="fisa" answer={failed('Fără rețea')} says="cauza" />);
    expect([...seen]).toEqual(['Fără rețea']);
    // Ecranul care își scrie eroarea cu puțin mai târziu (după un efect al lui) ajunge și el înaintea anunțului.
    function Late() {
      const query = useQuery({ queryKey: ['citire', 'tarziu'], queryFn: failed('Timp depășit') });
      const [text, setText] = useState<string>();
      useEffect(() => {
        const timer = setTimeout(() => setText(query.error?.message), reloadErrorDelay / 4);
        return () => clearTimeout(timer);
      }, [query.error]);
      return text === undefined ? null : <LoadError message={text} onRetry={() => void query.refetch()} />;
    }
    cleanup();
    seen.clear();
    showScreen(<Late />, { reads: {} });
    // `waitFor`, nu `act`: în `act`, ecranul s-ar desena abia la sfârșitul așteptării, deci după ce s-a judecat anunțul.
    await waitFor(() => expect(notices()).toEqual(['Timp depășit']));
    await pastDelay();
    observer.disconnect();
    expect([...seen]).toEqual(['Timp depășit']);
  });

  it('anunțul pleacă de îndată ce ecranul începe să spună el eroarea, fără să stea lângă mesajul ei (UI-12)', async () => {
    function Form() {
      const [told, setTold] = useState(false);
      return (
        <>
          <button type="button" onClick={() => setTold(true)}>
            adaugă
          </button>
          <Read name="unitati" answer={failed('Fără rețea')} {...(told ? { says: 'cauza' } : {})} />
        </>
      );
    }
    await showReads(<Form />);
    expect(notices()).toEqual([t('app.loadPartError')]);
    fireEvent.click(screen.getByRole('button', { name: 'adaugă' }));
    await act(() => new Promise((resolve) => setTimeout(resolve, reloadErrorDelay / 4)));
    expect(notices()).toEqual(['Fără rețea']);
  });

  it('datele fără de care ecranul lucrează (`meta.optional`): lipsa lor nu se anunță, recitirea eșuată peste ele da', async () => {
    let works = false;
    function Optional() {
      const query = useQuery({
        queryKey: ['optional'],
        queryFn: () => (works ? Promise.resolve('locații') : Promise.reject(new Error('Fără rețea'))),
        meta: { optional: true },
      });
      return <p>{query.data ?? 'fără locații'}</p>;
    }
    const { client } = await showReads(<Optional />);
    expect(client.getQueryState(['optional'])?.status).toBe('error');
    expect(notices()).toEqual([]);
    works = true;
    await act(() => client.invalidateQueries());
    expect(await screen.findByText('locații')).toBeInTheDocument();
    works = false;
    await act(() => client.invalidateQueries());
    await pastDelay();
    expect(notices()).toEqual([t('app.reloadError')]);
    works = true;
    fireEvent.click(screen.getByRole('button', { name: t('app.retry') }));
    await waitFor(() => expect(notices()).toEqual([]));
  });

  it('estimarea refuzată nu se anunță (motivul îl spune salvarea), cea căzută din rețea da', async () => {
    function Estimate({ answer }: { readonly answer: () => Promise<string> }) {
      return <p>{usePreview(['estimare'], { qty: 1 }, answer) ?? '—'}</p>;
    }
    const view = await showReads(<Estimate answer={refused(400, 'Cantitatea depășește restul.')} />);
    await waitFor(() => expect(view.client.getQueryCache().getAll()[0]?.state.status).toBe('error'));
    await pastDelay();
    expect(notices()).toEqual([]);
    view.unmount();
    await showReads(<Estimate answer={failed('Fără rețea')} />);
    expect(await screen.findByText(t('app.loadPartError'))).toBeInTheDocument();
  });
});
