import { fireEvent, screen, waitFor, within } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { unsavedChanges } from '../components/UnsavedChanges';
import { t } from '../i18n';
import {
  answerLeave,
  changeReads,
  expectClean,
  expectDirty,
  expectSaveCycle,
  noQuestion,
  refusedRow,
  rereadAll,
  showScreen,
  writes,
} from '../testing/formHarness';
import type { Handover, HandoverItem } from './handoverApi';
import { HandoversPage } from './HandoversPage';

// Predările la plecare nu pierd fără întrebare ce s-a scris în ele (UI-18, R236): deschiderea, pozițiile și temeiul reținerii.

vi.mock('../api/client', async () => (await import('../testing/formHarness')).clientMock);
vi.mock('../components/Notifier', async () => (await import('../testing/formHarness')).notifierMock);
vi.mock('../components/DateInput', async () => (await import('../testing/formHarness')).dateInputMock);

afterEach(() => unsavedChanges.clear());

const type = (element: HTMLElement, value: string) => fireEvent.change(element, { target: { value } });
const press = (name: string | RegExp) => {
  fireEvent.click(screen.getByRole('button', { name }));
};
const field = (label: string) => screen.getByLabelText(label);
const calls = () => writes.map((w) => w.call);
/** Rândul din tabel care are textul dat. */
const row = (text: string | RegExp) => within(screen.getByRole('row', { name: text }));
const lookups = {
  '/api/fixed-assets/document-lookups': {
    transactions: [{ id: 3, code: 'BMF-MAN', name: 'Bon de mișcare', documentType: 'FixedAssets.AssetTransfer' }],
    locations: [{ id: 10, code: 'DEP', name: 'Depozit', isInUseStorage: true }],
    employees: [
      { id: 7, name: 'Ion Pop', employeeNo: '7' },
      { id: 8, name: 'Ana Dan', employeeNo: '8' },
    ],
  },
};

