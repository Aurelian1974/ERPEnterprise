import { useState } from 'react';
import { act, fireEvent, screen, waitFor } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { ApiError } from '../api/problem';
import { unsavedChanges } from '../components/UnsavedChanges';
import { screenLock } from '../components/screenLock';
import { t } from '../i18n';
import { answerLeave, expectClean, expectDirty, noQuestion, showScreen } from '../testing/formHarness';
import { GenerationWizard } from './GenerationWizard';

vi.mock('../api/client', async () => (await import('../testing/formHarness')).clientMock);

afterEach(() => unsavedChanges.clear());

const press = (name: string) => fireEvent.click(screen.getByRole('button', { name }));
const source = { sourceDocumentType: 'Proba.Comanda', isPrimary: true, isRequired: true, measure: 1 };
const reads = {
  '/api/core/document-generation/transactions': [{ id: 4, code: 'GEN', name: 'Din comandă', isDefault: true, mode: 2 }],
  '/api/core/document-generation/transactions/{id}': { id: 4, code: 'GEN', sources: [source] },
  '/api/core/document-generation/sources': [
    { documentId: 7, number: 'CMD-7', documentDate: '2026-12-01', status: 3, partnerId: null, partnerName: 'Client', currencyCode: 'RON' },
  ],
};
const line = {
  documentId: 7,
  lineId: 70,
  label: 'Produs',
  unit: 'BUC',
  total: '10.000000',
  consumed: '0.000000',
  inDraft: '0.000000',
  available: '10.000000',
  maxTakeable: '10.000000',
  overTolerancePct: '0.00',
};
const answers = { '/api/core/document-generation/lines': [line] };

const show = (onGenerate: () => Promise<number>, onGenerated: (id: number) => void = () => undefined) => {
  function Host() {
    const [open, setOpen] = useState(true);
    return open ? (
      <GenerationWizard documentType="Proba.Aviz" onManual={() => undefined} onGenerate={onGenerate} onGenerated={onGenerated} onClose={() => setOpen(false)} />
    ) : (
      <p>închis</p>
    );
  }
  return showScreen(<Host />, { reads, writes: answers });
};
const chooseDocument = async () => {
  await screen.findByRole('radio');
  press(t('wizard.next'));
  fireEvent.click(await screen.findByRole('checkbox', { name: 'CMD-7' }));
};
const chooseLines = async () => {
  await chooseDocument();
  press(t('wizard.next'));
  await screen.findByRole('checkbox', { name: 'Produs' });
};

describe('asistentul de generare (UI-18)', () => {
  it('documentele alese sunt o modificare nesalvată: plecarea întreabă, iar „Rămân” le păstrează', async () => {
    const { router } = show(() => Promise.resolve(1));
    await screen.findByRole('radio');
    await expectClean();
    await chooseDocument();
    await expectDirty();
    act(() => void router.navigate('/alt-ecran'));
    await answerLeave(false);
    expect(screen.getByRole('checkbox', { name: 'CMD-7' })).toBeChecked();
  });

  it('„Închide” nu întreabă și lasă ecranul fără modificări', async () => {
    show(() => Promise.resolve(1));
    await chooseDocument();
    press(t('wizard.close'));
    expect(await screen.findByText('închis')).toBeInTheDocument();
    noQuestion();
    await expectClean();
  });

  it('generarea refuzată păstrează alegerile; cea reușită le încheie înainte să se deschidă documentul', async () => {
    const generate = vi.fn<() => Promise<number>>().mockRejectedValueOnce(new Error('Rest depășit.')).mockResolvedValue(55);
    const seen: unknown[] = [];
    show(generate, (id) => seen.push([id, unsavedChanges.any()]));
    await chooseLines();
    press(t('wizard.generate'));
    expect(await screen.findByText('Rest depășit.')).toBeInTheDocument();
    expect(unsavedChanges.any()).toBe(true);
    expect(seen).toEqual([]);
    press(t('wizard.generate'));
    await waitFor(() => expect(seen).toEqual([[55, false]]));
  });

  it('refuzul cu erori pe câmp spune cauza, nu textul general (UI-11)', async () => {
    const refused = new ApiError(400, { detail: 'Datele trimise nu sunt valide.', errors: { SupplierDocNo: ['Numărul are cel mult 40 de caractere.'] } });
    show(() => Promise.reject(refused));
    await chooseLines();
    press(t('wizard.generate'));
    expect(await screen.findByText('Numărul are cel mult 40 de caractere.')).toBeInTheDocument();
    expect(screen.queryByText('Datele trimise nu sunt valide.')).toBeNull();
  });

  it('cât se generează, ecranul e blocat și a doua apăsare nu trimite încă o dată', async () => {
    let answer: (id: number) => void = () => undefined;
    const generate = vi.fn(() => new Promise<number>((resolve) => (answer = resolve)));
    show(generate);
    await chooseLines();
    press(t('wizard.generate'));
    press(t('wizard.generate'));
    await waitFor(() => expect(generate).toHaveBeenCalledOnce());
    expect(screenLock.isLocked()).toBe(true);
    await act(async () => {
      answer(1);
      await Promise.resolve();
    });
    await waitFor(() => expect(screenLock.isLocked()).toBe(false));
  });
});
