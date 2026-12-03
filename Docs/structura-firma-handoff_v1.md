# Handoff: structura juridică a unei firme (societăți, filiale, sedii, sucursale, puncte de lucru)

> Context pentru Claude Code. Scop: modelarea în SQL Server a **arborelui juridic** al fiecărei societăți
> (sediu social, sucursale, puncte de lucru), a **relației societate-mamă → filiale** și a **statutului fiscal**
> al fiecărui sediu, conform legislației din România valabile în 2026.
>
> **În afara scopului (vine ulterior):** consolidarea, interesul economic indirect, drepturi de vot diferite
> de capital, participații încrucișate, grupurile fiscale, istoricul/evenimentele în timp.
> Modelul nu trebuie să le blocheze, dar nu le implementăm acum.

---

## 1. Reguli legale necesare

### Juridic (Legea 31/1990, Legea 265/2022)
- **Societatea** (persoana juridică) are CUI și număr ORC proprii.
- **Sediul social** — exact unul pe societate; adresa lui = domiciliul fiscal.
- **Sucursala** — fără personalitate juridică, dar **înmatriculată separat** la ORC din județul unde funcționează, cu **CUI propriu**. Aparține întotdeauna direct unei societăți.
- **Punctul de lucru** (și agenția, reprezentanța) — fără personalitate juridică, doar **mențiune** la ORC. Aparține unei societăți sau unei sucursale a acesteia.
- O societate străină (fără CUI românesc) poate avea o sucursală în România, care are CUI românesc.

### Filiala
- **Filiala** este o **societate distinctă**, cu personalitate juridică, CUI, ORC, sediu social, sucursale și puncte de lucru **proprii** — aceeași structură ca a societății-mamă.
- Legătura mamă → filială **nu** e o legătură de tip „sediu”. E o legătură de **participație** (mama este asociat/acționar în filială).
- Regulă de lucru în model: **filială = societate în care altă societate deține peste 50%** (control). Consecință: o societate are **cel mult o societate-mamă**, deci arborele de filiale e un arbore adevărat.
- O participație de ≤50% se înregistrează, dar **nu** face din societatea deținută o filială.
- O filială poate avea la rândul ei filiale.

### Fiscal — sedii secundare plătitoare de salarii (din 01.01.2026)
Pragul a scăzut la **1 salariat** (Legea 245/2025, OPANAF 508/2026, Formular 060). Regulile, aplicate pe fiecare punct de lucru:

| Condiție | Statut fiscal |
|---|---|
| 0 salariați | **Fără CIF** |
| ≥1 salariat, aceeași UAT cu domiciliul fiscal al societății | **Pe CIF-ul societății** |
| ≥1 salariat, altă UAT, singurul sediu cu salariați din acea UAT | **CIF propriu** |
| ≥1 salariat, altă UAT, mai multe sedii cu salariați în aceeași UAT | unul e **sediu desemnat** (CIF propriu), celelalte **pe CIF-ul sediului desemnat** |

- Sectoarele Bucureștiului sunt **UAT-uri distincte**.
- Sucursala are întotdeauna **CUI propriu** (de la ORC).
- **Întrebare deschisă:** pentru un punct de lucru al unei sucursale, „aceeași UAT cu domiciliul fiscal” se raportează la societate sau la sucursală? Nu e clar — modelul marchează **„De clarificat”** când cele două variante dau rezultate diferite.

---

## 2. Model de date propus

| Tabel | Câmpuri principale |
|---|---|
| `Uat` | `UatId`, `Denumire`, `Judet`, cod SIRUTA. Sectoarele București = rânduri separate |
| `Location` | `LocationId`, `Adresa`, `UatId` — adresa fizică |
| `LegalEntity` | `LegalEntityId`, `Denumire`, `FormaJuridica` (SRL/SA/GmbH…), `Tara`, `CUI` (NULL pentru străine fără CUI RO), `NrORC` |
| `Establishment` | `EstablishmentId`, `LegalEntityId`, `ParentEstablishmentId` (NULL = direct sub societate), `Tip` (`SediuSocial` / `Sucursala` / `PunctLucru`), `Denumire`, `LocationId`, `NrSalariati`, `CUI` (doar sucursale) |
| `Participatie` | `ParticipatieId`, `DetinatorLegalEntityId`, `DetinutLegalEntityId`, `ProcentCapital` (decimal 5,2). Deținătorul poate fi și o societate din afara grupului |

