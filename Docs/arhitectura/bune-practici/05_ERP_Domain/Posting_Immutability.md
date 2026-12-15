# Bune practici · Documente validate și ștergerea datelor (`SQL-, UI-`)

Parte din [Bune practici](../BUNE_PRACTICI.md): nivelurile **O**/**R**, abaterile și modul de modificare sunt descrise acolo.

- Se aplică la: ștergeri, dezactivări, corecții ale documentelor validate, în SQL, C# și interfață.
- Reguli legate: principiul P3 (document validat = imuabil, corecție prin storno); auditul imuabil (`SP-21`).

Trimiteri (decizia DS3: specificațiile rămân sursa pentru domeniu): stările documentelor și istoricul lor în [Nucleu](../../02-module-principale/01-nucleu/NUCLEU.md), secțiunea 3.6; perioada închisă în pipeline, secțiunea 4.1; stornarea fiecărui document în specificația modulului lui. Documentul care modifică o factură și trimite fără ambiguități la ea are regimul facturii (`CF-319`, alin. (2)). Temele vecine: [audit](Audit_Trail.md), [numerotare](Document_Numbering.md).

## SQL-20 — Datele de business nu se șterg fizic după ce au fost folosite
- Nivel: O
- Detalii: Datele de business nu se șterg fizic după ce au fost folosite: nomenclatoarele se dezactivează, documentele validate se stornează (P3). Ștergerea fizică e permisă doar pentru ciorne și date tehnice (outbox procesat după retenție).
- Motiv: Un document sau un nomenclator șters lasă fără explicație tot ce a fost calculat pe baza lui.
- Sursă: DECIZIE-PROPRIE: documentul inițial, validat de Aurelian pe 14.11.2026
- Verificare: manual la revizuire

## UI-08 — Ecranele urmează același tipar: listă cu filtre → fișă cu tab-uri → istoric; documentele validate se deschid doar în citire
- Nivel: O
- Detalii: Ecranele urmează același tipar (P10): listă cu filtre → fișă cu tab-uri → istoric. Documentele validate se deschid doar în citire; acțiunile disponibile depind de stare.
- Motiv: Cine a învățat un ecran le știe pe toate (P10), iar un document validat nu se mai modifică (P3).
- Sursă: DECIZIE-PROPRIE: documentul inițial, validat de Aurelian pe 14.11.2026
- Verificare: manual la revizuire
