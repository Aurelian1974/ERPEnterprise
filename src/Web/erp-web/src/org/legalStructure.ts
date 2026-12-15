import { t } from '../i18n';
import type { OrgTree } from './orgTree';

type Company = OrgTree['companies'][number];
type Branch = OrgTree['branches'][number];
type Shareholding = OrgTree['shareholdings'][number];
type FiscalStatus = OrgTree['fiscalStatuses'][number];

/**
 * Un nod al structurii juridice (02.01, 3.1.1): eticheta spune explicit ce este nodul si cui ii apartine (tag + nume), statusul
 * fiscal numeste CIF-ul folosit, iar notele explica relatiile (adrese comune, de ce o participatie nu e filiala).
 */
export interface LegalNode {
  readonly key: string;
  readonly tag: string;
  readonly name: string;
  readonly detail: string | undefined;
  readonly status: string | undefined;
  /** Statusul cere o actiune (de clarificat, lipseste sediul desemnat, UAT nedeterminat). */
  readonly warning: boolean;
  readonly notes: readonly string[];
  readonly children: readonly LegalNode[];
}

/** Filiala = detinere de catre o firma din instalare peste 50% (control); participatia pana la 50% nu e filiala. */
export const percentValue = (s: Pick<Shareholding, 'capitalPercent'>) => Number(s.capitalPercent);
const isControl = (s: Shareholding) => s.holderCompanyId !== null && percentValue(s) > 50;
const percentText = (s: Shareholding) => percentValue(s).toLocaleString('ro-RO', { maximumFractionDigits: 2 });

/** Firma-mama: detinatorul din instalare cu peste 50% (cel mult unul, suma participatiilor e cel mult 100%). */
export function controllingHolder(tree: OrgTree, companyId: number): Shareholding | undefined {
  return tree.shareholdings.find((s) => s.heldCompanyId === companyId && isControl(s));
}

const normalizeAddress = (text: string) =>
  text
    .normalize('NFD')
    .replace(/\p{Diacritic}/gu, '')
    .toLocaleUpperCase('ro-RO')
    .replace(/[^A-Z0-9]/g, '');

/** Cheia adresei fizice: localitatea (codul SIRUTA sau numele) si adresa fara majuscule, diacritice, spatii si punctuatie. */
export const addressKey = (address: string, city: string, citySirutaCode: number | null) =>
  `${citySirutaCode ?? normalizeAddress(city)}|${normalizeAddress(address)}`;

interface Place {
  readonly key: string;
  readonly id: string;
  readonly text: string;
}

/** Toate sediile cu adresa (sediile sociale si sediile secundare active), pentru notele „aceeasi adresa cu ...”. */
function places(tree: OrgTree): Map<string, Place[]> {
  const companyName = new Map(tree.companies.map((c) => [c.id, c.name]));
  const all: Place[] = [
    ...tree.companies.map((c) => ({ key: addressKey(c.address, c.city, c.citySirutaCode), id: `c-${c.id}`, text: t('legal.same.seat', { company: c.name }) })),
    ...tree.branches
      .filter((b) => b.isActive)
      .map((b) => ({
        key: addressKey(b.address, b.city, b.citySirutaCode),
        id: `b-${b.id}`,
        text: t(b.branchKind === 1 ? 'legal.same.subsidiary' : 'legal.same.workPoint', { name: b.name, company: companyName.get(b.companyId) ?? '' }),
      })),
  ];
  const byKey = new Map<string, Place[]>();
  for (const place of all) {
    byKey.set(place.key, [...(byKey.get(place.key) ?? []), place]);
  }
  return byKey;
}

function sameAddressNotes(byKey: Map<string, Place[]>, key: string, id: string): string[] {
  return (byKey.get(key) ?? []).filter((p) => p.id !== id).map((p) => t('legal.sameAddress', { other: p.text }));
}

const shortVariant = (status: number | null) => (status === null ? '' : t(`legal.variant.${status}` as 'legal.variant.3'));

