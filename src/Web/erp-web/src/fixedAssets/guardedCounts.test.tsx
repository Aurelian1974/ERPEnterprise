import { act, fireEvent, screen, waitFor, within } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { ApiError } from '../api/problem';
import { unsavedChanges } from '../components/UnsavedChanges';
import { t } from '../i18n';
import { answerLeave, changeReads, expectClean, expectDirty, expectSaveCycle, noQuestion, refusedRow, showScreen, writes } from '../testing/formHarness';
import { AssetCountScanPage } from './AssetCountScanPage';
import { AssetCountsPage } from './AssetCountsPage';
import type { AssetCount } from './countApi';
import type { Difference } from './differencesApi';
import { readQueue, scanApi, type ScanLine, type ScanList, type ScanScope } from './scanApi';

// Inventarierile din Mijloace fixe nu pierd fără întrebare ce s-a scris în ele (UI-18, R236): ciorna, diferențele și scanarea.

vi.mock('../api/client', async () => (await import('../testing/formHarness')).clientMock);
vi.mock('../components/Notifier', async () => (await import('../testing/formHarness')).notifierMock);
vi.mock('../components/DateInput', async () => (await import('../testing/formHarness')).dateInputMock);
vi.mock('../components/BarcodeCamera', () => ({ BarcodeCamera: () => null }));

afterEach(() => {
  unsavedChanges.clear();
  vi.restoreAllMocks();
});

const type = (element: HTMLElement, value: string) => fireEvent.change(element, { target: { value } });
const button = (name: string | RegExp) => screen.getByRole('button', { name });
const press = (name: string | RegExp) => {
  fireEvent.click(button(name));
};
const calls = () => writes.map((w) => w.call);

const lookups = {
  transactions: [{ id: 3, code: 'INV-ANU', name: 'Inventariere anuală', documentType: 'FixedAssets.AssetCount' }],
  locations: [{ id: 10, code: 'DEP', name: 'Depozit' }],
  employees: [{ id: 7, name: 'Ion Pop', employeeNo: '7' }],
};
const count = (id: number, status: number): AssetCount => ({
  id,
  number: `INV-${String(id)}`,
  transactionTypeId: 3,
  transactionCode: 'INV-ANU',
  countDate: '2026-12-17',
  dueDate: null,
  includeAssets: true,
  includeInUse: true,
  includeThirdParty: true,
  decisionReference: null,
  status,
  notes: null,
  startedAt: null,
  lines: 2,
  checked: 0,
  bookValue: '100.00',
  changedLines: 0,
  locations: [],
  groups: [],
  committees: [{ committeeNo: 1, name: 'Centrala', isCentral: true, members: [{ employeeId: 7, employeeName: 'Ion Pop', isChair: true }], locations: [] }],
  progress: [],
  rowVersion: 'A',
});
const difference = (line: number, patch: Partial<Difference> = {}): Difference => ({
  assetCountLineId: line,
  assetCountScanId: null,
  differenceKind: 1,
  lineKind: 1,
  assetId: line,
  inUseRecordId: null,
  thirdPartyAssetId: null,
  labelCode: `MF ${String(line)}`,
  name: 'Stivuitor',
  expectedLocationId: 10,
  expectedLocationName: 'Depozit',
  foundLocationId: null,
  foundLocationName: null,
  expectedEmployeeId: null,
  expectedEmployeeName: null,
  expectedQuantity: '1',
  foundQuantity: null,
  quantity: '-1',
  bookValue: '50.00',
  condition: null,
  resolutionId: null,
  resolutionKind: null,
  chargeEmployeeId: null,
  chargeEmployeeName: null,
  chargeAmount: null,
  fairValue: null,
  assetGroupId: null,
  reason: null,
  documentType: null,
  documentId: null,
  documentNumber: null,
  documentValidated: null,
  ...patch,
});

/** Lista cu două inventare, deschisă pe cel din adresă. */
const showCounts = async (status: number, at = '/?id=1', answers: Readonly<Record<string, unknown>> = {}) => {
  const view = showScreen(<AssetCountsPage />, {
    reads: {
      '/api/core/me': { companyId: 0, permissions: ['FixedAssets.Count.ForceUnfinished'], modules: [], companies: [] },
      '/api/fixed-assets/document-lookups': lookups,
      '/api/fixed-assets/asset-counts': [count(1, status), count(2, status)],
      '/api/fixed-assets/asset-counts/{id}': (init: { params: { path: { id: number } } }) => count(init.params.path.id, status),
      '/api/fixed-assets/asset-counts/{id}/differences': [difference(1), difference(2, { lineKind: 2, resolutionKind: 2, reason: 'Pierdut' })],
    },
    at,
    writes: answers,
  });
  await screen.findByRole('link', { name: 'INV-1' });
  return view;
};

