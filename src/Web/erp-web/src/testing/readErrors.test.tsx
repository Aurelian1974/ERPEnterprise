import { act, fireEvent, screen, waitFor } from '@testing-library/react';
import type { ReactElement } from 'react';
import { useForm } from 'react-hook-form';
import { describe, expect, it, vi } from 'vitest';
import type { CurrentUser } from '../api/session';
import { ApiError } from '../api/problem';
import { reloadErrorDelay } from '../components/ReloadError';
import { CashDocumentPage } from '../finance/CashDocumentPage';
import { AssetCountScanPage } from '../fixedAssets/AssetCountScanPage';
import { DepreciationProfilesPage } from '../fixedAssets/DepreciationProfilesPage';
import { OpeningAssetsPage } from '../fixedAssets/OpeningAssetsPage';
import { storeScope, type ScanScope } from '../fixedAssets/scanApi';
import { t } from '../i18n';
import { ItemsPage } from '../items/ItemsPage';
import { CompanySeriesTab, CompanyVersionsTab } from '../org/CompanyTabs';
import { PartnersPage } from '../partners/PartnersPage';
import { HistoryView } from '../partners/PartnerTabs';
import { CostInvoiceField, CostLinesPicker, DeclarationField, ReceiptsPicker } from '../purchasing/CostPickers';
import { PurchaseNeedPage, PurchaseRequestPage, QuotationComparisonPage, QuotationPage, RfqPage } from '../purchasing/NeedsPages';
import { useOrderPriceProposals } from '../purchasing/ordersApi';
import { PurchaseReceiptsPage } from '../purchasing/ReceiptsPage';
import { PurchasingDashboardPage, SupplierEvaluationPage, SupplierPerformancePage } from '../purchasing/ReportsPages';
import { CompanyUsersTab } from '../roles/CompanyUsersTab';
import { RolesTab } from '../roles/RolesTab';
import { useInvoiceAssetPreview } from '../sales/invoicesApi';
import { GenerationWizard } from '../transactions/GenerationWizard';
import { useUserHistory } from '../users/userApi';
import { UserSessionsTab } from '../users/UserTabs';
import { changeReads, refusedRow, rereadAll, showScreen } from './formHarness';

// O citire eșuată se spune o singură dată (R241): de ecran, prin `LoadError`, sau de cadrul aplicației (`ReloadError`), niciodată de amândouă.

vi.mock('../api/client', async () => (await import('./formHarness')).clientMock);
vi.mock('../components/Notifier', async () => (await import('./formHarness')).notifierMock);
vi.mock('../components/BarcodeCamera', () => ({ BarcodeCamera: () => null }));

const cause = 'Fără rețea';
const down = () => {
  throw new Error(cause);
};
/** Reîncercarea pornită: răspunsul nu contează, numai că eroarea a dispărut. */
const waiting = () => new Promise(() => undefined);
const user = { id: 7 } as Parameters<typeof UserSessionsTab>[0]['user'];
function UserHistory() {
  return <HistoryView history={useUserHistory(7, true)} />;
}
function CostField({ Field }: { readonly Field: typeof DeclarationField }) {
  return <Field control={useForm<{ source: number | null }>({ defaultValues: { source: null } }).control} name="source" />;
}
const lookups = { groups: [], properties: [], options: [], users: [], companies: [], branches: [], locations: [] };
const owners = { '/api/core/owner-options/{entity}': { companyName: 'Firma', nodes: [] } };
const me = { '/api/core/me': { permissions: [] } };
const wizard = (
  <GenerationWizard
    documentType="Proba.Aviz"
    onManual={() => undefined}
    onGenerate={() => Promise.resolve(1)}
    onGenerated={() => undefined}
    onClose={() => undefined}
  />
);
const generation = '/api/core/document-generation';
const transactions = { [`${generation}/transactions`]: [{ id: 4, code: 'GEN', name: 'Din comandă', isDefault: true, mode: 2 }] };

/** Trece de întârzierea anunțului comun: abia atunci absența lui spune ceva. */
const settle = async (view: ReturnType<typeof showScreen>) => {
  await waitFor(() => expect(view.client.isFetching()).toBe(0));
  await act(() => new Promise((resolve) => setTimeout(resolve, reloadErrorDelay + 100)));
};
const alerts = () => screen.queryAllByRole('alert').map((alert) => alert.textContent.replace(t('app.retry'), '').trim());

