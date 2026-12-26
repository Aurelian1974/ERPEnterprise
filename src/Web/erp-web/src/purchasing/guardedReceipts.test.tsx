import { act, fireEvent, screen, waitFor } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { unsavedChanges } from '../components/UnsavedChanges';
import { t } from '../i18n';
import { answerLeave, expectClean, expectDirty, expectSaveCycle, noQuestion, showScreen, writes } from '../testing/formHarness';
import { PurchaseReceiptsPage } from './ReceiptsPage';

// Avizul nou prin asistentul de generare: câmpurile adăugate de pagină nu se pierd fără întrebare (UI-18, R236).

vi.mock('../api/client', async () => (await import('../testing/formHarness')).clientMock);
vi.mock('../components/Notifier', async () => (await import('../testing/formHarness')).notifierMock);
vi.mock('../components/DateInput', async () => (await import('../testing/formHarness')).dateInputMock);

afterEach(() => unsavedChanges.clear());

const type = (element: HTMLElement, value: string) => fireEvent.change(element, { target: { value } });
const press = (name: string) => {
  fireEvent.click(screen.getByRole('button', { name }));
};
const source = { sourceDocumentType: 'Purchasing.PurchaseOrder', isPrimary: true, isRequired: true, measure: 1 };
const qty = { total: '10.000000', consumed: '0.000000', inDraft: '0.000000', available: '10.000000', maxTakeable: '10.000000', overTolerancePct: '0.00' };

const open = async () => {
  const permissions = ['Purch.DeliveryNote.Manage', 'Purch.Receipt.Edit'];
  const view = showScreen(<PurchaseReceiptsPage />, {
    permissions,
    reads: {
      '/api/core/me': { companyId: 0, permissions, modules: [], companies: [] },
      '/api/purchasing/receipts/today': { working: [], workingTotal: 0, countingTotal: 0, validatedCount: 0, validatedTotals: [], recent: [] },
      '/api/inventory/warehouses': { warehouses: [{ id: 3, code: 'DEP', name: 'Depozit', isActive: true }] },
      '/api/core/document-generation/transactions': [{ id: 4, code: 'AVF', name: 'Aviz din comandă', isDefault: true, mode: 2 }],
      '/api/core/document-generation/transactions/{id}': { id: 4, code: 'AVF', sources: [source] },
      '/api/core/document-generation/sources': [{ documentId: 7, number: 'CMD-7', documentDate: '2026-12-01', status: 3, partnerId: null }],
    },
    writes: { '/api/core/document-generation/lines': [{ documentId: 7, lineId: 70, label: 'Produs', unit: 'BUC', ...qty }] },
  });
  fireEvent.click((await screen.findAllByRole('button', { name: t('purch.receipt.today.newNote') }))[0] as HTMLElement);
  await screen.findByRole('radio');
  await expectClean();
  return view;
};
const docNo = () => screen.getByLabelText(t('purch.receipt.wizard.docNo'));

describe('avizul nou', () => {
  it('numărul scris întreabă la plecare; „Închide” nu întreabă', async () => {
    const { router } = await open();
    type(docNo(), 'AV-1');
    await expectDirty();
    act(() => void router.navigate('/alt-ecran'));
    await answerLeave(false);
    expect(docNo()).toHaveValue('AV-1');
    press(t('wizard.close'));
    await expectClean();
    noQuestion();
  });

  it('„NIR nou” peste avizul început întreabă și pornește de la capăt', async () => {
    await open();
    expect(docNo()).toHaveAttribute('maxlength', '40');
    press(t('wizard.next'));
    fireEvent.click(await screen.findByRole('checkbox', { name: 'CMD-7' }));
    const newReceipt = () => fireEvent.click(screen.getAllByRole('button', { name: t('purch.receipt.today.newReceipt') })[0] as HTMLElement);
    newReceipt();
    await answerLeave(false);
    expect(screen.getByRole('checkbox', { name: 'CMD-7' })).toBeChecked();
    newReceipt();
    await answerLeave(true);
    // Asistentul de NIR e la primul pas, fără documentele avizului.
    expect(await screen.findByRole('radio')).toBeInTheDocument();
    expect(screen.queryByLabelText(t('purch.receipt.wizard.docNo'))).toBeNull();
    await expectClean();
  });

  it('generarea eșuată păstrează ce s-a scris, cea reușită deschide avizul fără întrebare', async () => {
    const { router } = await open();
    press(t('wizard.next'));
    fireEvent.click(await screen.findByRole('checkbox', { name: 'CMD-7' }));
    press(t('wizard.next'));
    await screen.findByRole('checkbox', { name: 'Produs' });
    const read = writes.length;
    press(t('wizard.generate'));
    expect(await screen.findByText(t('purch.receipt.wizard.docRequired'))).toBeInTheDocument();
    expect(writes).toHaveLength(read);
    type(docNo(), 'AV-1');
    type(screen.getByLabelText(t('inv.col.warehouse')), '3');
    await expectSaveCycle(() => press(t('wizard.generate')));
    await waitFor(() => expect(router.state.location.pathname).toBe('/achizitii/receptii/avize/900'));
    noQuestion();
    expect(writes.at(-1)?.body).toMatchObject({ supplierDocNo: 'AV-1', warehouseId: 3 });
  });
});
