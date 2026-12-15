import type { ComponentType, ReactNode } from 'react';
import {
  ArrowLeftRight,
  ArrowRightLeft,
  Cable,
  Award,
  Building2,
  BarChart3,
  BookOpen,
  Boxes,
  CalendarDays,
  ClipboardCheck,
  CopyCheck,
  Euro,
  FileText,
  Hash,
  History,
  KeyRound,
  Landmark,
  Layers,
  MapPin,
  Percent,
  Ruler,
  ListTree,
  Receipt,
  Scale,
  ScanBarcode,
  ShoppingCart,
  Settings,
  Shapes,
  ShieldCheck,
  SlidersHorizontal,
  Store,
  Truck,
  Undo2,
  Upload,
  UserRound,
  Users,
  type LucideIcon,
} from 'lucide-react';
import type { CurrentUser } from '../api/session';
import { AuditTab } from '../audit/AuditTab';
import { DimensionsTab } from '../dimensions/DimensionsTab';
import { FxSettingsTab } from '../finance/FxSettingsTab';
import { OpeningBalancesTab } from '../finance/OpeningBalancesTab';
import { AlertRulesSection, CashFlowCategoriesSection, DelayBucketsSection, ForecastSettingsSection } from '../finance/CashFlowSettingsSections';
import { PaymentApprovalRulesTab } from '../finance/PaymentApprovalRulesTab';
import { ReferenceRatesTab } from '../finance/ReferenceRatesTab';
import { TreasurySettingsTab } from '../finance/TreasurySettingsTab';
import type { TextKey } from '../i18n';
import { PrecisionTab } from '../precision/PrecisionTab';
import { StockCountTab, StockCustomersTab, StockGeneralTab, StockLotsTab, StockReasonsTab, StockReportsTab } from '../inventory/StockConfigTabs';
import { ExchangeRatesTab } from '../rates/ExchangeRatesTab';
import { PerformanceSettingsTab } from '../purchasing/PerformanceSettingsTab';
import { PurchaseSettingsTab } from '../purchasing/PurchaseSettingsTab';
import { DeliverySettingsTab } from '../sales/DeliverySettingsTab';
import { DocumentSettingsTab } from '../sales/DocumentSettingsTab';
import { InvoicingSettingsTab } from '../sales/InvoicingSettingsTab';
import { PriceSettingsTab } from '../sales/PriceSettingsTab';
import { ReportSettingsTab } from '../sales/ReportSettingsTab';
import { ReturnSettingsTab } from '../sales/ReturnSettingsTab';
import { SalesNomenclaturesTab } from '../sales/SalesNomenclaturesTab';
import { SalesSettingsTab } from '../sales/SalesSettingsTab';
import { AnafConnectionsTab } from '../integrations/AnafConnectionsTab';
import { FixedAssetNomenclaturesTab } from '../fixedAssets/FixedAssetNomenclaturesTab';
import { FixedAssetSettingsTab } from '../fixedAssets/FixedAssetSettingsTab';
import { RolesTab } from '../roles/RolesTab';
import { TransactionsTab } from '../transactions/TransactionsTab';
import { AddressTypesTab } from './AddressTypesTab';
import { AttributeDefinitionsTab } from './AttributeDefinitionsTab';
import { ValueListsTab } from './ValueListsTab';
import { DuplicatesTab } from './DuplicatesTab';
import { ImportTab } from './ImportTab';
import { LicenseTab } from './LicenseTab';
import { NomenclaturesTab } from './NomenclaturesTab';
import { OutboxBadge, OutboxTab } from './OutboxTab';
import { PartnerGroupsTab } from './PartnerGroupsTab';
import { PropertiesTab } from './PropertiesTab';
import { PublicHolidaysTab } from './PublicHolidaysTab';
import { SeriesTab } from './SeriesTab';
import { SettingsTab } from './SettingsTab';

