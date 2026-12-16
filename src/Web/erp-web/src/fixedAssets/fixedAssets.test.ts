import { describe, expect, it } from 'vitest';
import { menuGroups, visibleGroups } from '../shell/menu';
import { draftOfGroup, groupBody, groupErrors, proposedLife, type GroupDraft } from './AssetGroupsPage';
import { movementLabel } from './AssetsPage';
import { visibleNodes } from './ClassificationCatalogPage';
import { copyOf, draftOf, profileErrors } from './DepreciationProfilesPage';
import { approvalSet, approvalText } from './FixedAssetSettingsTab';
import { nomenclatureErrors } from './FixedAssetNomenclaturesTab';
import {
  allowedTaxMethods,
  filterCatalog,
  lifeRange,
  parseAmount,
  type AssetGroupEdit,
  type ClassificationNode,
  type DepreciationProfile,
  type NomenclatureItem,
} from './fixedAssetsApi';
import { assetQuery, descriptiveErrors, descriptiveOf, type AssetDetail } from './registerApi';

const node = (id: number, code: string, parentId: number | null, name: string, over: Partial<ClassificationNode> = {}): ClassificationNode => ({
  id,
  code,
  parentId,
  level: code.split('.').length,
  name,
  minLifeYears: null,
  maxLifeYears: null,
  proposedTaxLifeMonths: null,
  proposedLifeMonths: null,
  fiscalCategory: 0,
  isSelectable: false,
  validTo: null,
  ...over,
});

// Un fragment din HG 2139/2004: 2 → 2.2 → 2.2.9 (2–4 ani, categoria 2) si clasa abrogata 2.2.10.
const catalog = [
  node(1, '2', null, 'Instalații tehnice, mijloace de transport, animale și plantații'),
  node(2, '2.2', 1, 'Mașini, utilaje și instalații de comunicații'),
  node(3, '2.2.9', 2, 'Calculatoare electronice și echipamente periferice', {
    minLifeYears: '2',
    maxLifeYears: '4',
    proposedTaxLifeMonths: 48,
    proposedLifeMonths: 36,
    fiscalCategory: 2,
    isSelectable: true,
  }),
  node(4, '2.2.10', 2, 'Mașini de casă de marcat', { minLifeYears: '3', maxLifeYears: '5', fiscalCategory: 2, validTo: '2024-12-31' }),
  node(5, '1', null, 'Construcții'),
];

const group = (over: Partial<AssetGroupEdit> = {}): AssetGroupEdit => ({
  id: null,
  code: 'IT',
  name: 'Calculatoare și echipamente IT',
  nature: 1,
  defaultClassificationId: 3,
  assetAccountCode: '2141',
  depreciationAccountCode: '2814',
  depreciationExpenseAccountCode: '6811',
  impairmentAccountCode: null,
  revaluationReserveAccountCode: null,
  revaluationAffectsTax: false,
  nonDeductibleShare: null,
  fiscalDepreciationCap: null,
  minCapitalizationAmount: null,
  allowBelowThreshold: false,
  componentPolicy: 0,
  trackSerialNumber: true,
  requireResponsible: true,
  requireLocation: true,
  labelFormatId: null,
  inventoryNumberSeriesId: null,
  isActive: true,
  rowVersion: null,
  intangibleKind: 0,
  books: [
    { bookCode: 'BOOK', depreciationProfileId: 1, defaultLifeMonths: 36, startConvention: null, allowedProfileIds: [] },
    { bookCode: 'TAX', depreciationProfileId: 3, defaultLifeMonths: 48, startConvention: null, allowedProfileIds: [] },
  ],
  ...over,
});

const profile = (over: Partial<DepreciationProfile> = {}): DepreciationProfile => ({
  id: 2,
  code: 'DEGR-RO',
  name: 'Degresiv',
  method: 2,
  degressiveCoefficients: '2-5:1.5;5-10:2.0;10-:2.5',
  acceleratedFirstYearPct: null,
  switchToLinear: true,
  startConvention: 1,
  stopConvention: 1,
  roundingMode: 1,
  unitsBasis: null,
  allowedBooks: 3,
  defaultLifeMonths: null,
  isSystem: true,
  isActive: true,
  rowVersion: 'AAAAAAAAB9E=',
  ...over,
});

