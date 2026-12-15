# Bune practici · Fiscal: e-Factura, SAF-T, declarații (`TST-`)

Parte din [Bune practici](../BUNE_PRACTICI.md): nivelurile **O**/**R**, abaterile și modul de modificare sunt descrise acolo.

- Se aplică la: generarea și validarea fișierelor fiscale (e-Factura, SAF-T, declarații).
- Reguli legate: specificațiile modulelor 02.14 Integrări și 02.02 Finanțe (declarații); sursele oficiale din [SURSE.md](../SURSE.md), de reverificat la fiecare modificare legislativă.

Trimiteri (decizia DS3: specificațiile rămân sursa pentru domeniu): e-Factura în [Integrări](../../02-module-principale/14-integrari-anaf-bnr/INTEGRARI-ANAF-BNR.md), secțiunile 4.3–4.5 și 9, și în [Vânzări V5](../../02-module-principale/03-vanzari/V5-FACTURARE.md), secțiunea 3.7; declarațiile și SAF-T în [Finanțe C4](../../02-module-principale/02-finante-contabilitate/C4-DECLARATII.md). Surse oficiale citite: `CF-319`, `RO-CIUS`, `MF-EFACTURA`, `ANAF-SAFT`. Abaterile cunoscute de la `TST-06` și regulile candidate sunt în [raportul pasului T7](../RAPORT-DOMENIU-ERP.md).

## TST-06 — Teste de conformitate fiscală pe fișiere de referință, cu schemele și validatoarele oficiale ANAF, în versiunea actuală
- Nivel: O
- Detalii: Teste de conformitate fiscală pe fișiere de referință: XML-urile generate (e-Factura, SAF-T, declarații) se validează cu schemele și validatoarele oficiale ANAF, în versiunea actuală.
- Motiv: Un XML respins de ANAF înseamnă o factură netransmisă sau o declarație nedepusă.
- Sursă: DECIZIE-PROPRIE: documentul inițial, validat de Aurelian pe 14.11.2026
- Verificare: manual la revizuire
