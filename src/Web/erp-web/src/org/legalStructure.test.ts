import { describe, expect, it } from 'vitest';
import { buildLegalStructure, nodeLine, type LegalNode } from './legalStructure';
import type { OrgTree } from './orgTree';

// Structura „Carpatica” (structura-firma-handoff_v1 §3), cu statusurile fiscale pe care le calculeaza serverul.
const rv = 'AAAAAAAAB9E=';
const company = (id: number, name: string, city: string, siruta: number, address = 'Str. Principală 1') => ({
  id,
  groupId: null,
  code: `C${id}`,
  name,
  fiscalCode: `${id}000`,
  vatPayer: true,
  isActive: true,
  address,
  city,
  citySirutaCode: siruta,
  countryCode: 'RO',
});
const branch = (
  id: number,
  companyId: number,
  name: string,
  city: string,
  siruta: number,
  employeeCount: number,
  extra: Partial<OrgTree['branches'][number]> = {},
) => ({
  id,
  companyId,
  code: `B${id}`,
  name,
  address: `Str. ${name}`,
  city,
  citySirutaCode: siruta,
  countyCode: 'BV',
  countryCode: 'RO',
  postalCode: null,
  isActive: true,
  rowVersion: rv,
  phone: null,
  email: null,
  branchKind: 2,
  parentBranchId: null,
  fiscalCode: null,
  tradeRegisterNo: null,
  employeeCount,
  isDesignatedSeat: false,
  ...extra,
});
const share = (id: number, heldCompanyId: number, heldCompanyName: string, holderCompanyId: number | null, holderName: string, capitalPercent: string) => ({
  id,
  heldCompanyId,
  heldCompanyName,
  holderCompanyId,
  holderName,
  externalHolderCountryCode: holderCompanyId === null ? 'AT' : null,
  externalHolderFiscalCode: null,
  capitalPercent,
  rowVersion: rv,
});
const status = (branchId: number, value: number, cifBranchId: number | null, extra: Partial<OrgTree['fiscalStatuses'][number]> = {}) => ({
  branchId,
  status: value,
  cifBranchId,
  uatSirutaCode: null,
  companyVariantStatus: null,
  branchVariantStatus: null,
  newSince: null,
  ...extra,
});

const tree: OrgTree = {
  groups: [],
  companies: [
    company(1, 'Carpatica Holding SA', 'Brașov', 40205, 'Str. A nr. 1'),
    company(2, 'Carpatica Distribuție SRL', 'Sibiu', 143469),
    company(3, 'Carpatica Logistic SRL', 'Brașov', 40205),
    company(4, 'Carpatica Soft SRL', 'Brașov', 40205, 'str. A, nr. 1'),
    company(5, 'Carpatica Retail SA', 'Cluj-Napoca', 54984),
    company(6, 'Energie Verde SRL', 'Ghimbav', 40223),
  ],
  branches: [
    branch(10, 1, 'PL Birou', 'Brașov', 40205, 8),
    { ...branch(11, 1, 'PL Depozit Ghimbav', 'Ghimbav', 40223, 0), address: 'Depozit' },
    branch(12, 1, 'Sucursala Sibiu', 'Sibiu', 143469, 0, { branchKind: 1, fiscalCode: '12', tradeRegisterNo: 'J32/100/2020' }),
    branch(13, 1, 'PL Depozit Sibiu', 'Sibiu', 143469, 12, { parentBranchId: 12 }),
    branch(14, 1, 'PL Cisnădie', 'Cisnădie', 143744, 2, { parentBranchId: 12 }),
    branch(20, 2, 'Sucursala Brașov', 'Brașov', 40205, 0, { branchKind: 1, fiscalCode: '20', tradeRegisterNo: 'J08/200/2020' }),
    branch(21, 2, 'PL Codlea', 'Codlea', 40250, 1, { parentBranchId: 20 }),
    { ...branch(30, 3, 'PL Ghimbav', 'Ghimbav', 40223, 15), address: 'Depozit' },
    branch(50, 5, 'Magazin Centru', 'Cluj-Napoca', 54984, 6),
    branch(51, 5, 'Magazin Florești', 'Florești', 57715, 4),
    branch(52, 5, 'Magazin Sector 1 A', 'Sectorul 1', 179141, 9, { isDesignatedSeat: true }),
    branch(53, 5, 'Magazin Sector 1 B', 'Sectorul 1', 179141, 3),
    branch(54, 5, 'Magazin Sector 3', 'Sectorul 3', 179169, 7),
  ],
  locations: [],
  contacts: [],
  shareholdings: [
    share(1, 2, 'Carpatica Distribuție SRL', 1, 'Carpatica Holding SA', '100.00'),
    share(2, 5, 'Carpatica Retail SA', 1, 'Carpatica Holding SA', '70.00'),
    share(3, 5, 'Carpatica Retail SA', null, 'Alpen Invest GmbH', '30.00'),
    share(4, 6, 'Energie Verde SRL', 1, 'Carpatica Holding SA', '50.00'),
    share(5, 3, 'Carpatica Logistic SRL', 2, 'Carpatica Distribuție SRL', '60.00'),
    share(6, 3, 'Carpatica Logistic SRL', 5, 'Carpatica Retail SA', '40.00'),
    share(7, 4, 'Carpatica Soft SRL', 2, 'Carpatica Distribuție SRL', '100.00'),
  ],
  fiscalStatuses: [
    status(10, 3, null),
    status(11, 2, null),
    status(12, 1, 12),
    status(13, 9, null, { companyVariantStatus: 5, branchVariantStatus: 4 }),
    status(14, 5, 14, { newSince: '2026-01-01' }),
    status(20, 1, 20),
    status(21, 5, 21, { newSince: '2026-01-01' }),
    status(30, 5, 30),
    status(50, 3, null),
    status(51, 5, 51, { newSince: '2026-01-01' }),
    status(52, 6, 52),
    status(53, 7, 52),
    status(54, 5, 54),
  ],
};