it.each<[string, ReactElement, string, string, Readonly<Record<string, unknown>>?]>([
  [
    'lista de articole',
    <ItemsPage key="a" />,
    '/api/core/items',
    t('app.loadError'),
    { '/api/core/items/lookups': lookups, '/api/core/org/lookups': lookups, ...owners },
  ],
  [
    'lista de parteneri',
    <PartnersPage key="p" />,
    '/api/core/partners',
    t('app.loadError'),
    { '/api/core/partners/lookups': lookups, '/api/core/org/lookups': lookups, ...owners },
  ],
  ['seriile firmei', <CompanySeriesTab key="c" companyId={5} canManage />, '/api/core/companies/{companyId}/number-series', t('app.loadError')],
  ['datele firmei pe perioade', <CompanyVersionsTab key="v" companyId={5} active />, '/api/core/companies/{id}/versions', cause],
  ['DVI-ul costurilor', <CostField key="d" Field={DeclarationField} />, '/api/purchasing/cost-sources/customs-declarations', cause],
  ['factura de cost', <CostField key="fc" Field={CostInvoiceField} />, '/api/purchasing/cost-sources/invoices', cause],
  ['documentul de casă', <CashDocumentPage key="dc" />, '/api/finance/cash-desk', cause],
  ['tabloul achizițiilor', <PurchasingDashboardPage key="t" />, '/api/purchasing/dashboard', cause],
  ['istoricul', <UserHistory key="i" />, '/api/core/users/{id}/history', t('app.loadError')],
  ['sesiunile utilizatorului', <UserSessionsTab key="s" user={user} active />, '/api/core/users/{id}/sessions', t('app.loadError')],
  ['utilizatorii firmei', <CompanyUsersTab key="f" companyId={1} currentUserId={7} />, '/api/core/companies/{id}/access', cause],
  [
    'liniile facturii de cost',
    <CostLinesPicker key="l" invoiceId={5} picked={[]} onToggle={() => undefined} error={undefined} />,
    '/api/purchasing/cost-sources/invoices/{id}/lines',
    cause,
  ],
  [
    'NIR-urile de repartizare',
    <ReceiptsPicker key="r" picked={[]} onToggle={() => undefined} error={undefined} />,
    '/api/purchasing/cost-sources/receipts',
    cause,
  ],
  ['tranzacțiile asistentului', wizard, `${generation}/transactions`, cause],
])('%s: eroarea o spune ecranul, o singură dată, cu reîncercare', async (_, element, path, text, reads = {}) => {
  const view = showScreen(element, { reads: { ...reads, [path]: down } });
  await settle(view);
  expect(alerts()).toEqual([text]);
  changeReads({ [path]: waiting });
  fireEvent.click(screen.getByRole('button', { name: t('app.retry') }));
  await waitFor(() => expect(alerts()).toEqual([]));
});

it.each<[string, ReactElement, string]>([
  ['referatul', <PurchaseRequestPage key="r" />, 'requests/{id}'],
  ['necesarul', <PurchaseNeedPage key="n" />, 'needs/{id}'],
  ['cererea de ofertă', <RfqPage key="c" />, 'rfqs/{id}'],
  ['oferta furnizorului', <QuotationPage key="o" />, 'quotations/{id}'],
  ['compararea ofertelor', <QuotationComparisonPage key="co" />, 'rfqs/{id}/comparison'],
  ['performanța furnizorului', <SupplierPerformancePage key="p" />, 'performance/{partnerId}'],
  ['evaluarea furnizorului', <SupplierEvaluationPage key="e" />, 'evaluations/{id}'],
])('%s: documentul necitit se spune în locul lui, o singură dată, cu reîncercare', async (_, element, path) => {
  let respond: () => unknown = down;
  // Compararea se citește prin POST, celelalte prin GET.
  const answers = { [`/api/purchasing/${path}`]: () => respond() };
  const view = showScreen(element, { path: '/document/:id', at: '/document/5', reads: { ...me, ...answers }, writes: answers });
  await settle(view);
  expect(alerts()).toEqual([cause]);
  expect(screen.queryByText(t('app.loading'))).toBeNull();
  respond = waiting;
  fireEvent.click(screen.getByRole('button', { name: t('app.retry') }));
  expect(await screen.findByText(t('app.loading'))).toBeInTheDocument();
  expect(alerts()).toEqual([]);
});

