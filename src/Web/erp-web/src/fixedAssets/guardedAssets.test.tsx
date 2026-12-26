import { act, fireEvent, screen, waitFor, within } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { screenLock } from '../components/screenLock';
import { unsavedChanges } from '../components/UnsavedChanges';
import { t, type TextKey } from '../i18n';
import { answerLeave, changeReads, expectClean, expectDirty, expectSaveCycle, noQuestion, rereadAll, showScreen, writes } from '../testing/formHarness';
import { AssetsPage } from './AssetsPage';
import type { AssetDetail } from './registerApi';

// Fișa mijlocului fix nu pierde fără întrebare ce s-a scris în ea: trei formulare cu aceeași versiune și subvențiile (UI-18, R236).

vi.mock('../api/client', async () => (await import('../testing/formHarness')).clientMock);
vi.mock('../components/Notifier', async () => (await import('../testing/formHarness')).notifierMock);
vi.mock('../components/DateInput', async () => (await import('../testing/formHarness')).dateInputMock);

afterEach(() => unsavedChanges.clear());

const property = { id: 31, code: 'PUTERE', name: 'Putere', dataType: 1, section: 'Motor', sortOrder: 1, isRequired: false };
const assetOf = (id: number, patch: Partial<AssetDetail> = {}): AssetDetail => ({
  id,
  inventoryNumber: `MF-${String(id)}`,
  previousInventoryNumber: null,
  name: `Bun ${String(id)}`,
  itemId: null,
  itemCode: null,
  itemName: null,
  assetGroupId: 1,
  assetGroupCode: 'CLD',
  assetGroupName: 'Clădiri',
  serialRequired: false,
  classificationId: null,
  classificationCode: null,
  classificationName: null,
  minLifeYears: null,
  maxLifeYears: null,
  acquisitionModeCode: 'PURCHASE',
  acquisitionModeName: 'Achiziție',
  status: 2,
  intakeDate: '2026-01-10',
  commissioningDate: '2026-01-12',
  disposalDate: null,
  parentAssetId: null,
  parentInventoryNumber: null,
  componentNo: null,
  serialNumber: null,
  manufactureYear: null,
  supplierPartnerId: null,
  supplierName: null,
  warrantyUntil: null,
  belowThreshold: false,
  isLeased: false,
  notes: null,
  source: null,
  placement: null,
  placements: [],
  books: [],
  components: [],
  history: [],
  commissionings: [],
  valuesVisible: false,
  rowVersion: 'A',
  technicalData: { definitions: [property], options: [], users: [], values: [] },
  propertyVatClass: null,
  propertyVatOption: false,
  isProperty: true,
  ...patch,
});
const listItem = (id: number) => ({ id, inventoryNumber: `MF-${String(id)}`, name: `Bun ${String(id)}`, serialNumber: null, assetGroupCode: 'CLD', status: 2 });
const page = { items: [listItem(1), listItem(2)], total: 2, withoutCommissioning: 0, belowThreshold: 0, warrantyExpiring: 0, valuesVisible: false };
const subsidy = { id: 70, subsidyAccount: '4751', amount: '500.00', grantDate: '2026-02-01', documentRef: 'CTR-1', notes: null };

const ASSET = '/api/fixed-assets/assets/{id}';
const permissions = ['FixedAssets.Asset.EditDescriptive', 'FixedAssets.Asset.ViewValues', 'FixedAssets.Intake.Validate'];