/** Textul statusului fiscal, cu numele explicit al CIF-ului folosit (al firmei, al sucursalei, al sediului desemnat sau propriu). */
export function fiscalStatusText(status: FiscalStatus, branch: Branch, company: Company, branches: ReadonlyMap<number, Branch>): string {
  const cifName = status.cifBranchId === null ? '' : (branches.get(status.cifBranchId)?.name ?? '');
  const parent = branch.parentBranchId === null ? undefined : branches.get(branch.parentBranchId);
  const newSince = status.newSince === null ? '' : t('legal.newSince', { year: status.newSince.slice(0, 4) });
  switch (status.status) {
    case 1:
      return t('legal.status.1', { name: branch.name });
    case 2:
      return branch.employeeCount === 0 ? t('legal.status.2zero') : t('legal.status.2', { count: branch.employeeCount });
    case 3:
      return t('legal.status.3', { company: company.name });
    case 4:
      return t('legal.status.4', { name: cifName });
    case 5:
      return t('legal.status.5', { name: cifName }) + newSince;
    case 6:
      return t('legal.status.6', { city: branch.city, name: cifName }) + newSince;
    case 7:
      return t('legal.status.7', { name: cifName });
    case 8:
      return t('legal.status.8', { city: branch.city });
    case 9:
      return t('legal.status.9', {
        company: company.name,
        parent: parent?.name ?? '',
        a: shortVariant(status.companyVariantStatus),
        b: shortVariant(status.branchVariantStatus),
      });
    default:
      return t('legal.status.10');
  }
}

const employees = (b: Branch) => t('legal.employees', { count: b.employeeCount });

/**
 * Structura juridica a firmei, cu firma ca radacina: sediul social, punctele de lucru directe, sucursalele cu punctele lor,
 * filialele (recursiv, cu structura lor) si participatiile de cel mult 50%. Urmeaza, ca radacini separate, societatile din afara
 * grupului care detin parti din firmele afisate (doar daca firma afisata nu are firma-mama in instalare, ca sa nu se repete).
 */