/** Familiile din Administrare › Configurare (02.01, 11.1), in ordinea din meniul ecranului. */
/** Tab-ul Planificare: sectiunile apar dupa dreptul utilizatorului (reguli = Fin.PaymentApprovalRule.Manage, prognoza = Fin.CashFlow.View, salvare = Fin.CashFlow.Plan). */
function PlanningSettings({ user }: { readonly user: CurrentUser }) {
  const canRules = user.permissions.includes('Fin.PaymentApprovalRule.Manage');
  const canView = user.permissions.includes('Fin.CashFlow.View');
  const canPlan = user.permissions.includes('Fin.CashFlow.Plan');
  return (
    <>
      {canRules && <PaymentApprovalRulesTab canSave={canRules} />}
      {canView && (
        <>
          <DelayBucketsSection canSave={canPlan} />
          <CashFlowCategoriesSection />
          <AlertRulesSection canSave={canPlan} />
          <ForecastSettingsSection canSave={canPlan} />
        </>
      )}
    </>
  );
}

export const CONFIG_FAMILIES = ['documents', 'nomenclature', 'security', 'finance', 'sales', 'inventory', 'purchasing', 'fixedAssets', 'system'] as const;
export type ConfigFamily = (typeof CONFIG_FAMILIES)[number];

/**
 * Un tab al ecranului Configurare. Ordinea din {@link CONFIG_TABS} este ordinea din meniu; primul tab permis
 * este destinatia implicita a „/admin/config”. Un tab nou = o intrare aici si ruta lui in `app/routes.tsx`.
 */
export interface ConfigTab {
  readonly slug: string;
  readonly family: ConfigFamily;
  /** Iconita Lucide (ST6); toate tab-urile folosesc aceeasi biblioteca, ca linia si marimea sa fie uniforme. */
  readonly icon: LucideIcon;
  readonly label: TextKey;
  readonly allowed: (user: CurrentUser) => boolean;
  readonly render: (user: CurrentUser) => ReactNode;
  /** Contor afisat langa numele tab-ului in meniu (de exemplu mesajele esuate la Integrari); randat doar daca tab-ul e permis. */
  readonly Badge?: ComponentType;
}

const has = (user: CurrentUser, ...permissions: readonly string[]) => permissions.some((p) => user.permissions.includes(p));
// Finante (02.02, F1): familia apare doar cu modulul licentiat.
const finance = (user: CurrentUser, ...permissions: readonly string[]) => user.modules.includes('Finance') && has(user, ...permissions);
// Stocuri (02.05, S7 3.8): grupul apare doar cu modulul licentiat si Inv.Settings.Manage.
const inventory = (user: CurrentUser) => user.modules.includes('Inventory') && has(user, 'Inv.Settings.Manage');