/** Fișa 1 deschisă; `save` răspunde cu versiunea nouă, iar recitirea fișei o aduce, ca pe server. */
async function openAsset(answers: Partial<AssetDetail> = {}) {
  let current = assetOf(1, answers);
  let saves = 0;
  const save = () => {
    saves += 1;
    current = { ...current, rowVersion: `V${String(saves)}` };
    return current.rowVersion;
  };
  const view = showScreen(<AssetsPage />, {
    at: '/?id=1',
    reads: {
      '/api/core/me': { companyId: 0, permissions, modules: [], companies: [] },
      '/api/fixed-assets/assets': page,
      [ASSET]: (init: { params: { path: { id: number } } }) => (init.params.path.id === 1 ? current : assetOf(init.params.path.id)),
      '/api/fixed-assets/assets/{id}/subsidies': { items: [subsidy], remaining: '500.00' },
    },
    writes: { [`${ASSET}/descriptive`]: save, [`${ASSET}/technical-data`]: save, [`${ASSET}/property-vat`]: save },
  });
  await screen.findByRole('tab', { name: t('fa.asset.tab.subsidies') });
  await screen.findByRole('button', { name: 'Bun 2' });
  await expectClean();
  return view;
}

const type = (element: HTMLElement, value: string) => fireEvent.change(element, { target: { value } });
const openTab = (tab: TextKey) => fireEvent.click(screen.getByRole('tab', { name: t(tab) }));
const field = (label: TextKey) => within(screen.getByRole('tabpanel')).getByLabelText(t(label));
const technical = () => within(screen.getByRole('tabpanel')).getByLabelText('Putere');
const vat = () => within(screen.getByRole('group', { name: t('fa.propertyVat.title') }));
/** Primul „Salvează” al tabului deschis; al doilea, pe tabul General, e al regimului TVA. */
const save = () => {
  fireEvent.click(screen.getAllByRole('button', { name: t('common.save') })[0] as HTMLElement);
};
const saveVat = () => {
  fireEvent.click(vat().getByRole('button', { name: t('common.save') }));
};
/** Salvarea și recitirea fișei s-au terminat: abia atunci se poate lucra din nou pe ecran. */
const finished = async (count: number) => {
  await waitFor(() => expect(writes).toHaveLength(count));
  await waitFor(() => expect(screenLock.isLocked()).toBe(false));
};
const lastBody = () => writes.at(-1)?.body;