Reguli de integritate:
- Exact un `SediuSocial` pe societate (index unic filtrat).
- `SediuSocial` și `Sucursala` → `ParentEstablishmentId` NULL.
- `PunctLucru` → părinte NULL (aparține direct societății) sau o `Sucursala` **a aceleiași societăți**.
- `Location` e separată de `Establishment`: mai multe sedii, chiar ale unor societăți diferite, pot fi la aceeași adresă.
- Domiciliul fiscal al societății = `UatId` al locației sediului social (derivat).
- `Participatie`: deținător ≠ deținut; suma pe aceeași societate deținută ≤ 100; unic pe pereche.

Calculate, nu stocate:
- **Statutul fiscal** al fiecărui sediu (view/funcție după tabelul din secțiunea 1). Singurul input manual: care sediu e **sediu desemnat**.
- **Filiala**: view `vFiliala` = participațiile cu `ProcentCapital > 50`.

> Nu pune `ParentLegalEntityId` în `LegalEntity`: participațiile minoritare și cele încrucișate nu încap într-o coloană de părinte.

### Regula de etichetare (obligatorie)
**Fiecare nod afișat trebuie să spună explicit ce este și cui îi aparține.** Formatul etichetei:

| Tip nod | Etichetă |
|---|---|
| Societate fără mamă în grup | `[SOCIETATE-MAMĂ] <Denumire>` |
| Filială | `[FILIALĂ a <Denumire mamă>, <procent>%] <Denumire>` |
| Participație ≤50% | `[PARTICIPAȚIE <procent>% a <Denumire deținător> în] <Denumire deținut>` |
| Societate din afara grupului | `[SOCIETATE DIN AFARA GRUPULUI] <Denumire>` |
| Sediu social | `[SEDIU SOCIAL al <Denumire societate>] <adresă>` |
| Sucursală | `[SUCURSALĂ a <Denumire societate>] <Denumire>` |
| Punct de lucru al societății | `[PUNCT DE LUCRU al <Denumire societate>] <Denumire>` |
| Punct de lucru al sucursalei | `[PUNCT DE LUCRU al <Denumire sucursală> — <Denumire societate>] <Denumire>` |

Iar la fiecare sediu: `→ <statut fiscal>` cu **numele explicit** al CIF-ului folosit (ex. „pe CIF-ul Carpatica Holding SA”, nu doar „CIF societate”).

---

## 3. Date de test: structura „Carpatica”

### 3.1 Structura completă etichetată (rezultatul așteptat al afișării)