describe('predările la plecare', () => {
  const item = (id: number, kind: string, resolution: number | null = null): HandoverItem => ({
    id,
    kind,
    assetId: id,
    inUseRecordId: null,
    code: `${kind} ${String(id)}`,
    name: 'Laptop',
    locationName: null,
    quantity: '1',
    value: '100.00',
    resolution,
    resolutionDocumentType: null,
    resolutionDocumentId: null,
    documentNumber: null,
    documentTransactionCode: null,
    documentStatus: null,
  });
  const handover = (id: number, items = [item(1, 'MF'), item(2, 'BT')]): Handover => ({
    id,
    number: `PLP-${String(id)}`,
    employeeId: 7,
    employeeName: 'Ion Pop',
    openedOn: '2026-12-01',
    leaveDate: '2026-12-31',
    successorEmployeeId: 8,
    successorName: 'Ana Dan',
    status: 1,
    chargeTotal: null,
    notes: null,
    items,
    rowVersion: 'A',
  });
  const one = '/api/fixed-assets/handovers/{id}';
  const open = async (at = '/?id=1', answers: Readonly<Record<string, unknown>> = {}) => {
    const view = showScreen(<HandoversPage />, {
      reads: {
        ...lookups,
        '/api/fixed-assets/handovers': [handover(1), handover(2)].map((h) => ({ ...h, items: 2, resolved: 0 })),
        [one]: (init: { params: { path: { id: number } } }) => handover(init.params.path.id),
      },
      at,
      writes: answers,
    });
    await screen.findByRole('link', { name: 'PLP-1' });
    if (at !== '/') {
      await screen.findByRole('heading', { name: 'PLP-1 · Ion Pop' });
      await waitFor(() => expect(view.client.isFetching()).toBe(0));
    }
    await expectClean();
    return view;
  };
  const resolution = (code: string) => row(new RegExp(code)).getByLabelText(t('fa.plp.resolution'));

  it('deschiderea ține minte persoana până la salvarea reușită', async () => {
    await open('/');
    press(t('fa.plp.new'));
    await screen.findAllByRole('option', { name: 'Ion Pop (7)' });
    await expectClean();
    type(field(t('fa.plp.person')), '7');
    await expectSaveCycle(() => press(t('fa.plp.open')));
    expect(await screen.findByRole('heading', { name: 'PLP-900 · Ion Pop' })).toBeInTheDocument();
    noQuestion();
  });

  it('altă predare sau filtrul „Numai deschise” întreabă de deschiderea începută', async () => {
    await open('/');
    press(t('fa.plp.new'));
    type(field(t('fa.asset.notes')), 'Demisie');
    await expectDirty();
    fireEvent.click(screen.getByRole('link', { name: 'PLP-1' }));
    await answerLeave(false);
    press(t('fa.plp.openOnly'));
    await answerLeave(false);
    expect(field(t('fa.asset.notes'))).toHaveValue('Demisie');
    fireEvent.click(screen.getByRole('link', { name: 'PLP-1' }));
    await answerLeave(true);
    expect(await screen.findByRole('heading', { name: 'PLP-1 · Ion Pop' })).toBeInTheDocument();
    expect(screen.queryByLabelText(t('fa.asset.notes'))).toBeNull();
    await expectClean();
  });

  it('rezolvarea bunului terț se încheie numai cu notarea reușită', async () => {
    await open();
    type(resolution('BT 2'), '1');
    await expectSaveCycle(() => press(t('fa.plp.setResolution')));
  });

  it('poziția rezolvată altfel de un coleg: alegerea pleacă cu versiunea de dinainte, deci serverul o refuză', async () => {
    const { client } = await open();
    type(resolution('BT 2'), '1');
    changeReads({ [one]: { ...handover(1, [item(1, 'MF', 1), item(2, 'BT')]), rowVersion: 'B' } });
    await rereadAll(client);
    changeReads({ [one]: { ...handover(1, [item(1, 'MF', 1), item(2, 'BT', 2)]), rowVersion: 'C' } });
    await rereadAll(client);
    expect(resolution('BT 2')).toHaveValue('1');
    press(t('fa.plp.setResolution'));
    await waitFor(() => expect(writes).toHaveLength(1));
    expect(writes[0]?.body).toMatchObject({ resolution: 1, rowVersion: 'B' });
  });

  it('documentul generat încheie rezolvarea și locația alese pe rând', async () => {
    await open();
    type(resolution('MF 1'), '2');
    type(row(/MF 1/).getByLabelText(t('fa.inuse.location')), '10');
    await expectSaveCycle(() => press(t('fa.plp.generate')));
    await waitFor(() => expect(calls().at(-1)).toBe('POST /api/fixed-assets/handovers/{id}/resolve'));
  });

  it('documentul generat are o singură linie, pe care ecranul nu o numără: refuzul nu are poziție (R260)', async () => {
    await open('/?id=1', { '/api/fixed-assets/transfers': refusedRow({ 'lines[0].locationId': 'Linia 1: Locația: de completat.' }) });
    type(resolution('MF 1'), '2');
    type(row(/MF 1/).getByLabelText(t('fa.inuse.location')), '10');
    press(t('fa.plp.generate'));
    const refusal = await screen.findByText(/Locația: de completat\./);
    expect(refusal).not.toHaveTextContent('Linia 1');
  });

  it('rezolvarea unei poziții nu pierde alegerea de pe alta; altă predare întreabă', async () => {
    await open();
    type(resolution('MF 1'), '4');
    type(resolution('BT 2'), '1');
    changeReads({ [one]: { ...handover(1, [item(1, 'MF'), item(2, 'BT', 1)]), rowVersion: 'B' } });
    press(t('fa.plp.setResolution'));
    await waitFor(() => expect(screen.getByText(t('fa.plp.thirdPartyOnClose'))).toBeInTheDocument());
    await waitFor(() => expect(resolution('MF 1')).toHaveValue('4'));
    expect(unsavedChanges.any()).toBe(true);
    fireEvent.click(screen.getByRole('link', { name: 'PLP-2' }));
    await answerLeave(false);
    expect(resolution('MF 1')).toHaveValue('4');
  });

  it.each([
    ['fa.plp.close', 'close'],
    ['fa.plp.cancel', 'cancel'],
  ] as const)('%s întreabă de pozițiile nesalvate', async (label, action) => {
    await open();
    type(resolution('MF 1'), '4');
    await expectDirty();
    press(t(label));
    await answerLeave(false);
    expect(writes).toEqual([]);
    expect(resolution('MF 1')).toHaveValue('4');
    press(t(label));
    await answerLeave(true);
    await waitFor(() => expect(calls()).toEqual([`POST /api/fixed-assets/handovers/{id}/${action}`]));
  });

  it('temeiul reținerii pleacă odată cu închiderea, fără întrebare; altă predare întreabă', async () => {
    await open();
    type(field(t('fa.plp.basis')), '1');
    await expectDirty();
    fireEvent.click(screen.getByRole('link', { name: 'PLP-2' }));
    await answerLeave(false);
    expect(field(t('fa.plp.basis'))).toHaveValue('1');
    await expectSaveCycle(() => {
      press(t('fa.plp.close'));
      noQuestion();
    });
    expect(writes.at(-1)?.body).toMatchObject({ withholdingBasis: 1 });
  });
});