/** Arborele ca text indentat: eticheta, apoi „→ status” si notele intre paranteze. */
function render(nodes: readonly LegalNode[], depth = 0): string[] {
  return nodes.flatMap((n) => [
    '  '.repeat(depth) + nodeLine(n),
    ...(n.status === undefined ? [] : ['  '.repeat(depth + 1) + `→ ${n.status}`]),
    ...n.notes.map((note) => '  '.repeat(depth + 1) + `(${note})`),
    ...render(n.children, depth + 1),
  ]);
}

describe('structura juridică', () => {
  it('etichetează fiecare nod cu ce este și cui îi aparține, ca în structura Carpatica', () => {
    expect(render(buildLegalStructure(tree, 1))).toEqual([
      '[SOCIETATE-MAMĂ] Carpatica Holding SA — CUI propriu, domiciliu fiscal Brașov',
      '  [SEDIU SOCIAL al Carpatica Holding SA] Str. A nr. 1, Brașov',
      '    → domiciliu fiscal Carpatica Holding SA',
      '    (aceeași adresă cu SEDIUL SOCIAL al Carpatica Soft SRL)',
      '  [PUNCT DE LUCRU al Carpatica Holding SA] PL Birou — Brașov, 8 sal.',
      '    → pe CIF-ul Carpatica Holding SA (aceeași UAT cu domiciliul fiscal)',
      '  [PUNCT DE LUCRU al Carpatica Holding SA] PL Depozit Ghimbav — Ghimbav, 0 sal.',
      '    → fără CIF (0 salariați)',
      '    (aceeași adresă cu PUNCTUL DE LUCRU PL Ghimbav al Carpatica Logistic SRL)',
      '  [SUCURSALĂ a Carpatica Holding SA] Sucursala Sibiu — Sibiu — ORC J32/100/2020',
      '    → CUI propriu al Sucursala Sibiu',
      '    [PUNCT DE LUCRU al Sucursala Sibiu — Carpatica Holding SA] PL Cisnădie — Cisnădie, 2 sal.',
      '      → CIF propriu al PL Cisnădie (din 2026)',
      '    [PUNCT DE LUCRU al Sucursala Sibiu — Carpatica Holding SA] PL Depozit Sibiu — Sibiu, 12 sal.',
      '      → DE CLARIFICAT (față de Carpatica Holding SA: CIF propriu; față de Sucursala Sibiu: pe CIF-ul sucursalei)',
      '  [FILIALĂ a Carpatica Holding SA, 100%] Carpatica Distribuție SRL — CUI propriu, domiciliu fiscal Sibiu',
      '    [SEDIU SOCIAL al Carpatica Distribuție SRL] Str. Principală 1, Sibiu',
      '      → domiciliu fiscal Carpatica Distribuție SRL',
      '    [SUCURSALĂ a Carpatica Distribuție SRL] Sucursala Brașov — Brașov — ORC J08/200/2020',
      '      → CUI propriu al Sucursala Brașov',
      '      [PUNCT DE LUCRU al Sucursala Brașov — Carpatica Distribuție SRL] PL Codlea — Codlea, 1 sal.',
      '        → CIF propriu al PL Codlea (din 2026)',
      '    [FILIALĂ a Carpatica Distribuție SRL, 100%] Carpatica Soft SRL — CUI propriu, domiciliu fiscal Brașov',
      '      [SEDIU SOCIAL al Carpatica Soft SRL] str. A, nr. 1, Brașov',
      '        → domiciliu fiscal Carpatica Soft SRL',
      '        (aceeași adresă cu SEDIUL SOCIAL al Carpatica Holding SA)',
      '    [FILIALĂ a Carpatica Distribuție SRL, 60%] Carpatica Logistic SRL — CUI propriu, domiciliu fiscal Brașov',
      '      [SEDIU SOCIAL al Carpatica Logistic SRL] Str. Principală 1, Brașov',
      '        → domiciliu fiscal Carpatica Logistic SRL',
      '      [PUNCT DE LUCRU al Carpatica Logistic SRL] PL Ghimbav — Ghimbav, 15 sal.',
      '        → CIF propriu al PL Ghimbav',
      '        (aceeași adresă cu PUNCTUL DE LUCRU PL Depozit Ghimbav al Carpatica Holding SA)',
      '  [FILIALĂ a Carpatica Holding SA, 70%] Carpatica Retail SA — CUI propriu, domiciliu fiscal Cluj-Napoca',
      '    [SEDIU SOCIAL al Carpatica Retail SA] Str. Principală 1, Cluj-Napoca',
      '      → domiciliu fiscal Carpatica Retail SA',
      '    [PUNCT DE LUCRU al Carpatica Retail SA] Magazin Centru — Cluj-Napoca, 6 sal.',
      '      → pe CIF-ul Carpatica Retail SA (aceeași UAT cu domiciliul fiscal)',
      '    [PUNCT DE LUCRU al Carpatica Retail SA] Magazin Florești — Florești, 4 sal.',
      '      → CIF propriu al Magazin Florești (din 2026)',
      '    [PUNCT DE LUCRU al Carpatica Retail SA] Magazin Sector 1 A — Sectorul 1, 9 sal.',
      '      → SEDIU DESEMNAT pentru Sectorul 1, CIF propriu al Magazin Sector 1 A',
      '    [PUNCT DE LUCRU al Carpatica Retail SA] Magazin Sector 1 B — Sectorul 1, 3 sal.',
      '      → pe CIF-ul Magazin Sector 1 A (sediu desemnat)',
      '    [PUNCT DE LUCRU al Carpatica Retail SA] Magazin Sector 3 — Sectorul 3, 7 sal.',
      '      → CIF propriu al Magazin Sector 3',
      '    [PARTICIPAȚIE 40% a Carpatica Retail SA în] Carpatica Logistic SRL',
      '      (nu e filială a Carpatica Retail SA; Carpatica Logistic SRL e FILIALĂ a Carpatica Distribuție SRL (60%))',
      '  [PARTICIPAȚIE 50% a Carpatica Holding SA în] Energie Verde SRL — CUI propriu, domiciliu fiscal Ghimbav',
      '    (nu e filială: 50% nu înseamnă control (filiala cere peste 50%))',
      '    [SEDIU SOCIAL al Energie Verde SRL] Str. Principală 1, Ghimbav',
      '      → domiciliu fiscal Energie Verde SRL',
      '[SOCIETATE DIN AFARA GRUPULUI] Alpen Invest GmbH — AT',
      '  [PARTICIPAȚIE 30% a Alpen Invest GmbH în] Carpatica Retail SA',
      '    (Carpatica Retail SA rămâne FILIALĂ a Carpatica Holding SA (70%))',
    ]);
  });

  it('o filială deschisă singură își arată firma-mamă în etichetă', () => {
    const [root] = buildLegalStructure(tree, 3);
    expect(root === undefined ? '' : nodeLine(root)).toBe(
      '[FILIALĂ a Carpatica Distribuție SRL, 60%] Carpatica Logistic SRL — CUI propriu, domiciliu fiscal Brașov',
    );
  });
});
