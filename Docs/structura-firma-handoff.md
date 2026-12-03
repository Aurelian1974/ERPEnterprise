# Handoff: structura juridică a unei firme (sedii, sucursale, puncte de lucru)

> Context pentru Claude Code. Scop: modelarea în SQL Server a **arborelui juridic** al fiecărei societăți
> (sediu social, sucursale, puncte de lucru) și a **statutului fiscal** al fiecărui sediu, conform legislației
> din România valabile în 2026.
>
> **În afara scopului (vine ulterior):** proprietatea între societăți, consolidarea, grupurile fiscale,
> istoricul/evenimentele în timp. Modelul nu trebuie să le blocheze, dar nu le implementăm acum.

---

## 1. Reguli legale necesare

### Juridic (Legea 31/1990, Legea 265/2022)
- **Societatea** (persoana juridică) are CUI și număr ORC proprii.
- **Sediul social** — exact unul pe societate; adresa lui = domiciliul fiscal.
- **Sucursala** — fără personalitate juridică, dar **înmatriculată separat** la ORC din județul unde funcționează, cu **CUI propriu**. Părintele e întotdeauna o societate.
- **Punctul de lucru** (și agenția, reprezentanța) — fără personalitate juridică, doar **mențiune** la ORC. Părintele poate fi o societate sau o sucursală.
- O societate străină (fără CUI românesc) poate avea o sucursală în România, care are CUI românesc.

### Fiscal — sedii secundare plătitoare de salarii (din 01.01.2026)
Pragul a scăzut la **1 salariat** (Legea 245/2025, OPANAF 508/2026, Formular 060). Regulile, aplicate pe fiecare punct de lucru:

| Condiție | Statut fiscal |
|---|---|
| 0 salariați | **Fără CIF** |
| ≥1 salariat, aceeași UAT cu domiciliul fiscal al societății | **Pe CIF-ul societății** |
| ≥1 salariat, altă UAT, singurul sediu cu salariați din acea UAT | **CIF propriu** |
| ≥1 salariat, altă UAT, mai multe sedii cu salariați în aceeași UAT | unul e **sediu desemnat** (CIF propriu), celelalte **pe CIF-ul sediului desemnat** |

- Sectoarele Bucureștiului sunt **UAT-uri distincte** (subdiviziuni administrativ-teritoriale).
- Sucursala are întotdeauna **CUI propriu** (de la ORC).
- **Întrebare deschisă:** pentru un punct de lucru al unei sucursale, „aceeași UAT cu domiciliul fiscal” se raportează la societate sau la sucursală? Nu e clar — modelul trebuie să marcheze cazul ca **„De clarificat”** când cele două variante dau rezultate diferite.

---

## 2. Model de date propus

| Tabel | Câmpuri principale |
|---|---|
| `Uat` | `UatId`, `Denumire`, `Judet`, cod SIRUTA. Sectoarele București = rânduri separate |
| `Location` | `LocationId`, `Adresa`, `UatId` — adresa fizică |
| `LegalEntity` | `LegalEntityId`, `Denumire`, `FormaJuridica` (SRL/SA/GmbH…), `Tara`, `CUI` (NULL pentru străine fără CUI RO), `NrORC` |
| `Establishment` | `EstablishmentId`, `LegalEntityId`, `ParentEstablishmentId` (NULL = direct sub societate), `Tip` (`SediuSocial` / `Sucursala` / `PunctLucru`), `Denumire`, `LocationId`, `NrSalariati`, `CUI` (doar sucursale) |

Reguli de integritate:
- Exact un `SediuSocial` pe societate (index unic filtrat).
- `Sucursala` → `ParentEstablishmentId` NULL (direct sub societate).
- `PunctLucru` → părinte NULL (sub societate) sau o `Sucursala` a aceleiași societăți. Nu sub alt punct de lucru.
- `SediuSocial` → fără părinte.
- **`Location` e separată de `Establishment` (N:M implicit):** mai multe sedii, chiar ale unor societăți diferite, pot fi la aceeași adresă.
- Domiciliul fiscal al societății = `UatId` al locației sediului social (derivat, nu stocat separat).

**Statutul fiscal se calculează**, nu se introduce manual: o funcție/view care aplică tabelul din secțiunea 1. Singurul input manual: care sediu e **sediu desemnat** când există mai multe în aceeași UAT.

Valori posibile: `DomiciliuFiscal`, `CuiPropriu` (sucursală), `CifSocietate`, `CifPropriu`, `SediuDesemnat`, `PeCifSediuDesemnat`, `FaraCif`, `DeClarificat`.

---

## 3. Date de test: structura „Carpatica”