it('recepțiile: citirile căzute din aceeași cauză se spun o dată, cele din altă cauză separat, iar reîncercarea le aduce pe ale ei', async () => {
  const orders = '/api/purchasing/orders';
  const notes = '/api/purchasing/delivery-notes';
  const today = '/api/purchasing/receipts/today';
  const nothing = { working: [], workingTotal: 0, countingTotal: 0, recent: [], validatedCount: 0, validatedTotals: [] };
  const view = showScreen(<PurchaseReceiptsPage />, { reads: { ...me, [orders]: down, [notes]: down, [today]: nothing } });
  await settle(view);
  expect(alerts()).toEqual([cause]);
  view.unmount();
  const stopped = () => {
    throw new Error('Server oprit');
  };
  const asked: string[] = [];
  const again = (path: string) => () => {
    asked.push(path);
    return waiting();
  };
  const second = showScreen(<PurchaseReceiptsPage />, { reads: { ...me, [orders]: down, [notes]: down, [today]: stopped } });
  await settle(second);
  expect(alerts()).toEqual([cause, 'Server oprit']);
  changeReads({ [orders]: again(orders), [notes]: again(notes), [today]: again(today) });
  fireEvent.click(screen.getAllByRole('button', { name: t('app.retry') })[0] as HTMLElement);
  await waitFor(() => expect(alerts()).toEqual(['Server oprit']));
  expect(asked.sort()).toEqual([notes, orders]);
});

it('matricea rolurilor: recitirea eșuată peste datele afișate o spune ecranul, o singură dată', async () => {
  const path = '/api/core/roles/matrix';
  const role = { id: 10, code: 'VANZARI', name: 'Rol VANZARI', permissionIds: [], isSystem: false, hasAllPermissions: false, userCount: 0, rowVersion: 'R1' };
  const matrix = { permissions: [], roles: [role], users: [], companies: [], overrides: [] };
  const admin = { userId: 1, companyId: 1, permissions: [], modules: [] } as unknown as CurrentUser;
  const view = showScreen(<RolesTab user={admin} />, { reads: { [path]: matrix } });
  await screen.findByRole('heading', { name: 'Rol VANZARI' });
  changeReads({ [path]: down });
  await rereadAll(view.client);
  await settle(view);
  expect(alerts()).toEqual([cause]);
  expect(screen.getByRole('heading', { name: 'Rol VANZARI' })).toBeInTheDocument();
  changeReads({ [path]: matrix });
  fireEvent.click(screen.getByRole('button', { name: t('app.retry') }));
  await waitFor(() => expect(alerts()).toEqual([]));
});

it('asistentul de generare: tranzacția și documentele sursă necitite se spun în pasul lor', async () => {
  const view = showScreen(wizard, { reads: { ...transactions, [`${generation}/transactions/{id}`]: down } });
  await screen.findByRole('radio');
  fireEvent.click(screen.getByRole('button', { name: t('wizard.next') }));
  await settle(view);
  expect(alerts()).toEqual([cause]);
  expect(screen.queryByText(t('app.loading'))).toBeNull();
  view.unmount();
  const sources = [{ sourceDocumentType: 'Proba.Comanda', isPrimary: true, isRequired: true, measure: 1 }];
  const known = { ...transactions, [`${generation}/transactions/{id}`]: { id: 4, code: 'GEN', sources } };
  const second = showScreen(wizard, { reads: { ...known, [`${generation}/sources`]: down } });
  await screen.findByRole('radio');
  fireEvent.click(screen.getByRole('button', { name: t('wizard.next') }));
  await settle(second);
  expect(alerts()).toEqual([cause]);
  // Documentele necitite nu arată ca o listă goală.
  expect(screen.queryByText(t('wizard.noSources'))).toBeNull();
  changeReads({ ...known, [`${generation}/sources`]: [] });
  fireEvent.click(screen.getByRole('button', { name: t('app.retry') }));
  expect(await screen.findByText(t('wizard.noSources'))).toBeInTheDocument();
  expect(alerts()).toEqual([]);
});

it('controlul preluării inițiale: eroarea o spune ecranul, cu reîncercare', async () => {
  const path = '/api/fixed-assets/opening-assets/check';
  const view = showScreen(<OpeningAssetsPage />, { reads: { '/api/core/me': { permissions: ['FixedAssets.Opening.Import'] }, [path]: down } });
  fireEvent.change(await screen.findByLabelText(t('fa.open.firstMonth')), { target: { value: '2027-01' } });
  await waitFor(() => expect(alerts()).toEqual([cause]));
  await settle(view);
  expect(alerts()).toEqual([cause]);
  changeReads({ [path]: waiting });
  fireEvent.click(screen.getByRole('button', { name: t('app.retry') }));
  await waitFor(() => expect(alerts()).toEqual([]));
});

