import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { MemoryRouter } from 'react-router';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { NotifierProvider } from '../components/Notifier';
import { standardOf } from './integrationsApi';
import { XmlValidationPage } from './XmlValidationPage';

const post = vi.fn();
const saveBlob = vi.fn();

vi.mock('@syncfusion/ej2-react-notifications', () => ({ ToastComponent: () => null }));

vi.mock('../api/client', () => ({
  api: { POST: (path: string, init: unknown) => post(path, init) as unknown },
}));

vi.mock('../api/download', () => ({
  downloadFile: vi.fn(),
  saveBlob: (blob: Blob, name: string) => saveBlob(blob, name) as unknown,
}));

const ok = <T,>(data: T) => ({ data, response: new Response(null, { status: 200 }) });

const creditNote =
  '<?xml version="1.0"?><CreditNote xmlns="urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2"><cbc:CreditNoteTypeCode>381</cbc:CreditNoteTypeCode></CreditNote>';

function renderPage() {
  render(
    <MemoryRouter>
      <QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>
        <NotifierProvider>
          <XmlValidationPage />
        </NotifierProvider>
      </QueryClientProvider>
    </MemoryRouter>,
  );
}

async function upload(content: string, name = 'nota.xml') {
  await userEvent.upload(screen.getByLabelText('Fișier XML'), new File([content], name, { type: 'text/xml' }));
  await waitFor(() => expect(screen.getByRole('button', { name: 'Validează la ANAF' })).toBeEnabled());
}

beforeEach(() => {
  post.mockReset();
  saveBlob.mockReset();
});

describe('XmlValidationPage (i4-01)', () => {
  it('picks FCN for a UBL 381 credit note and shows the ANAF messages', async () => {
    post.mockResolvedValue(ok({ isValid: false, messages: ['E: [BR-CO-15] total incorect'] }));
    renderPage();
    expect(screen.getByRole('button', { name: 'Validează la ANAF' })).toBeDisabled();
    await upload(creditNote);
    expect(screen.getByLabelText('Validator')).toHaveValue('2');

    await userEvent.click(screen.getByRole('button', { name: 'Validează la ANAF' }));
    expect(await screen.findByText('E: [BR-CO-15] total incorect')).toBeTruthy();
    expect(screen.getByText('XML cu erori')).toBeTruthy();
    expect(post).toHaveBeenCalledWith('/api/integrations/anaf/xml/validate', { body: { standard: 2, xml: creditNote } });
  });

  it('downloads the pdf without validation under the file name', async () => {
    const pdf = new Blob(['%PDF-']);
    post.mockResolvedValue(ok(pdf));
    renderPage();
    await upload('<Invoice xmlns="urn:oasis:names:specification:ubl:schema:xsd:Invoice-2"/>', 'FA-1.xml');
    expect(screen.getByLabelText('Validator')).toHaveValue('1');
    await userEvent.click(screen.getByRole('button', { name: 'PDF fără validare' }));
    await waitFor(() => expect(saveBlob).toHaveBeenCalledWith(pdf, 'FA-1-nevalidat.pdf'));
    expect(post).toHaveBeenCalledWith(
      '/api/integrations/anaf/xml/pdf',
      expect.objectContaining({ body: expect.objectContaining({ standard: 1, validate: false }) as unknown }),
    );
  });

  it('detects the standard from the root element', () => {
    expect(standardOf(creditNote)).toBe(2);
    expect(standardOf('<ubl:CreditNote xmlns:ubl="x">')).toBe(2);
    expect(standardOf('<Invoice/>')).toBe(1);
  });
});