describe('fișa mijlocului fix', () => {
  it('regimul TVA ales pentru un imobil casat între timp de un coleg nu se mai poate salva, deci nu mai întreabă', async () => {
    const { client } = await openAsset();
    type(vat().getByLabelText(t('fa.propertyVat.class')), '3');
    await expectDirty();
    changeReads({ [ASSET]: assetOf(1, { status: 9, rowVersion: 'B' }) });
    await rereadAll(client);
    await expectClean();
    expect(vat().getByLabelText(t('fa.propertyVat.class'))).toHaveValue('');
  });

  it('datele descriptive rămân nesalvate până la salvarea reușită', async () => {
    await openAsset();
    type(field('fa.asset.name'), 'Hală');
    await expectSaveCycle(save);
    expect(lastBody()).toMatchObject({ name: 'Hală', rowVersion: 'A' });
  });

  it('„Anulează” readuce datele fișei fără întrebare', async () => {
    await openAsset();
    type(field('fa.asset.notes'), 'De verificat');
    await expectDirty();
    fireEvent.click(screen.getByRole('button', { name: t('common.cancel') }));
    await expectClean();
    expect(field('fa.asset.notes')).toHaveValue('');
    noQuestion();
  });

  it('o recitire cu versiune nouă păstrează ce s-a scris și aduce restul', async () => {
    const { client } = await openAsset();
    type(field('fa.asset.name'), 'Hală');
    await expectDirty();
    changeReads({ [ASSET]: assetOf(1, { rowVersion: 'B', notes: 'Scris de altcineva' }) });
    await act(() => client.invalidateQueries());
    await waitFor(() => expect(field('fa.asset.notes')).toHaveValue('Scris de altcineva'));
    expect(field('fa.asset.name')).toHaveValue('Hală');
    expect(unsavedChanges.any()).toBe(true);
    save();
    await expectClean();
    expect(lastBody()).toMatchObject({ name: 'Hală', notes: 'Scris de altcineva', rowVersion: 'B' });
  });

  it('datele tehnice și regimul TVA își încheie modificările numai cu salvarea lor', async () => {
    await openAsset();
    type(vat().getByLabelText(t('fa.propertyVat.class')), '3');
    fireEvent.click(await vat().findByRole('checkbox', { name: t('fa.propertyVat.option') }));
    await expectSaveCycle(saveVat);
    expect(lastBody()).toMatchObject({ propertyVatClass: 3, propertyVatOption: true, rowVersion: 'A' });
    openTab('fa.asset.tab.technical');
    type(technical(), '90 kW');
    await expectSaveCycle(save);
    expect(lastBody()).toMatchObject({ values: [{ valueText: '90 kW' }], rowVersion: 'V1' });
  });

  it('salvarea unui formular nu le șterge pe celelalte, iar ele pleacă apoi cu versiunea nouă', async () => {
    await openAsset();
    type(vat().getByLabelText(t('fa.propertyVat.class')), '4');
    openTab('fa.asset.tab.technical');
    type(technical(), '90 kW');
    openTab('fa.asset.tab.general');
    type(field('fa.asset.name'), 'Hală');
    save();
    await finished(1);
    expect(unsavedChanges.any()).toBe(true);
    expect(vat().getByLabelText(t('fa.propertyVat.class'))).toHaveValue('4');
    saveVat();
    await finished(2);
    expect(lastBody()).toMatchObject({ propertyVatClass: 4, rowVersion: 'V1' });
    expect(unsavedChanges.any()).toBe(true);
    openTab('fa.asset.tab.technical');
    expect(technical()).toHaveValue('90 kW');
    save();
    await expectClean();
    expect(lastBody()).toMatchObject({ values: [{ valueText: '90 kW' }], rowVersion: 'V2' });
  });

  it('subvenția scrisă rămâne la ștergerea alteia și se golește numai după adăugare', async () => {
    await openAsset();
    openTab('fa.asset.tab.subsidies');
    type(await screen.findByLabelText(t('fa.subsidy.document')), 'CTR-2');
    await expectDirty();
    fireEvent.click(screen.getByRole('button', { name: t('common.delete') }));
    await finished(1);
    expect(field('fa.subsidy.document')).toHaveValue('CTR-2');
    type(field('fa.subsidy.amount'), '1.000,00');
    type(field('fa.subsidy.grantDate'), '2026-03-01');
    await expectSaveCycle(() => {
      fireEvent.click(screen.getByRole('button', { name: t('fa.subsidy.add') }));
    });
    expect(field('fa.subsidy.document')).toHaveValue('');
  });

  it('valorile scrise rămân la trecerea prin alt tab, fără întrebare', async () => {
    await openAsset();
    type(field('fa.asset.name'), 'Hală');
    openTab('fa.asset.tab.technical');
    type(technical(), '90 kW');
    openTab('fa.asset.tab.subsidies');
    type(await screen.findByLabelText(t('fa.subsidy.document')), 'CTR-2');
    openTab('fa.asset.tab.books');
    noQuestion();
    expect(unsavedChanges.any()).toBe(true);
    openTab('fa.asset.tab.general');
    expect(field('fa.asset.name')).toHaveValue('Hală');
    openTab('fa.asset.tab.technical');
    expect(technical()).toHaveValue('90 kW');
    openTab('fa.asset.tab.subsidies');
    expect(field('fa.subsidy.document')).toHaveValue('CTR-2');
  });

  it('altă fișă din listă întreabă, iar aceeași fișă nu', async () => {
    await openAsset();
    type(field('fa.asset.name'), 'Hală');
    await expectDirty();
    fireEvent.click(screen.getByRole('button', { name: 'Bun 1' }));
    noQuestion();
    fireEvent.click(screen.getByRole('button', { name: 'Bun 2' }));
    await answerLeave(false);
    expect(field('fa.asset.name')).toHaveValue('Hală');
    fireEvent.click(screen.getByRole('button', { name: 'Bun 2' }));
    await answerLeave(true);
    await waitFor(() => expect(field('fa.asset.name')).toHaveValue('Bun 2'));
    await expectClean();
  });
});
