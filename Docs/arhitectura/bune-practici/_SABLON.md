# Bune practici · Șablonul unui fișier pe subiecte

Parte din [Bune practici](BUNE_PRACTICI.md). Forma fișierelor din folderele `00_Proces`–`05_ERP_Domain` (pasul T1 din [planul restructurării](PLAN-STANDARDE.md)). `build/check-docs.ps1` verifică la fiecare commit câmpurile blocului, sursa, limita de linii și unicitatea identificatorilor.

## Fișierul

```text
# Bune practici · <Titlu> (`<PREFIX>-`)

Parte din Bune practici (cu link spre indexul `../BUNE_PRACTICI.md`).

- Se aplică la: <tipuri de fișiere sau situații>
- Versiune țintă: <SQL Server 2022+ | .NET 10 | React 19, TypeScript 5.9>
- Reguli legate: <fișiere sau ID-uri din alte fișiere, citate, nu repetate>

## SQL-16a — <enunțul regulii, o propoziție>
- Nivel: O
- Detalii: <textul complet al regulii, când enunțul nu îl cuprinde; opțional>
- Motiv: <o propoziție: ce se strică fără regulă>
- Sursă: <ID din SURSE.md, mai multe despărțite prin virgulă> | DECIZIE-PROPRIE: <motivul sau decizia, cu dată>
- Corect: <exemplu scurt, din proiect dacă există>
- Greșit: <exemplu scurt>
- Verificare: <analizor | regulă ESLint | test | script | manual la revizuire>
```

## Reguli de formă

| Ce | Cum |
| --- | --- |
| Titlul blocului | `## <ID> — <enunț>`, cu linie lungă (—) între ID și enunț. O regulă pe bloc. |
| Câmpurile | Câte unul pe linie, ca listă cu liniuță (`- Nivel: O`), ca să nu se lipească într-un paragraf la afișare. |
| `Nivel` | `O` (obligatoriu) sau `R` (recomandat), cu sensul din [index](BUNE_PRACTICI.md#cum-se-aplică). |
| `Detalii` | Opțional: restul textului regulii, pe o singură linie, când enunțul dintr-o propoziție nu îl cuprinde. La migrare, textul vechi al regulii se păstrează aici neschimbat. |
| `Motiv`, `Sursă`, `Verificare` | Obligatorii. `Corect` și `Greșit` se pun când regula are un exemplu de cod; exemplele lungi merg într-un bloc de cod sub câmp. |
| `Sursă` | Numai ID-uri din [SURSE.md](SURSE.md), verificate, sau `DECIZIE-PROPRIE:` urmat de motiv ori de decizia lui Aurelian cu dată. O sursă `NEVERIFICAT` nu se citează. |
| `Verificare` | Ce oprește încălcarea: numele analizorului, al regulii ESLint, al testului sau al scriptului. `manual la revizuire` numai când nimic automat nu o prinde. |
| Identificatorul | Cel existent se păstrează. O regulă împărțită primește litere (`SQL-16a`, `SQL-16b`), iar citarea `SQL-16` le cuprinde pe toate. O regulă nouă ia următorul număr liber al prefixului; una retrasă își păstrează numărul, marcat „retrasă”. |
| O singură definiție | Regula stă într-un singur fișier; celelalte o citează prin ID. |
| Lungimea | Cel mult 150 de linii pe fișier. Procedurile de rulare și tabelele lungi stau în anexe, nu în blocuri de reguli. |
| Stări de lucru | O regulă propusă din bibliografie sau din cod poartă `- Stare: PROPUS` ori `- Stare: DE CONFIRMAT` sub `Nivel` și nu se aplică până la validarea lui Aurelian. |