describe('citirile de care se ocupă numai ecranul', () => {
  it('scanarea de pe telefon lucrează fără rețea cu locațiile păstrate și o spune singură', async () => {
    storeScope([{ assetCountId: 5, locationId: 10, locationCode: 'DEP', locationName: 'Depozit', number: 'INV-1', countDate: '2026-12-17' } as ScanScope]);
    const view = showScreen(<AssetCountScanPage />, { reads: { '/api/fixed-assets/asset-counts/scan-scope': down } });
    await settle(view);
    expect(screen.getByText(t('fa.scan.offlineScope'))).toBeInTheDocument();
    expect(alerts()).toEqual([]);
    localStorage.clear();
  });

  it('locația încheiată a cărei listă nu se mai recitește: lista rămâne cea veche, iar cadrul o spune', async () => {
    const scope = '/api/fixed-assets/asset-counts/scan-scope';
    const place = { assetCountId: 5, locationId: 10, locationCode: 'DEP', locationName: 'Depozit', number: 'INV-1', countDate: '2026-12-17' };
    vi.spyOn(window, 'confirm').mockReturnValue(true);
    const view = showScreen(<AssetCountScanPage />, {
      reads: { [scope]: [place], '/api/fixed-assets/asset-counts/{id}/scan-list': { header: place, lines: [], extras: [] } },
      writes: {
        '/api/fixed-assets/asset-counts/{id}/locations/{locationId}/finish': { found: 0, expected: 0, missing: 0, finishedAt: '2026-12-18T10:00:00Z' },
      },
    });
    fireEvent.click(await screen.findByRole('button', { name: 'DEP · Depozit' }));
    changeReads({ [scope]: down });
    fireEvent.click(await screen.findByRole('button', { name: t('fa.scan.finish') }));
    await waitFor(() => expect(alerts()).toEqual([t('app.reloadError')]));
    fireEvent.click(screen.getByRole('button', { name: t('fa.scan.otherPlace') }));
    await settle(view);
    expect(alerts()).toEqual([t('app.reloadError')]);
    changeReads({ [scope]: [{ ...place, finishedAt: '2026-12-18T10:00:00Z' }] });
    fireEvent.click(screen.getByRole('button', { name: t('app.retry') }));
    expect(await screen.findByText(/încheiat/i)).toBeInTheDocument();
    expect(alerts()).toEqual([]);
    localStorage.clear();
  });

  it.each<[string, () => unknown, string]>([
    [
      'prețurile propuse în comandă',
      () => useOrderPriceProposals(3, '2026-12-31', 'RON', [{ key: 1, itemVariantId: 4, uomId: 1, qty: 2 }]),
      '/api/purchasing/orders/price-proposals',
    ],
    ['vânzarea unui mijloc fix', () => useInvoiceAssetPreview(4, '2026-12-31', 100), '/api/sales/invoices/assets/{assetId}/preview'],
  ])('%s: estimarea refuzată nu se anunță, cea căzută din rețea da', async (_, useEstimate, path) => {
    const Estimate = () => {
      useEstimate();
      return null;
    };
    const refuse = refusedRow({ 'lines[0].qty': 'Linia 1: Cantitatea: de completat.' });
    const view = showScreen(<Estimate />, { reads: { [path]: refuse }, writes: { [path]: refuse } });
    await settle(view);
    expect(view.client.getQueryCache().getAll()[0]?.state.status).toBe('error');
    expect(alerts()).toEqual([]);
    view.unmount();
    await settle(showScreen(<Estimate />, { reads: { [path]: down }, writes: { [path]: down } }));
    expect(alerts()).toEqual([t('app.loadPartError')]);
  });

  it('planul unui profil de amortizare: refuzul se spune lângă valori, eroarea de rețea o spune cadrul', async () => {
    const profile = { id: 3, code: 'LIN', name: 'Liniar', method: 1, defaultLifeMonths: 96, isSystem: true, isActive: true, rowVersion: 'AAAA' };
    const reads = (preview: () => unknown) => ({
      '/api/core/me': { permissions: ['FA.Settings.View', 'FA.Settings.Manage'] },
      '/api/fixed-assets/depreciation-profiles': [profile],
      '/api/fixed-assets/depreciation-profiles/{id}/preview': preview,
    });
    const refusal = 'Durata nu e admisă pentru metodă.';
    const refuse = () => {
      throw new ApiError(400, { detail: refusal });
    };
    const view = showScreen(<DepreciationProfilesPage />, { reads: reads(refuse) });
    fireEvent.click(await screen.findByText('LIN'));
    await settle(view);
    expect(alerts()).toEqual([refusal]);
    view.unmount();
    const second = showScreen(<DepreciationProfilesPage />, { reads: reads(down) });
    fireEvent.click(await screen.findByText('LIN'));
    await settle(second);
    expect(alerts()).toEqual([t('app.loadPartError')]);
  });
});