describe('Mijloace fixe › formatul sumelor (M1)', () => {
  it('citește sumele scrise în format românesc', () => {
    expect(parseAmount('98.400,00')).toBe(98400);
    expect(parseAmount('5000')).toBe(5000);
    expect(parseAmount('2.500,5')).toBe(2500.5);
    expect(parseAmount('')).toBeUndefined();
    expect(parseAmount('cinci')).toBeUndefined();
  });

  it('scrie durata clasei în ani', () => {
    expect(lifeRange(2, 4)).toBe('2–4 ani');
    expect(lifeRange(8, 8)).toBe('8 ani');
    expect(lifeRange(null, 4)).toBeUndefined();
  });
});

describe('Mijloace fixe › catalogul HG 2139 (m1-02)', () => {
  it('găsește clasa după cod sau denumire, fără diacritice, cu părinții ei', () => {
    expect(filterCatalog(catalog, 'calculatoare').map((n) => n.code)).toEqual(['2', '2.2', '2.2.9']);
    expect(filterCatalog(catalog, '2.2.1').map((n) => n.code)).toEqual(['2', '2.2', '2.2.10']);
    expect(filterCatalog(catalog, 'constructii').map((n) => n.code)).toEqual(['1']);
  });

  it('fără căutare arată doar copiii nodurilor deschise', () => {
    expect(visibleNodes(catalog, '', new Set()).map((n) => n.code)).toEqual(['2', '1']);
    expect(visibleNodes(catalog, '', new Set([1])).map((n) => n.code)).toEqual(['2', '2.2', '1']);
    // Un nod deschis sub un parinte inchis ramane ascuns.
    expect(visibleNodes(catalog, '', new Set([2])).map((n) => n.code)).toEqual(['2', '1']);
  });

  it('afișează metodele fiscale permise pe categorie (M1 3.6)', () => {
    expect(allowedTaxMethods(1)).toEqual([1]);
    expect(allowedTaxMethods(2)).toEqual([1, 2, 3]);
    expect(allowedTaxMethods(3)).toEqual([1, 2]);
  });
});

describe('Mijloace fixe › grupa (m1-03)', () => {
  const draft = (over: Partial<AssetGroupEdit> = {}, patch: Partial<GroupDraft> = {}): GroupDraft => ({ ...draftOfGroup(group(over), catalog), ...patch });

  it('propune durata din clasă: maximul pe fiscal, media pe contabil', () => {
    expect(proposedLife('TAX', catalog[2])).toBe(48);
    expect(proposedLife('BOOK', catalog[2])).toBe(36);
    expect(proposedLife('BOOK', catalog[0])).toBeUndefined();
  });

  it('acceptă grupa IT completă și o trimite cu clasa și sumele convertite', () => {
    const d = draft({}, { nonDeductible: '50', minCapitalization: '2.500,00' });
    expect(d.classificationCode).toBe('2.2.9');
    expect(groupErrors(d, catalog)).toEqual({});
    const body = groupBody(d, catalog);
    expect([body.defaultClassificationId, body.nonDeductibleShare, body.minCapitalizationAmount, body.fiscalDepreciationCap]).toEqual([3, '50', '2500', null]);
  });

  it('refuză clasa abrogată sau de grupare și conturile lipsă', () => {
    expect(groupErrors(draft({}, { classificationCode: '2.2.10' }), catalog).classification).toBe('fa.grp.classificationNotSelectable');
    expect(groupErrors(draft({}, { classificationCode: '2.2' }), catalog).classification).toBe('fa.grp.classificationNotSelectable');
    expect(groupErrors(draft({}, { classificationCode: '9.9.9' }), catalog).classification).toBe('fa.grp.classificationUnknown');
    expect(groupErrors(draft({ depreciationAccountCode: '' }), catalog).depreciationAccountCode).toBe('fa.grp.accountInvalid');
    expect(groupErrors(draft({}, { nonDeductible: '120' }), catalog).nonDeductible).toBe('fa.grp.shareInvalid');
  });

  it('cere regimurile contabil și fiscal pe grupa amortizabilă, dar nu pe obiectele de inventar', () => {
    expect(groupErrors(draft({ books: [] }), catalog).books).toBe('fa.grp.booksRequired');
    const inventory = draft({ nature: 5, depreciationAccountCode: null, depreciationExpenseAccountCode: null, books: [] });
    expect(groupErrors(inventory, catalog)).toEqual({});
    expect(groupBody(draft({ nature: 4, books: group().books }), catalog).books).toEqual([]);
    // Felul necorporalei (art. 28 alin. (9)) se trimite numai pe grupa necorporală.
    expect(groupBody(draft({ nature: 2, intangibleKind: 2 }), catalog).intangibleKind).toBe(2);
    expect(groupBody(draft({ nature: 1, intangibleKind: 2 }), catalog).intangibleKind).toBe(0);
  });
});

