# Planul de implementare 02.14 Integrări ANAF și BNR

Specificația: [INTEGRARI-ANAF-BNR.md](INTEGRARI-ANAF-BNR.md). Fiecare pas se termină cu testele lui (criteriile din secțiunea 12), commit, kit și CI verde.

| Pas | Conținut | Criterii | Stare |
| --- | --- | --- | --- |
| I1 | Proiectele `Erp.Integrations.*`, schema `intg` (conexiunea, firmele, cererile, mesajele, jurnalul apelurilor, setările), clientul HTTP ANAF (limita, reîncercări, jurnal), autorizarea OAuth și reîmprospătarea, permisiunile, ecranul `i1-01` | I1-A1–A3 | ✓ Făcut (08.12.2026) |
| I2 | e-Factura emisă: portul `IEInvoiceGateway` prin coadă (modificarea din Vânzări, decizia 3), joburile de încărcare și stare, evenimentele de răspuns consumate de Vânzări | I2-A1–A4 | ✓ Făcut (08.12.2026) |
| I3 | e-Factura primită: sincronizarea paginată, descărcarea, `FacturaDescarcataSPV` consumat de Achiziții, ecranul `i2-01` | I3-A1–A2 | ✓ Făcut (08.12.2026) |
| I4 | Validatoare: `IEInvoiceXmlTools` (FACT1, FCN, PDF) cu validarea notei de credit UBL 381 (V6), `IDeclarationValidator` cu DUKIntegrator folosit de Finanțe (`51953`), ecranul `i4-01` | I4-A1–A2 | ✓ Făcut (08.12.2026) |
| I5 | `IEInvoiceSpvQueries` și facturile din SPV în comparația P300 (Finanțe C4 3.4) | I5-A1 | ✓ Făcut (08.12.2026) |
| I6 | e-Transport: XML-ul v2, încărcarea, starea, `ETransportRaspuns`, corecția, ștergerea, confirmarea | I6-A1–A3 | ✓ Făcut (08.12.2026) |
| I7 | Simulatorul WireMock pentru e-Factura și e-Transport și un E2E pe drumul facturii | — | ✓ Făcut (08.12.2026) |