```
[SOCIETATE-MAMĂ] Carpatica Holding SA — CUI propriu, domiciliu fiscal Brașov
├─ [SEDIU SOCIAL al Carpatica Holding SA] Brașov, str. A nr. 1
│     → domiciliu fiscal Carpatica Holding SA
│     (aceeași adresă cu SEDIUL SOCIAL al Carpatica Soft SRL)
├─ [PUNCT DE LUCRU al Carpatica Holding SA] PL Birou — Brașov, 8 sal.
│     → pe CIF-ul Carpatica Holding SA (aceeași UAT cu domiciliul fiscal)
├─ [PUNCT DE LUCRU al Carpatica Holding SA] PL Depozit Ghimbav — Ghimbav, 0 sal.
│     → fără CIF (0 salariați)
│     (aceeași adresă cu PUNCTUL DE LUCRU Ghimbav al Carpatica Logistic SRL)
├─ [SUCURSALĂ a Carpatica Holding SA] Sucursala Sibiu — ORC Sibiu
│  │  → CUI propriu al Sucursalei Sibiu
│  ├─ [PUNCT DE LUCRU al Sucursalei Sibiu — Carpatica Holding SA] PL Depozit Sibiu — Sibiu, 12 sal.
│  │     → DE CLARIFICAT (altă UAT decât Holding, aceeași UAT cu sucursala)
│  └─ [PUNCT DE LUCRU al Sucursalei Sibiu — Carpatica Holding SA] PL Cisnădie — Cisnădie, 2 sal.
│        → CIF propriu al PL Cisnădie (din 2026)
│
├─ [FILIALĂ a Carpatica Holding SA, 100%] Carpatica Distribuție SRL — CUI propriu, domiciliu fiscal Sibiu
│  ├─ [SEDIU SOCIAL al Carpatica Distribuție SRL] Sibiu
│  │     → domiciliu fiscal Carpatica Distribuție SRL
│  ├─ [SUCURSALĂ a Carpatica Distribuție SRL] Sucursala Brașov — ORC Brașov
│  │  │  → CUI propriu al Sucursalei Brașov
│  │  └─ [PUNCT DE LUCRU al Sucursalei Brașov — Carpatica Distribuție SRL] PL Codlea — Codlea, 1 sal.
│  │        → CIF propriu al PL Codlea (din 2026)
│  │
│  ├─ [FILIALĂ a Carpatica Distribuție SRL, 60%] Carpatica Logistic SRL — CUI propriu, domiciliu fiscal Brașov
│  │  ├─ [SEDIU SOCIAL al Carpatica Logistic SRL] Brașov
│  │  │     → domiciliu fiscal Carpatica Logistic SRL
│  │  └─ [PUNCT DE LUCRU al Carpatica Logistic SRL] PL Ghimbav — Ghimbav, 15 sal.
│  │        → CIF propriu al PL Ghimbav
│  │        (aceeași adresă cu PUNCTUL DE LUCRU Depozit Ghimbav al Carpatica Holding SA)
│  │
│  └─ [FILIALĂ a Carpatica Distribuție SRL, 100%] Carpatica Soft SRL — CUI propriu, domiciliu fiscal Brașov
│     └─ [SEDIU SOCIAL al Carpatica Soft SRL] Brașov, str. A nr. 1 (comodat), 3 sal.
│           → domiciliu fiscal Carpatica Soft SRL
│           (aceeași adresă cu SEDIUL SOCIAL al Carpatica Holding SA)
│
├─ [FILIALĂ a Carpatica Holding SA, 70%] Carpatica Retail SA — CUI propriu, domiciliu fiscal Cluj-Napoca
│  ├─ [SEDIU SOCIAL al Carpatica Retail SA] Cluj-Napoca
│  │     → domiciliu fiscal Carpatica Retail SA
│  │     (aceeași clădire cu PUNCTUL DE LUCRU Magazin Centru al Carpatica Retail SA)
│  ├─ [PUNCT DE LUCRU al Carpatica Retail SA] Magazin Centru — Cluj-Napoca, 6 sal.
│  │     → pe CIF-ul Carpatica Retail SA (aceeași UAT cu domiciliul fiscal)
│  ├─ [PUNCT DE LUCRU al Carpatica Retail SA] Magazin Florești — Florești, 4 sal.
│  │     → CIF propriu al Magazin Florești (din 2026)
│  ├─ [PUNCT DE LUCRU al Carpatica Retail SA] Magazin Sector 1 A — București S1, 9 sal.
│  │     → SEDIU DESEMNAT pentru București S1, CIF propriu al Magazin Sector 1 A
│  ├─ [PUNCT DE LUCRU al Carpatica Retail SA] Magazin Sector 1 B — București S1, 3 sal.
│  │     → pe CIF-ul Magazin Sector 1 A (sediu desemnat)
│  ├─ [PUNCT DE LUCRU al Carpatica Retail SA] Magazin Sector 3 — București S3, 7 sal.
│  │     → CIF propriu al Magazin Sector 3
│  └─ [PARTICIPAȚIE 40% a Carpatica Retail SA în] Carpatica Logistic SRL
│        (nu e filială a Retail; Logistic e FILIALĂ a Carpatica Distribuție SRL)
│
└─ [PARTICIPAȚIE 50% a Carpatica Holding SA în] Energie Verde SRL — CUI propriu, domiciliu fiscal Ghimbav
   │  (nu e filială: 50% nu înseamnă control; restul de 50% e al unui terț)
   └─ [SEDIU SOCIAL al Energie Verde SRL] Ghimbav, parc fotovoltaic, 0 sal.
         → domiciliu fiscal Energie Verde SRL

[SOCIETATE DIN AFARA GRUPULUI] Alpen Invest GmbH — Austria, fără CUI românesc
├─ [SUCURSALĂ a Alpen Invest GmbH] Sucursala București — București S2
│     → CUI RO propriu al Sucursalei București
└─ [PARTICIPAȚIE 30% a Alpen Invest GmbH în] Carpatica Retail SA
      (Retail rămâne FILIALĂ a Carpatica Holding SA, 70%)
```

> Afișarea combină două relații diferite din date: `Establishment` (sedii, sucursale, puncte de lucru)
> și `Participatie` / `vFiliala` (filiale, participații). Eticheta fiecărui nod spune care dintre ele este.

