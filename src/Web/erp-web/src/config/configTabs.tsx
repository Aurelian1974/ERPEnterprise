import type { ReactNode } from 'react';
import {
  ArrowLeftRight, BookOpen, CopyCheck, Euro, Hash, History, KeyRound, Landmark, Layers, MapPin, Percent, Ruler, Scale, Settings,
  Shapes, ShieldCheck, SlidersHorizontal, Upload, Users, type LucideIcon,
} from 'lucide-react';
import type { CurrentUser } from '../api/session';
import { AuditTab } from '../audit/AuditTab';
import { DimensionsTab } from '../dimensions/DimensionsTab';
import { FxSettingsTab } from '../finance/FxSettingsTab';
import { OpeningBalancesTab } from '../finance/OpeningBalancesTab';
import { ReferenceRatesTab } from '../finance/ReferenceRatesTab';
import { TreasurySettingsTab } from '../finance/TreasurySettingsTab';
import type { TextKey } from '../i18n';
import { PrecisionTab } from '../precision/PrecisionTab';
import { ExchangeRatesTab } from '../rates/ExchangeRatesTab';
import { RolesTab } from '../roles/RolesTab';
import { AddressTypesTab } from './AddressTypesTab';
import { AttributesTab } from './AttributesTab';
import { DuplicatesTab } from './DuplicatesTab';
import { ImportTab } from './ImportTab';
import { LicenseTab } from './LicenseTab';
import { NomenclaturesTab } from './NomenclaturesTab';
import { PartnerGroupsTab } from './PartnerGroupsTab';
import { PropertiesTab } from './PropertiesTab';
import { SeriesTab } from './SeriesTab';
import { SettingsTab } from './SettingsTab';

/** Familiile din Administrare › Configurare (02.01, 11.1), in ordinea din meniul ecranului. */
export const CONFIG_FAMILIES = ['documents', 'nomenclature', 'security', 'finance', 'system'] as const;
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
}

const has = (user: CurrentUser, ...permissions: readonly string[]) => permissions.some((p) => user.permissions.includes(p));
// Finante (02.02, F1): familia apare doar cu modulul licentiat.
const finance = (user: CurrentUser, ...permissions: readonly string[]) => user.modules.includes('Finance') && has(user, ...permissions);

export const CONFIG_TABS: readonly ConfigTab[] = [
  { slug: 'serii', family: 'documents', icon: Hash, label: 'config.tab.series', allowed: (u) => has(u, 'Core.NumberSeries.Manage'), render: (u) => <SeriesTab user={u} /> },
  { slug: 'precizie', family: 'documents', icon: Ruler, label: 'config.tab.precision', allowed: (u) => has(u, 'Core.Precision.Manage'), render: () => <PrecisionTab /> },

  { slug: 'nomenclatoare', family: 'nomenclature', icon: BookOpen, label: 'config.tab.nomenclatures', allowed: (u) => has(u, 'Core.Nomenclature.Manage'), render: () => <NomenclaturesTab /> },
  { slug: 'cursuri', family: 'nomenclature', icon: ArrowLeftRight, label: 'config.tab.rates', allowed: (u) => has(u, 'Core.Nomenclature.Manage', 'Core.ExchangeRate.ManageManual'), render: (u) => <ExchangeRatesTab user={u} /> },
  { slug: 'dimensiuni', family: 'nomenclature', icon: Layers, label: 'config.tab.dimensions', allowed: (u) => has(u, 'Core.Dimension.Manage'), render: (u) => <DimensionsTab user={u} /> },
  { slug: 'tipuri-adrese', family: 'nomenclature', icon: MapPin, label: 'config.tab.addressTypes', allowed: (u) => has(u, 'Core.Company.Manage'), render: () => <AddressTypesTab /> },
  { slug: 'grupe-parteneri', family: 'nomenclature', icon: Users, label: 'config.tab.partnerGroups', allowed: (u) => has(u, 'Core.Nomenclature.Manage'), render: () => <PartnerGroupsTab /> },
  { slug: 'proprietati', family: 'nomenclature', icon: SlidersHorizontal, label: 'config.tab.properties', allowed: (u) => has(u, 'Core.Property.Manage'), render: () => <PropertiesTab /> },
  { slug: 'atribute', family: 'nomenclature', icon: Shapes, label: 'config.tab.attributes', allowed: (u) => has(u, 'Core.Nomenclature.Manage'), render: () => <AttributesTab /> },
  { slug: 'dubluri', family: 'nomenclature', icon: CopyCheck, label: 'config.tab.duplicates', allowed: (u) => has(u, 'Core.Partner.Manage', 'Core.Item.Manage'), render: (u) => <DuplicatesTab user={u} /> },

  { slug: 'roluri', family: 'security', icon: ShieldCheck, label: 'config.tab.roles', allowed: (u) => has(u, 'Core.Role.Manage'), render: (u) => <RolesTab user={u} /> },
  { slug: 'audit', family: 'security', icon: History, label: 'config.tab.audit', allowed: (u) => has(u, 'Core.Audit.View'), render: () => <AuditTab /> },

  { slug: 'finante-trezorerie', family: 'finance', icon: Landmark, label: 'config.tab.treasury',
    allowed: (u) => finance(u, 'Fin.Treasury.Configure', 'Fin.CashLimit.Manage', 'Fin.BankFormat.Manage'), render: (u) => <TreasurySettingsTab user={u} /> },
  // F3: ratele de referinta BNR (dobanda legala) si importul soldurilor initiale (F3 4.9, 11).
  { slug: 'finante-rate-referinta', family: 'finance', icon: Percent, label: 'config.tab.referenceRates', allowed: (u) => finance(u, 'Fin.Treasury.Configure'), render: () => <ReferenceRatesTab /> },
  { slug: 'finante-valuta', family: 'finance', icon: Euro, label: 'config.tab.fx', allowed: (u) => finance(u, 'Fin.Fx.Settings', 'Fin.Fx.View'),
    render: (u) => <FxSettingsTab canSave={u.permissions.includes('Fin.Fx.Settings')} /> },
  { slug: 'finante-solduri-initiale', family: 'finance', icon: Scale, label: 'config.tab.openingBalances', allowed: (u) => finance(u, 'Fin.OpeningBalance.Import'), render: () => <OpeningBalancesTab /> },

  { slug: 'setari', family: 'system', icon: Settings, label: 'config.tab.settings', allowed: (u) => has(u, 'Core.Settings.Manage'), render: () => <SettingsTab /> },
  { slug: 'import', family: 'system', icon: Upload, label: 'config.tab.import', allowed: (u) => has(u, 'Core.Import.Run'), render: () => <ImportTab /> },
  { slug: 'licenta', family: 'system', icon: KeyRound, label: 'config.tab.license', allowed: (u) => has(u, 'Core.License.Manage'), render: () => <LicenseTab /> },
];

/** Normalizare pentru cautare: fara diacritice si fara majuscule („setări” = „SETARI”). */
export const fold = (text: string) => text.normalize('NFD').replace(/\p{M}/gu, '').toLowerCase();