describe('ciorna inventarierii', () => {
  const decision = () => screen.getByLabelText(t('fa.inv.decision'));
  const openNew = async () => {
    const view = await showCounts(1, '/');
    await waitFor(() => expect(view.client.isFetching()).toBe(0));
    press(t('fa.inv.new'));
    return view;
  };

  it('listele de alegere necitite se văd, cu reîncercare, iar formularul nou le așteaptă', async () => {
    const { client } = await showCounts(1, '/');
    changeReads({
      '/api/fixed-assets/document-lookups': () => {
        throw new Error('Fără rețea');
      },
    });
    await act(() => client.resetQueries());
    expect(await screen.findByRole('alert')).toHaveTextContent('Fără rețea');
    expect(screen.getByRole('button', { name: t('fa.inv.new') })).toBeDisabled();
    changeReads({ '/api/fixed-assets/document-lookups': lookups });
    press(t('app.retry'));
    await waitFor(() => expect(screen.getByRole('button', { name: t('fa.inv.new') })).toBeEnabled());
  });

  it('formularul nou ține minte ce s-a ales până la salvarea reușită', async () => {
    await openNew();
    await screen.findByRole('option', { name: 'Ion Pop (7)' });
    await expectClean();
    type(screen.getByLabelText(t('fa.inv.addMember')), '7');
    await expectSaveCycle(() => press(t('common.save')));
    expect(await screen.findByRole('heading', { name: /^INV-900/ })).toBeInTheDocument();
    noQuestion();
  });

  it('un formular nou sau alt inventar întreabă; „Renunț” le deschide', async () => {
    await openNew();
    type(decision(), 'D-12');
    await expectDirty();
    press(t('fa.inv.new'));
    await answerLeave(false);
    expect(decision()).toHaveValue('D-12');
    fireEvent.click(screen.getByRole('link', { name: 'INV-2' }));
    await answerLeave(false);
    expect(decision()).toHaveValue('D-12');
    press(t('fa.inv.new'));
    await answerLeave(true);
    await waitFor(() => expect(decision()).toHaveValue(''));
    await expectClean();
    type(decision(), 'D-13');
    fireEvent.click(screen.getByRole('link', { name: 'INV-2' }));
    await answerLeave(true);
    expect(await screen.findByRole('heading', { name: /^INV-2/ })).toBeInTheDocument();
    expect(screen.queryByLabelText(t('fa.inv.decision'))).toBeNull();
    await expectClean();
  });

  it('modificarea ciornei pornește curată, iar „Anulează” nu întreabă', async () => {
    await showCounts(1);
    fireEvent.click(await screen.findByRole('button', { name: t('common.edit') }));
    await expectClean();
    type(decision(), 'D-12');
    await expectSaveCycle(() => press(t('common.save')));
    await screen.findByRole('heading', { name: /^INV-900/ });
    fireEvent.click(await screen.findByRole('button', { name: t('common.edit') }));
    type(decision(), 'D-14');
    await expectDirty();
    press(t('common.cancel'));
    await expectClean();
    noQuestion();
  });
});