describe('Mijloace fixe › profilurile (m1-04)', () => {
  it('copiază profilul livrat ca profil propriu, fără versiune', () => {
    const copy = copyOf(profile());
    expect([copy.id, copy.code, copy.isSystem, copy.rowVersion]).toEqual([null, 'DEGR-RO-2', false, null]);
  });

  it('verifică parametrii metodei', () => {
    expect(profileErrors(draftOf(profile()))).toEqual({});
    expect(profileErrors(draftOf(profile({ degressiveCoefficients: '2-5=1.5' }))).coefficients).toBe('fa.prof.coefficientsInvalid');
    // Peste 50 % e metoda superaccelerată (art. 28 alin. (8^1)): până la 65 %, numai pe regimul fiscal.
    expect(profileErrors({ ...draftOf(profile({ method: 3 })), pct: '60' }).pct).toBe('fa.prof.superTaxOnly');
    expect(profileErrors({ ...draftOf(profile({ method: 3, allowedBooks: 2 })), pct: '65' }).pct).toBeUndefined();
    expect(profileErrors({ ...draftOf(profile({ method: 3, allowedBooks: 2 })), pct: '70' }).pct).toBe('fa.prof.pctInvalid');
    expect(profileErrors({ ...draftOf(profile({ method: 3 })), pct: '50' }).pct).toBeUndefined();
    expect(profileErrors(draftOf(profile({ method: 4, unitsBasis: 'km', allowedBooks: 3 }))).books).toBe('fa.prof.unitsNotTax');
    expect(profileErrors(draftOf(profile({ startConvention: 3 }))).start).toBe('fa.prof.halfMonthIfrs');
    expect(profileErrors(draftOf(profile({ startConvention: 3, allowedBooks: 4 }))).start).toBeUndefined();
  });
});

describe('Mijloace fixe › setările și nomenclatoarele (m1-05, m1-06)', () => {
  it('păstrează documentele cu aprobare în ordinea ecranului', () => {
    const kinds = approvalSet('REVALUATION, DISPOSAL,,IMPAIRMENT');
    expect([...kinds].sort()).toEqual(['DISPOSAL', 'IMPAIRMENT', 'REVALUATION']);
    kinds.add('INTAKE');
    expect(approvalText(kinds)).toBe('INTAKE,DISPOSAL,REVALUATION,IMPAIRMENT');
  });

  it('cere tipul la motive și un cod tehnic valid', () => {
    const item: NomenclatureItem = {
      id: null,
      kind: 'REASON',
      code: 'MODERN',
      name: 'Modernizare',
      reasonKind: 1,
      intakeBehavior: null,
      flag: true,
      isSystem: false,
      isActive: true,
      rowVersion: null,
    };
    expect(nomenclatureErrors(item)).toEqual({});
    expect(nomenclatureErrors({ ...item, reasonKind: null }).reasonKind).toBe('fa.nom.reasonKindRequired');
    expect(nomenclatureErrors({ ...item, code: 'cu spațiu' }).code).toBe('fa.nom.codeInvalid');
  });
});