### 3.2 Participații (date de intrare)

| Deținător | Deținut | % capital | Rezultat |
|---|---|---|---|
| Carpatica Holding SA | Carpatica Distribuție SRL | 100 | filială |
| Carpatica Holding SA | Carpatica Retail SA | 70 | filială |
| Alpen Invest GmbH | Carpatica Retail SA | 30 | participație |
| Carpatica Holding SA | Energie Verde SRL | 50 | participație |
| Carpatica Distribuție SRL | Carpatica Logistic SRL | 60 | filială |
| Carpatica Retail SA | Carpatica Logistic SRL | 40 | participație |
| Carpatica Distribuție SRL | Carpatica Soft SRL | 100 | filială |

### 3.3 Sedii — statut fiscal așteptat

| Tip | Denumire | Aparține de | UAT | Sal. | Statut fiscal așteptat |
|---|---|---|---|---|---|
| Sediu social | Sediu social Holding | Carpatica Holding SA | Brașov | — | domiciliu fiscal Carpatica Holding SA |
| Punct de lucru | PL Birou | Carpatica Holding SA | Brașov | 8 | pe CIF-ul Carpatica Holding SA |
| Punct de lucru | PL Depozit Ghimbav | Carpatica Holding SA | Ghimbav | 0 | fără CIF |
| Sucursală | Sucursala Sibiu | Carpatica Holding SA | Sibiu | — | CUI propriu al Sucursalei Sibiu |
| Punct de lucru | PL Depozit Sibiu | Sucursala Sibiu — Carpatica Holding SA | Sibiu | 12 | DE CLARIFICAT |
| Punct de lucru | PL Cisnădie | Sucursala Sibiu — Carpatica Holding SA | Cisnădie | 2 | CIF propriu al PL Cisnădie |
| Sediu social | Sediu social Distribuție | Carpatica Distribuție SRL | Sibiu | — | domiciliu fiscal Carpatica Distribuție SRL |
| Sucursală | Sucursala Brașov | Carpatica Distribuție SRL | Brașov | — | CUI propriu al Sucursalei Brașov |
| Punct de lucru | PL Codlea | Sucursala Brașov — Carpatica Distribuție SRL | Codlea | 1 | CIF propriu al PL Codlea |
| Sediu social | Sediu social Logistic | Carpatica Logistic SRL | Brașov | — | domiciliu fiscal Carpatica Logistic SRL |
| Punct de lucru | PL Ghimbav | Carpatica Logistic SRL | Ghimbav | 15 | CIF propriu al PL Ghimbav |
| Sediu social | Sediu social Soft | Carpatica Soft SRL | Brașov | 3 | domiciliu fiscal Carpatica Soft SRL |
| Sediu social | Sediu social Retail | Carpatica Retail SA | Cluj-Napoca | — | domiciliu fiscal Carpatica Retail SA |
| Punct de lucru | Magazin Centru | Carpatica Retail SA | Cluj-Napoca | 6 | pe CIF-ul Carpatica Retail SA |
| Punct de lucru | Magazin Florești | Carpatica Retail SA | Florești | 4 | CIF propriu al Magazin Florești |
| Punct de lucru | Magazin Sector 1 A | Carpatica Retail SA | București S1 | 9 | sediu desemnat S1, CIF propriu |
| Punct de lucru | Magazin Sector 1 B | Carpatica Retail SA | București S1 | 3 | pe CIF-ul Magazin Sector 1 A |
| Punct de lucru | Magazin Sector 3 | Carpatica Retail SA | București S3 | 7 | CIF propriu al Magazin Sector 3 |
| Sediu social | Sediu social Energie Verde | Energie Verde SRL | Ghimbav | 0 | domiciliu fiscal Energie Verde SRL |
| Sucursală | Sucursala București | Alpen Invest GmbH | București S2 | — | CUI RO propriu al Sucursalei București |

### 3.4 Adrese comune (aceeași `Location`)

| Adresă | Sedii |
|---|---|
| Brașov, str. A nr. 1 | SEDIUL SOCIAL al Carpatica Holding SA + SEDIUL SOCIAL al Carpatica Soft SRL |
| Ghimbav, depozit | PL Depozit Ghimbav al Carpatica Holding SA + PL Ghimbav al Carpatica Logistic SRL |
| Cluj-Napoca, clădirea Retail | SEDIUL SOCIAL al Carpatica Retail SA + PL Magazin Centru al Carpatica Retail SA |