```
Carpatica Holding SA — domiciliu fiscal Brașov
├─ Sediu social — Brașov, str. A nr. 1                (aceeași adresă cu sediul social Soft)
├─ PL Birou — Brașov, 8 sal.
├─ PL Depozit Ghimbav — 0 sal.                        (aceeași adresă cu PL Ghimbav al Logistic)
└─ Sucursala Sibiu — ORC Sibiu, CUI propriu
   ├─ PL Depozit Sibiu — Sibiu, 12 sal.
   └─ PL Cisnădie — 2 sal.

Carpatica Retail SA — domiciliu fiscal Cluj-Napoca
├─ Sediu social — Cluj-Napoca                         ┐ aceeași clădire
├─ Magazin Centru (PL) — Cluj-Napoca, 6 sal.          ┘
├─ Magazin Florești (PL) — 4 sal.
├─ Magazin Sector 1 A (PL) — 9 sal.
├─ Magazin Sector 1 B (PL) — 3 sal.
└─ Magazin Sector 3 (PL) — 7 sal.

Carpatica Distribuție SRL — domiciliu fiscal Sibiu
├─ Sediu social — Sibiu
└─ Sucursala Brașov — ORC Brașov, CUI propriu
   └─ PL Codlea — 1 sal.

Carpatica Logistic SRL — domiciliu fiscal Brașov
├─ Sediu social — Brașov
└─ PL Ghimbav — 15 sal.                               (aceeași adresă cu PL Depozit Ghimbav al Holding)

Carpatica Soft SRL — domiciliu fiscal Brașov
└─ Sediu social — Brașov, str. A nr. 1 (comodat), 3 sal.

Energie Verde SRL — domiciliu fiscal Ghimbav
└─ Sediu social — parc fotovoltaic, 0 sal.

Alpen Invest GmbH — Austria, fără CUI românesc
└─ Sucursala București — Sector 2, CUI RO
```

### Rezultate așteptate (statut fiscal calculat)

| Societate | Sediu | UAT | Sal. | Statut așteptat | Motiv |
|---|---|---|---|---|---|
| Holding | Sediu social | Brașov | — | DomiciliuFiscal | |
| Holding | PL Birou | Brașov | 8 | CifSocietate | aceeași UAT |
| Holding | PL Depozit Ghimbav | Ghimbav | 0 | FaraCif | 0 salariați |
| Holding | Sucursala Sibiu | Sibiu | — | CuiPropriu | sucursală |
| Holding | PL Depozit Sibiu | Sibiu | 12 | **DeClarificat** | altă UAT decât societatea, aceeași cu sucursala |
| Holding | PL Cisnădie | Cisnădie | 2 | CifPropriu | diferită și de societate, și de sucursală |
| Retail | Sediu social | Cluj-Napoca | — | DomiciliuFiscal | |
| Retail | Magazin Centru | Cluj-Napoca | 6 | CifSocietate | aceeași UAT |
| Retail | Magazin Florești | Florești | 4 | CifPropriu | singurul în UAT |
| Retail | Magazin S1 A | București S1 | 9 | SediuDesemnat | două sedii în S1; ales manual |
| Retail | Magazin S1 B | București S1 | 3 | PeCifSediuDesemnat | pe CIF-ul S1 A |
| Retail | Magazin S3 | București S3 | 7 | CifPropriu | S3 ≠ S1 |
| Distribuție | Sediu social | Sibiu | — | DomiciliuFiscal | |
| Distribuție | Sucursala Brașov | Brașov | — | CuiPropriu | sucursală |
| Distribuție | PL Codlea | Codlea | 1 | CifPropriu | diferită și de societate, și de sucursală |
| Logistic | Sediu social | Brașov | — | DomiciliuFiscal | |
| Logistic | PL Ghimbav | Ghimbav | 15 | CifPropriu | singurul în UAT |
| Soft | Sediu social | Brașov | — | DomiciliuFiscal | adresă comună cu Holding |
| Energie Verde | Sediu social | Ghimbav | — | DomiciliuFiscal | |
| Alpen | Sucursala București | București S2 | — | CuiPropriu | sucursală a societății străine |

### Ce testează exemplul
- Sucursală cu puncte de lucru proprii (Holding/Sibiu, Distribuție/Brașov).
- Aceeași adresă folosită de societăți diferite (Ghimbav; str. A nr. 1).
- Sediu social și punct de lucru în aceeași clădire (Retail Cluj).
- Sectoare București ca UAT-uri distincte + sediu desemnat.
- Punct de lucru fără salariați.
- Societate străină fără CUI RO, cu sucursală în România.
- Cazul ambiguu „De clarificat”.

---

## 4. Livrabile cerute
1. DDL T-SQL pentru tabelele din secțiunea 2, cu constrângerile de integritate.
2. Funcție/view pentru statutul fiscal calculat.
3. Script de date pentru structura Carpatica.
4. Interogare de verificare: rezultatul view-ului comparat cu tabelul „Rezultate așteptate”.
5. Interogare care afișează arborele (CTE recursiv: societate → sediu → sub-sediu).