describe('Mijloace fixe › meniul', () => {
  it('apare doar cu modulul licențiat și dreptul de vizualizare', () => {
    const labels = (modules: string[], permissions: string[]) =>
      visibleGroups(menuGroups, { modules, permissions })
        .find((g) => g.module === 'FixedAssets')
        ?.items.map((i) => i.id);
    expect(labels(['Core', 'FixedAssets'], ['FixedAssets.Configuration.View'])).toEqual(['fa-catalog', 'fa-groups', 'fa-profiles']);
    expect(labels(['Core', 'FixedAssets'], ['FixedAssets.Asset.View'])).toEqual([
      'fa-assets',
      'fa-commissionings',
      'fa-transfers',
      'fa-conservations',
      'fa-restructures',
      'fa-disposals',
      'fa-readings',
      'fa-reports',
    ]);
    expect(
      labels(['Core', 'FixedAssets'], ['FixedAssets.Asset.View', 'FixedAssets.Asset.ViewValues', 'FixedAssets.Intake.Create', 'FixedAssets.Opening.Import']),
    ).toEqual([
      'fa-assets',
      'fa-intakes',
      'fa-pending',
      'fa-opening',
      'fa-commissionings',
      'fa-constructions',
      'fa-transfers',
      'fa-value-changes',
      'fa-impairments',
      'fa-revaluations',
      'fa-estimates',
      'fa-conservations',
      'fa-restructures',
      'fa-disposals',
      'fa-readings',
      'fa-dashboard',
      'fa-reports',
    ]);
    expect(labels(['Core', 'FixedAssets'], ['FixedAssets.Asset.View', 'FixedAssets.Depreciation.View'])).toEqual([
      'fa-assets',
      'fa-commissionings',
      'fa-transfers',
      'fa-conservations',
      'fa-restructures',
      'fa-disposals',
      'fa-depreciation',
      'fa-readings',
      'fa-tax',
      'fa-reports',
    ]);
    expect(labels(['Core'], ['FixedAssets.Configuration.View'])).toBeUndefined();
    expect(labels(['Core', 'FixedAssets'], [])).toBeUndefined();
  });
});

describe('Mijloace fixe › registrul (M2.7a)', () => {
  it('trimite numai filtrele completate, cu pagina de 50', () => {
    expect(assetQuery({ search: '  ', scope: 1, assetGroupId: undefined, quick: 'none', page: 1 })).toEqual({ Scope: 1, Page: 1, PageSize: 50 });
    expect(assetQuery({ search: ' MF 0001 ', scope: 0, assetGroupId: 7, quick: 'warrantyExpiring', page: 3 })).toEqual({
      Scope: 0,
      Page: 3,
      PageSize: 50,
      Search: 'MF 0001',
      AssetGroupId: 7,
      WarrantyExpiring: true,
    });
    expect(assetQuery({ search: '', scope: 2, assetGroupId: undefined, quick: 'withoutCommissioning', page: 1 }).WithoutCommissioning).toBe(true);
  });

  it('verifică denumirea, seria cerută de grupă și anul fabricației', () => {
    const draft = descriptiveOf({ name: 'Strung', serialNumber: null, manufactureYear: 2020, warrantyUntil: '2028-11-30', notes: null } as AssetDetail);
    expect(draft).toEqual({ name: 'Strung', serialNumber: '', manufactureYear: '2020', warrantyUntil: '2028-11-30', notes: '' });
    expect(descriptiveErrors(draft, false)).toEqual({});
    expect(descriptiveErrors(draft, true)).toEqual({ serialNumber: 'fa.asset.serialRequired' });
    expect(descriptiveErrors({ ...draft, name: ' ', manufactureYear: '20' }, false)).toEqual({
      name: 'fa.asset.nameRequired',
      manufactureYear: 'fa.asset.yearInvalid',
    });
  });
});

describe('istoricul fișei (M4.9)', () => {
  it('felul mișcării are etichetă, iar un cod necunoscut rămâne ca atare', () => {
    expect(movementLabel('SPLIT_IN')).toBe('Descompunere (țintă)');
    expect(movementLabel('CONSERVATION_START')).toBe('Intrare în conservare');
    expect(movementLabel('NOU_COD')).toBe('NOU_COD');
  });
});