export const CONFIG_TABS: readonly ConfigTab[] = [
  {
    slug: 'serii',
    family: 'documents',
    icon: Hash,
    label: 'config.tab.series',
    allowed: (u) => has(u, 'Core.NumberSeries.Manage'),
    render: (u) => <SeriesTab user={u} />,
  },
  {
    slug: 'precizie',
    family: 'documents',
    icon: Ruler,
    label: 'config.tab.precision',
    allowed: (u) => has(u, 'Core.Precision.Manage'),
    render: () => <PrecisionTab />,
  },
  {
    slug: 'tranzactii',
    family: 'documents',
    icon: ArrowRightLeft,
    label: 'config.tab.transactions',
    allowed: (u) => has(u, 'Core.TransactionType.Manage'),
    render: (u) => <TransactionsTab user={u} />,
  },

  {
    slug: 'nomenclatoare',
    family: 'nomenclature',
    icon: BookOpen,
    label: 'config.tab.nomenclatures',
    allowed: (u) => has(u, 'Core.Nomenclature.Manage'),
    render: () => <NomenclaturesTab />,
  },
  {
    slug: 'cursuri',
    family: 'nomenclature',
    icon: ArrowLeftRight,
    label: 'config.tab.rates',
    allowed: (u) => has(u, 'Core.Nomenclature.Manage', 'Core.ExchangeRate.ManageManual'),
    render: (u) => <ExchangeRatesTab user={u} />,
  },
  {
    slug: 'dimensiuni',
    family: 'nomenclature',
    icon: Layers,
    label: 'config.tab.dimensions',
    allowed: (u) => has(u, 'Core.Dimension.Manage'),
    render: (u) => <DimensionsTab user={u} />,
  },
  {
    slug: 'tipuri-adrese',
    family: 'nomenclature',
    icon: MapPin,
    label: 'config.tab.addressTypes',
    allowed: (u) => has(u, 'Core.Company.Manage'),
    render: () => <AddressTypesTab />,
  },
  {
    slug: 'grupe-parteneri',
    family: 'nomenclature',
    icon: Users,
    label: 'config.tab.partnerGroups',
    allowed: (u) => has(u, 'Core.Nomenclature.Manage'),
    render: () => <PartnerGroupsTab />,
  },
  {
    slug: 'proprietati',
    family: 'nomenclature',
    icon: SlidersHorizontal,
    label: 'config.tab.properties',
    allowed: (u) => has(u, 'Core.Property.Manage'),
    render: () => <PropertiesTab />,
  },
  {
    slug: 'liste-valori',
    family: 'nomenclature',
    icon: ListTree,
    label: 'config.tab.valueLists',
    allowed: (u) => has(u, 'Core.ItemFamily.Manage'),
    render: () => <ValueListsTab />,
  },
  {
    slug: 'atribute',
    family: 'nomenclature',
    icon: Shapes,
    label: 'config.tab.attributes',
    allowed: (u) => has(u, 'Core.ItemFamily.Manage'),
    render: () => <AttributeDefinitionsTab />,
  },
  {
    slug: 'sarbatori-legale',
    family: 'nomenclature',
    icon: CalendarDays,
    label: 'config.tab.publicHolidays',
    allowed: (u) => has(u, 'Core.Nomenclature.Manage'),
    render: () => <PublicHolidaysTab canSave />,
  },
  {
    slug: 'dubluri',
    family: 'nomenclature',
    icon: CopyCheck,
    label: 'config.tab.duplicates',
    allowed: (u) => has(u, 'Core.Partner.Manage', 'Core.Item.Manage'),
    render: (u) => <DuplicatesTab user={u} />,
  },

  {
    slug: 'roluri',
    family: 'security',
    icon: ShieldCheck,
    label: 'config.tab.roles',
    allowed: (u) => has(u, 'Core.Role.Manage'),
    render: (u) => <RolesTab user={u} />,
  },
  { slug: 'audit', family: 'security', icon: History, label: 'config.tab.audit', allowed: (u) => has(u, 'Core.Audit.View'), render: () => <AuditTab /> },

  {
    slug: 'finante-trezorerie',
    family: 'finance',
    icon: Landmark,
    label: 'config.tab.treasury',
    allowed: (u) => finance(u, 'Fin.Treasury.Configure', 'Fin.CashLimit.Manage', 'Fin.BankFormat.Manage'),
    render: (u) => <TreasurySettingsTab user={u} />,
  },
  // F3: ratele de referinta BNR (dobanda legala) si importul soldurilor initiale (F3 4.9, 11).
  {
    slug: 'finante-rate-referinta',
    family: 'finance',
    icon: Percent,
    label: 'config.tab.referenceRates',
    allowed: (u) => finance(u, 'Fin.Treasury.Configure'),
    render: () => <ReferenceRatesTab />,
  },
  {
    slug: 'finante-valuta',
    family: 'finance',
    icon: Euro,
    label: 'config.tab.fx',
    allowed: (u) => finance(u, 'Fin.Fx.Settings', 'Fin.Fx.View'),
    render: (u) => <FxSettingsTab canSave={u.permissions.includes('Fin.Fx.Settings')} />,
  },
  // F5: regulile de aprobare a platilor (cf-09), intervalele de intarziere si categoriile de cash-flow (cf-10), alertele (cf-11) si setarile Fin.Forecast.*.
  {
    slug: 'finante-planificare',
    family: 'finance',
    icon: CalendarDays,
    label: 'config.tab.planning',
    allowed: (u) => finance(u, 'Fin.PaymentApprovalRule.Manage', 'Fin.CashFlow.View'),
    render: (u) => <PlanningSettings user={u} />,
  },
  {
    slug: 'finante-solduri-initiale',
    family: 'finance',
    icon: Scale,
    label: 'config.tab.openingBalances',
    allowed: (u) => finance(u, 'Fin.OpeningBalance.Import'),
    render: () => <OpeningBalancesTab />,
  },

  // Vanzari (02.03, V1 3.8, 3.9): grupul apare doar cu modulul licentiat.
  {
    slug: 'vanzari-generale',
    family: 'sales',
    icon: Store,
    label: 'config.tab.salesGeneral',
    allowed: (u) => u.modules.includes('Sales') && has(u, 'Sales.Settings.Manage'),
    render: (u) => <SalesSettingsTab user={u} />,
  },
  {
    slug: 'vanzari-documente',
    family: 'sales',
    icon: FileText,
    label: 'config.tab.salesDocuments',
    allowed: (u) => u.modules.includes('Sales') && has(u, 'Sales.Settings.Manage'),
    render: (u) => <DocumentSettingsTab user={u} />,
  },
  {
    slug: 'vanzari-livrare',
    family: 'sales',
    icon: Truck,
    label: 'config.tab.salesDelivery',
    allowed: (u) => u.modules.includes('Sales') && has(u, 'Sales.Settings.Manage'),
    render: (u) => <DeliverySettingsTab user={u} />,
  },
  {
    slug: 'vanzari-facturare',
    family: 'sales',
    icon: Receipt,
    label: 'config.tab.salesInvoicing',
    allowed: (u) => u.modules.includes('Sales') && has(u, 'Sales.Settings.Manage'),
    render: (u) => <InvoicingSettingsTab user={u} />,
  },
  {
    slug: 'vanzari-preturi',
    family: 'sales',
    icon: Percent,
    label: 'config.tab.salesPrices',
    allowed: (u) => u.modules.includes('Sales') && has(u, 'Sales.Settings.Manage'),
    render: (u) => <PriceSettingsTab user={u} />,
  },
  {
    slug: 'vanzari-retururi',
    family: 'sales',
    icon: Undo2,
    label: 'config.tab.salesReturns',
    allowed: (u) => u.modules.includes('Sales') && has(u, 'Sales.Settings.Manage'),
    render: (u) => <ReturnSettingsTab user={u} />,
  },
  {
    slug: 'vanzari-rapoarte',
    family: 'sales',
    icon: Percent,
    label: 'config.tab.salesReports',
    allowed: (u) => u.modules.includes('Sales') && (has(u, 'Sales.Settings.Manage') || has(u, 'Sales.Commission.Manage')),
    render: (u) => <ReportSettingsTab user={u} />,
  },
  {
    slug: 'vanzari-nomenclatoare',
    family: 'sales',
    icon: ListTree,
    label: 'config.tab.salesNomenclatures',
    allowed: (u) => u.modules.includes('Sales') && has(u, 'Sales.Nomenclature.Manage', 'Core.Nomenclature.Manage'),
    render: (u) => <SalesNomenclaturesTab user={u} />,
  },

  { slug: 'stocuri-generale', family: 'inventory', icon: Boxes, label: 'config.tab.stockGeneral', allowed: inventory, render: () => <StockGeneralTab /> },
  { slug: 'stocuri-documente', family: 'inventory', icon: FileText, label: 'config.tab.stockDocuments', allowed: inventory, render: () => <StockReasonsTab /> },
  { slug: 'stocuri-loturi', family: 'inventory', icon: ScanBarcode, label: 'config.tab.stockLots', allowed: inventory, render: () => <StockLotsTab /> },
  {
    slug: 'stocuri-clienti',
    family: 'inventory',
    icon: UserRound,
    label: 'config.tab.stockCustomers',
    allowed: inventory,
    render: () => <StockCustomersTab />,
  },
  { slug: 'stocuri-inventar', family: 'inventory', icon: ClipboardCheck, label: 'config.tab.stockCount', allowed: inventory, render: () => <StockCountTab /> },
  { slug: 'stocuri-rapoarte', family: 'inventory', icon: BarChart3, label: 'config.tab.stockReports', allowed: inventory, render: () => <StockReportsTab /> },

  // Achizitii (02.04, A1 3.7): grupul apare doar cu modulul licentiat si Purch.Settings.Manage.
  {
    slug: 'achizitii-generale',
    family: 'purchasing',
    icon: ShoppingCart,
    label: 'config.tab.purchaseGeneral',
    allowed: (u) => u.modules.includes('Purchasing') && has(u, 'Purch.Settings.Manage'),
    render: (u) => <PurchaseSettingsTab user={u} />,
  },
  // Performanța și evaluarea furnizorilor (A7 3.3, 3.6): citire cu Purch.Performance.View, modificare cu Purch.Performance.Settings.
  {
    slug: 'achizitii-performanta',
    family: 'purchasing',
    icon: Award,
    label: 'config.tab.purchasePerformance',
    allowed: (u) => u.modules.includes('Purchasing') && has(u, 'Purch.Performance.Settings', 'Purch.Performance.View'),
    render: (u) => <PerformanceSettingsTab user={u} />,
  },

  // Mijloace fixe (02.15, M1 3.11, 3.10; m1-05, m1-06): grupul apare doar cu modulul licentiat.
  {
    slug: 'mijloace-fixe',
    family: 'fixedAssets',
    icon: Building2,
    label: 'config.tab.fixedAssets',
    allowed: (u) => u.modules.includes('FixedAssets') && has(u, 'FixedAssets.Configuration.View'),
    render: (u) => <FixedAssetSettingsTab user={u} />,
  },
  {
    slug: 'mijloace-fixe-nomenclatoare',
    family: 'fixedAssets',
    icon: ListTree,
    label: 'config.tab.fixedAssetNomenclatures',
    allowed: (u) => u.modules.includes('FixedAssets') && has(u, 'FixedAssets.Configuration.View', 'FixedAssets.Nomenclature.Manage'),
    render: (u) => <FixedAssetNomenclaturesTab user={u} />,
  },

  {
    slug: 'setari',
    family: 'system',
    icon: Settings,
    label: 'config.tab.settings',
    allowed: (u) => has(u, 'Core.Settings.Manage'),
    render: () => <SettingsTab />,
  },
  { slug: 'import', family: 'system', icon: Upload, label: 'config.tab.import', allowed: (u) => has(u, 'Core.Import.Run'), render: () => <ImportTab /> },
  // Monitorul de integrari (02.01, 4.5 si 11.1; macheta 07i): mesajele outbox, cu contorul celor esuate in meniu.
  {
    slug: 'integrari',
    family: 'system',
    icon: Cable,
    label: 'config.tab.integrations',
    allowed: (u) => has(u, 'Core.Integration.Monitor'),
    render: () => <OutboxTab />,
    Badge: OutboxBadge,
  },
  {
    slug: 'licenta',
    family: 'system',
    icon: KeyRound,
    label: 'config.tab.license',
    allowed: (u) => has(u, 'Core.License.Manage'),
    render: () => <LicenseTab />,
  },
  // Integrari ANAF (02.14, i1-01): conexiunile OAuth, firmele deservite, setarile; doar cu modulul licentiat.
  {
    slug: 'integrari-anaf',
    family: 'system',
    icon: Landmark,
    label: 'config.tab.anaf',
    allowed: (u) => u.modules.includes('Integrations') && has(u, 'Intg.Connection.View', 'Intg.Connection.Manage'),
    render: (u) => <AnafConnectionsTab user={u} />,
  },
];

/** Normalizare pentru cautare: fara diacritice si fara majuscule („setări” = „SETARI”). */
export const fold = (text: string) => text.normalize('NFD').replace(/\p{M}/gu, '').toLowerCase();