describe('diferențele inventarului', () => {
  const resolution = (row: number) => screen.getAllByLabelText(t('fa.diff.resolution'))[row] as HTMLElement;
  const open = async (answers: Readonly<Record<string, unknown>> = {}) => {
    const view = await showCounts(2, '/?id=1', answers);
    await screen.findByRole('region', { name: t('fa.diff.title') });
    await waitFor(() => expect(screen.getAllByLabelText(t('fa.diff.resolution'))).toHaveLength(2));
    await expectClean();
    return view;
  };

  it('rezolvarea aleasă se încheie numai cu salvarea reușită', async () => {
    await open();
    type(resolution(0), '2');
    await expectDirty();
    type(resolution(0), '');
    await expectClean();
    type(resolution(0), '2');
    await expectSaveCycle(() => press(t('fa.diff.save')));
  });

  it('se trimit numai rezolvările schimbate, iar tabelul n-are numere: refuzul numește bunul (R260)', async () => {
    await open({ '/api/fixed-assets/asset-counts/{id}/resolutions': refusedRow({ 'resolutions[0].reason': 'Rândul 1: Motivul: de completat.' }) });
    type(resolution(0), '2');
    press(t('fa.diff.save'));
    expect(await screen.findByText(/MF 1 Stivuitor: Motivul: de completat\./)).toBeInTheDocument();
  });

  it('filtrul și reîncărcarea păstrează rezolvarea; alt inventar întreabă', async () => {
    const { client } = await open();
    type(resolution(0), '2');
    await expectDirty();
    press(t('fa.diff.filter.inUse'));
    expect(unsavedChanges.any()).toBe(true);
    press(t('fa.diff.filter.all'));
    changeReads({ '/api/fixed-assets/asset-counts/{id}/differences': [difference(1), difference(2, { lineKind: 2 })] });
    await act(() => client.invalidateQueries());
    expect(resolution(0)).toHaveValue('2');
    fireEvent.click(screen.getByRole('link', { name: 'INV-2' }));
    await answerLeave(false);
    expect(resolution(0)).toHaveValue('2');
    fireEvent.click(screen.getByRole('link', { name: 'INV-2' }));
    await answerLeave(true);
    expect(await screen.findByRole('heading', { name: /^INV-2/ })).toBeInTheDocument();
    await waitFor(() => expect(resolution(0)).toHaveValue(''));
    await expectClean();
  });

  it('o rezolvare salvată și golită oprește salvarea cu un mesaj; pe un rând nerezolvat nu e o modificare', async () => {
    const { client } = await open();
    changeReads({ '/api/fixed-assets/asset-counts/{id}/differences': [difference(1, { resolutionKind: 2 }), difference(2)] });
    await act(() => client.invalidateQueries());
    type(resolution(1), '2');
    await expectDirty();
    type(resolution(1), '');
    await expectClean();
    type(resolution(0), '');
    await expectDirty();
    type(resolution(1), '2');
    expect(screen.getByText(t('fa.diff.problem.cleared'))).toBeInTheDocument();
    expect(screen.getByRole('button', { name: t('fa.diff.save') })).toBeDisabled();
  });

  it('validarea cu locații neîncheiate așteaptă salvarea rezolvărilor', async () => {
    const refused = () => {
      throw new ApiError(409, { detail: 'Locații neîncheiate.', code: 'FA_COUNT_LOCATIONS_UNFINISHED' });
    };
    await open({ '/api/fixed-assets/asset-counts/{id}/validate': refused });
    press(t('fa.diff.validate'));
    type(await screen.findByLabelText(t('fa.diff.unfinishedReason')), 'Depozit închis');
    const validate = screen.getByRole('button', { name: t('fa.diff.validateUnfinished') });
    expect(validate).toBeEnabled();
    type(resolution(0), '2');
    await expectDirty();
    expect(validate).toBeDisabled();
    expect(calls()).toEqual(['POST /api/fixed-assets/asset-counts/{id}/validate']);
  });

  it('anularea inventarului întreabă de rezolvările nesalvate', async () => {
    await open();
    type(resolution(0), '2');
    await expectDirty();
    press(t('fa.inv.cancel'));
    await answerLeave(false);
    expect(writes).toEqual([]);
    expect(resolution(0)).toHaveValue('2');
    press(t('fa.inv.cancel'));
    await answerLeave(true);
    await waitFor(() => expect(calls()).toEqual(['POST /api/fixed-assets/asset-counts/{id}/cancel']));
  });

  it('fără modificări, anularea pleacă direct', async () => {
    await open();
    press(t('fa.inv.cancel'));
    noQuestion();
    await waitFor(() => expect(calls()).toEqual(['POST /api/fixed-assets/asset-counts/{id}/cancel']));
  });
});