export function buildLegalStructure(tree: OrgTree, companyId: number): LegalNode[] {
  const company = tree.companies.find((c) => c.id === companyId);
  if (company === undefined) {
    return [];
  }
  const byKey = places(tree);
  const branches = new Map(tree.branches.map((b) => [b.id, b]));
  const statuses = new Map(tree.fiscalStatuses.map((s) => [s.branchId, s]));
  const shown = new Set<number>();

  const branchNode = (b: Branch, c: Company): LegalNode => {
    const parent = b.parentBranchId === null ? undefined : branches.get(b.parentBranchId);
    const status = statuses.get(b.id);
    const tag =
      b.branchKind === 1
        ? t('legal.tag.subsidiary', { company: c.name })
        : parent === undefined
          ? t('legal.tag.workPoint', { company: c.name })
          : t('legal.tag.subsidiaryWorkPoint', { parent: parent.name, company: c.name });
    const detail =
      b.branchKind === 1
        ? [b.city, b.tradeRegisterNo === null ? undefined : t('legal.tradeRegister', { no: b.tradeRegisterNo })].filter(Boolean).join(' — ')
        : `${b.city}, ${employees(b)}`;
    const children =
      b.branchKind === 1
        ? tree.branches
            .filter((p) => p.isActive && p.parentBranchId === b.id)
            .sort(byName)
            .map((p) => branchNode(p, c))
        : [];
    return {
      key: `b-${b.id}`,
      tag,
      name: b.name,
      detail,
      status: status === undefined ? undefined : fiscalStatusText(status, b, c, branches),
      warning: status !== undefined && status.status >= 8,
      notes: sameAddressNotes(byKey, addressKey(b.address, b.city, b.citySirutaCode), `b-${b.id}`),
      children,
    };
  };

  const companyChildren = (c: Company): LegalNode[] => {
    const seat: LegalNode = {
      key: `s-${c.id}`,
      tag: t('legal.tag.seat', { company: c.name }),
      name: [c.address, c.city].filter((x) => x !== '').join(', '),
      detail: undefined,
      status: t('legal.status.seat', { company: c.name }),
      warning: false,
      notes: sameAddressNotes(byKey, addressKey(c.address, c.city, c.citySirutaCode), `c-${c.id}`),
      children: [],
    };
    const own = tree.branches.filter((b) => b.isActive && b.companyId === c.id && b.parentBranchId === null);
    const workPoints = own
      .filter((b) => b.branchKind === 2)
      .sort(byName)
      .map((b) => branchNode(b, c));
    const subsidiaryBranches = own
      .filter((b) => b.branchKind === 1)
      .sort(byName)
      .map((b) => branchNode(b, c));
    const held = tree.shareholdings
      .filter((s) => s.holderCompanyId === c.id)
      .sort((a, b) => percentValue(b) - percentValue(a) || a.heldCompanyName.localeCompare(b.heldCompanyName, 'ro'));
    const subsidiaries = held
      .filter(isControl)
      .map((s) => companyNode(s.heldCompanyId, s.heldCompanyName, t('legal.tag.subsidiaryCompany', { mother: c.name, percent: percentText(s) })));
    const participations = held.filter((s) => !isControl(s)).map((s) => participationNode(s, c.name));
    return [seat, ...workPoints, ...subsidiaryBranches, ...subsidiaries, ...participations];
  };

  const companyHeader = (c: Company) => t('legal.companyDetail', { city: c.city });

  function companyNode(id: number, name: string, tag: string): LegalNode {
    const c = tree.companies.find((x) => x.id === id);
    if (c === undefined || shown.has(id)) {
      return { key: `c-${id}`, tag, name, detail: undefined, status: undefined, warning: false, notes: [], children: [] };
    }
    shown.add(id);
    return { key: `c-${id}`, tag, name: c.name, detail: companyHeader(c), status: undefined, warning: false, notes: [], children: companyChildren(c) };
  }

  function participationNode(s: Shareholding, holderName: string): LegalNode {
    const mother = controllingHolder(tree, s.heldCompanyId);
    const notes =
      mother === undefined
        ? [t('legal.notSubsidiary', { percent: percentText(s) })]
        : [t('legal.notSubsidiaryOf', { holder: holderName, held: s.heldCompanyName, mother: mother.holderName, percent: percentText(mother) })];
    // Firma detinuta fara firma-mama in instalare isi arata aici structura (altfel apare sub firma-mama).
    const node = mother === undefined ? companyNode(s.heldCompanyId, s.heldCompanyName, '') : undefined;
    return {
      key: `p-${s.id}`,
      tag: t('legal.tag.participation', { percent: percentText(s), holder: holderName }),
      name: s.heldCompanyName,
      detail: node?.detail,
      status: undefined,
      warning: false,
      notes,
      children: node?.children ?? [],
    };
  }

  const mother = controllingHolder(tree, companyId);
  const rootTag = mother === undefined ? t('legal.tag.mother') : t('legal.tag.subsidiaryCompany', { mother: mother.holderName, percent: percentText(mother) });
  const root = companyNode(companyId, company.name, rootTag);

  // Societatile din afara grupului care detin parti din firmele afisate.
  const external = tree.shareholdings.filter((s) => s.holderCompanyId === null && shown.has(s.heldCompanyId));
  const outside = [...new Set(external.map((s) => s.holderName))]
    .sort((a, b) => a.localeCompare(b, 'ro'))
    .map((holder): LegalNode => {
      const own = external.filter((s) => s.holderName === holder);
      const country = own[0]?.externalHolderCountryCode ?? '';
      return {
        key: `x-${holder}`,
        tag: t('legal.tag.outside'),
        name: holder,
        detail: country,
        status: undefined,
        warning: false,
        notes: [],
        children: own.map((s) => {
          const heldMother = controllingHolder(tree, s.heldCompanyId);
          return {
            key: `p-${s.id}`,
            tag: t('legal.tag.participation', { percent: percentText(s), holder }),
            name: s.heldCompanyName,
            detail: undefined,
            status: undefined,
            warning: false,
            notes:
              heldMother === undefined
                ? []
                : [t('legal.remainsSubsidiary', { held: s.heldCompanyName, mother: heldMother.holderName, percent: percentText(heldMother) })],
            children: [],
          };
        }),
      };
    });
  return [root, ...outside];
}

const byName = (a: Branch, b: Branch) => a.name.localeCompare(b.name, 'ro');

/** Eticheta intr-un singur rand (tag + nume + detaliu), ca in documentul structurii. */
export const nodeLine = (n: LegalNode) => `${n.tag === '' ? '' : `${n.tag} `}${n.name}${n.detail === undefined || n.detail === '' ? '' : ` — ${n.detail}`}`;
