import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { screenLock } from '../components/screenLock';
import { TwoFactorPage } from './TwoFactorPage';

const get = vi.fn();
const post = vi.fn();

vi.mock('../api/client', () => ({
  api: { GET: (path: string, init: unknown) => get(path, init) as unknown, POST: (path: string, init: unknown) => post(path, init) as unknown },
}));
vi.mock('@syncfusion/ej2-react-notifications', () => ({ ToastComponent: () => null }));

function renderPage() {
  render(
    <QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>
      <TwoFactorPage />
    </QueryClientProvider>,
  );
}

describe('autentificarea în doi pași', () => {
  beforeEach(() => {
    get.mockReset();
    post.mockReset();
    vi.spyOn(window, 'confirm').mockReturnValue(true);
  });

  it('la eroarea de încărcare arată „Reîncearcă” și reîncarcă starea', async () => {
    get.mockResolvedValueOnce({ error: { title: 'x' }, response: new Response(null, { status: 500 }) });
    get.mockResolvedValueOnce({
      data: { enabled: true, required: true, sharedKey: null, qrSvg: null },
      response: new Response(null, { status: 200 }),
    });

    renderPage();
    await userEvent.click(await screen.findByRole('button', { name: 'Reîncearcă' }));

    expect(await screen.findByText(/este obligatorie pentru acest cont/)).toBeInTheDocument();
    expect(get).toHaveBeenCalledTimes(2);
  });

  async function fillRegenerate() {
    get.mockResolvedValue({ data: { enabled: true, required: true, sharedKey: null, qrSvg: null }, response: new Response(null, { status: 200 }) });
    renderPage();
    await userEvent.type(await screen.findByLabelText('Parola contului'), 'Parola#2026x');
    await userEvent.type(screen.getByLabelText('Cod din aplicație'), '123 456');
    await userEvent.click(screen.getByRole('button', { name: 'Generează coduri noi' }));
  }

  it('cu 2FA obligatoriu generează coduri de rezervă noi cu parola și codul și le arată o singură dată', async () => {
    post.mockResolvedValueOnce({ data: { codes: ['AAAAA-11111', 'BBBBB-22222'] }, response: new Response(null, { status: 200 }) });

    await fillRegenerate();

    expect(await screen.findByText('AAAAA-11111')).toBeInTheDocument();
    expect(screen.getByText('BBBBB-22222')).toBeInTheDocument();
    expect(post).toHaveBeenCalledWith('/api/account/two-factor/recovery-codes', { body: { password: 'Parola#2026x', code: '123 456' } });
    expect(screen.getByRole('button', { name: 'Am salvat codurile' })).toBeInTheDocument();
  });

  it('la codul refuzat de server arată mesajul și nu arată coduri', async () => {
    post.mockResolvedValueOnce({
      error: { title: 'Cerere invalidă', detail: 'Codul nu este corect. Verifică ora telefonului și reîncearcă.', code: 'IDS_TWO_FACTOR_CODE_INVALID' },
      response: new Response(null, { status: 400 }),
    });

    await fillRegenerate();

    expect((await screen.findAllByText(/Codul nu este corect/)).length).toBeGreaterThan(0);
    expect(screen.queryByRole('button', { name: 'Am salvat codurile' })).not.toBeInTheDocument();
    expect(screen.getByLabelText('Parola contului')).toHaveValue('');
  });

  it('activarea trimite o singură cerere, cu ecranul blocat, și arată codurile fără să recitească starea', async () => {
    get.mockResolvedValue({ data: { enabled: false, required: false, sharedKey: 'CHEIE', qrSvg: '<svg/>' }, response: new Response(null, { status: 200 }) });
    let answer: (value: unknown) => void = () => undefined;
    post.mockReturnValue(new Promise((resolve) => (answer = resolve)));
    renderPage();
    await userEvent.type(await screen.findByLabelText('Parola contului'), 'Parola#2026x');
    await userEvent.type(screen.getByLabelText('Cod din aplicație'), '123456');
    const form = screen.getByLabelText('Parola contului').closest('form') as HTMLFormElement;
    fireEvent.submit(form);
    fireEvent.submit(form);
    await waitFor(() => expect(screenLock.isLocked()).toBe(true));
    answer({ data: { codes: ['CCCCC-33333'] }, response: new Response(null, { status: 200 }) });

    expect(await screen.findByText('CCCCC-33333')).toBeInTheDocument();
    await waitFor(() => expect(screenLock.isLocked()).toBe(false));
    expect(post).toHaveBeenCalledTimes(1);
    expect(get).toHaveBeenCalledTimes(1);
  });

  it('după dezactivare starea se recitește, iar un refuz golește numai parola', async () => {
    get.mockResolvedValueOnce({ data: { enabled: true, required: false, sharedKey: null, qrSvg: null }, response: new Response(null, { status: 200 }) });
    get.mockResolvedValue({ data: { enabled: false, required: false, sharedKey: 'CHEIE', qrSvg: '<svg/>' }, response: new Response(null, { status: 200 }) });
    post.mockResolvedValueOnce({ error: { detail: 'Parola nu este corectă.' }, response: new Response(null, { status: 400 }) });
    renderPage();
    const button = await screen.findByRole('button', { name: 'Dezactivează 2FA' });
    const form = within(button.closest('form') as HTMLFormElement);
    await userEvent.type(form.getByLabelText('Parola contului'), 'gresita');
    await userEvent.type(form.getByLabelText('Cod din aplicație'), '123456');
    await userEvent.click(button);
    expect(await form.findByText('Parola nu este corectă.')).toBeInTheDocument();
    expect(form.getByLabelText('Parola contului')).toHaveValue('');
    expect(form.getByLabelText('Cod din aplicație')).toHaveValue('123456');

    post.mockResolvedValueOnce({ data: undefined, response: new Response(null, { status: 204 }) });
    await userEvent.type(form.getByLabelText('Parola contului'), 'Parola#2026x');
    await userEvent.click(button);
    expect(await screen.findByText('CHEIE')).toBeInTheDocument();
    expect(get).toHaveBeenCalledTimes(2);
  });

  it('dezactivarea cere parola și codul din aplicație', async () => {
    get.mockResolvedValue({ data: { enabled: true, required: false, sharedKey: null, qrSvg: null }, response: new Response(null, { status: 200 }) });
    post.mockResolvedValueOnce({ data: undefined, response: new Response(null, { status: 204 }) });
    renderPage();
    const button = await screen.findByRole('button', { name: 'Dezactivează 2FA' });
    const form = within(button.closest('form') as HTMLFormElement);

    await userEvent.type(form.getByLabelText('Parola contului'), 'Parola#2026x');
    await userEvent.click(button);
    expect(await form.findByText(/obligatoriu/i)).toBeInTheDocument();
    expect(post).not.toHaveBeenCalled();

    await userEvent.type(form.getByLabelText('Cod din aplicație'), '123456');
    await userEvent.click(button);
    await vi.waitFor(() => expect(post).toHaveBeenCalledWith('/api/account/two-factor/disable', { body: { password: 'Parola#2026x', code: '123456' } }));
  });
});