describe('scanarea pe telefon', () => {
  const line = (id: number, labelCode: string): ScanLine => ({
    id,
    lineKind: 2,
    labelCode,
    name: 'Scaun',
    expectedLocationId: 10,
    expectedLocationName: 'Depozit',
    expectedQuantity: '8',
    checkMode: 1,
    isConserved: false,
    foundQuantity: null,
    foundLocationId: null,
    condition: null,
    scannedAt: null,
    serialNumber: null,
    labelRenewal: false,
  });
  const place = (id: number, code: string, name: string): ScanScope => ({
    assetCountId: 5,
    number: 'INV-5',
    countDate: '2026-12-17',
    locationId: id,
    locationCode: code,
    locationName: name,
    committeeNo: 1,
    committeeName: 'Centrala',
    expected: 2,
    found: 0,
    finishedAt: null,
  });
  const list = { header: { assetCountId: 5, locationId: 10 }, lines: [line(1, 'OB 1'), line(2, 'OB 2')], extras: [] } as unknown as ScanList;
  const quantity = () => screen.getByLabelText(t('fa.scan.countedQty'));
  const finishCall = 'POST /api/fixed-assets/asset-counts/{id}/locations/{locationId}/finish';

  beforeEach(() => {
    localStorage.clear();
    // Fără trimiterea scanărilor: coada rămâne pe telefon, ca fără rețea.
    vi.spyOn(scanApi, 'send').mockRejectedValue(new TypeError('Failed to fetch'));
    vi.spyOn(window, 'confirm').mockReturnValue(true);
  });

  const openPlace = async () => {
    showScreen(<AssetCountScanPage />, {
      reads: {
        '/api/fixed-assets/asset-counts/scan-scope': [place(10, 'DEP', 'Depozit'), place(11, 'HALA', 'Hala')],
        '/api/fixed-assets/asset-counts/{id}/scan-list': list,
      },
      writes: {
        '/api/fixed-assets/asset-counts/{id}/locations/{locationId}/finish': { found: 0, expected: 2, missing: 2, finishedAt: '2026-12-18T10:00:00Z' },
      },
    });
    fireEvent.click(await screen.findByRole('button', { name: 'DEP · Depozit' }));
    fireEvent.click(await screen.findByRole('button', { name: /OB 1/ }));
    await expectClean();
  };

  it('codul scanat nu e păzit, cantitatea scrisă de mână da, până intră în coadă', async () => {
    await openPlace();
    type(screen.getByLabelText(t('fa.scan.code')), 'OB 2');
    await expectClean();
    type(quantity(), '7');
    await expectDirty();
    press(t('fa.scan.setQty'));
    await expectClean();
    expect(readQueue().map((q) => [q.code, q.quantity])).toEqual([['OB 1', 7]]);
  });

  it('cantitatea rămâne la închiderea rândului, la căutare și la „Rămân” pe locație', async () => {
    await openPlace();
    type(quantity(), '7');
    press(/OB 2/);
    type(screen.getByLabelText(t('fa.scan.search')), 'OB 2');
    expect(unsavedChanges.any()).toBe(true);
    type(screen.getByLabelText(t('fa.scan.search')), '');
    press(/OB 1/);
    expect(quantity()).toHaveValue('7');
    press(t('fa.scan.otherPlace'));
    await answerLeave(false);
    expect(quantity()).toHaveValue('7');
    press(t('fa.scan.otherPlace'));
    await answerLeave(true);
    expect(await screen.findByRole('button', { name: 'HALA · Hala' })).toBeInTheDocument();
    await expectClean();
  });

  it('„Încheie locația” întreabă de cantitatea nesalvată', async () => {
    await openPlace();
    type(quantity(), '7');
    press(t('fa.scan.finish'));
    await answerLeave(false);
    expect(writes).toEqual([]);
    expect(quantity()).toHaveValue('7');
    press(t('fa.scan.finish'));
    await answerLeave(true);
    await waitFor(() => expect(calls()).toEqual([finishCall]));
    await waitFor(() => expect(quantity()).toHaveValue(''));
    await expectClean();
  });

  it('poza făcută înaintea descrierii nu se pierde fără întrebare', async () => {
    await openPlace();
    press(t('fa.scan.addUnlabeled'));
    const form = within(screen.getByRole('heading', { name: t('fa.scan.addUnlabeled') }).closest('section') as HTMLElement);
    fireEvent.change(form.getByLabelText(t('fa.scan.photo')), { target: { files: [new File(['x'], 'dulap.jpg', { type: 'image/jpeg' })] } });
    await expectDirty();
    press(t('fa.scan.otherPlace'));
    await answerLeave(false);
    expect(screen.getByText('dulap.jpg')).toBeInTheDocument();
  });

  it('bunul fără etichetă ține minte descrierea până la salvare', async () => {
    await openPlace();
    press(t('fa.scan.addUnlabeled'));
    await expectClean();
    type(screen.getByLabelText(t('fa.scan.description')), 'Dulap');
    await expectDirty();
    press(t('fa.scan.otherPlace'));
    await answerLeave(false);
    expect(screen.getByLabelText(t('fa.scan.description'))).toHaveValue('Dulap');
    press(t('common.save'));
    await expectClean();
    expect(readQueue().map((q) => q.description)).toEqual(['Dulap']);
    press(t('fa.scan.addUnlabeled'));
    const form = screen.getByRole('heading', { name: t('fa.scan.addUnlabeled') }).closest('section') as HTMLElement;
    fireEvent.click(within(form).getByRole('button', { name: t('fa.scan.condition.3') }));
    await expectDirty();
    press(t('common.cancel'));
    await expectClean();
    noQuestion();
  });
});
