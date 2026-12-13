# Puncte fiscale deschise: D406, D101, aport, reevaluare, microîntreprindere

Data analizei: 13 decembrie 2026.

Document de lucru, nu opinie de consultant fiscal autorizat. Punctele 5, 6 și 7 au impact direct în D101 și trebuie confirmate pe textul consolidat al Codului fiscal și al normelor înainte de implementare.

Legendă stare:

- **Confirmat**: am găsit textul sau o sursă oficială.
- **Parțial**: principiul e confirmat, un detaliu nu.
- **Neverificat**: răspuns din raționament, fără text găsit.

## Sinteză

| # | Punct | Concluzie | Stare |
|---|-------|-----------|-------|
| 1 | Validare D406 active și D101 | XSD nu ajunge; trebuie rulat DUKIntegrator. Namespace de verificat direct în XSD | Parțial |
| 2 | Coduri tranzacție 10 și 130 | 10 = Achiziție, nu modernizare. Modernizare pe 10, predare în OB pe 130, grupare pe 40 | Parțial |
| 3 | Clasa 8 (`8035`) în SAF-T | Contul cu solduri da, tranzacția nu | Confirmat |
| 4 | Formule F40 | Regulă de proces: versionare pe an de raportare | — |
| 5 | Aport: art. 32 sau aport simplu | Art. 32 cere ramură de activitate; altfel aport simplu | Parțial |
| 6 | Surplus la fișa cu valoare netă zero | Nu se recuperează fiscal dacă valoarea fiscală rămasă e zero | Parțial |
| 7 | Rezerva din reevaluare la aport simplu | Principiu corect, mecanism neclar: la aport nu există cheltuială | Neverificat |
| 11 | `7584` la micro în 2027 | Nu intră în bază; răspunsul „impozabil" e valabil doar la impozit pe profit | Confirmat |

---

## 1. Validarea D406 active și D101 cu DUKIntegrator

**Validarea doar cu XSD nu închide punctul.** Fișierul trece întâi de schema XSD, apoi de regulile de business din DUK. Abia după ambele e considerat valid ([Thomson Reuters, validare SAF-T](https://www.thomsonreuters.com/en-us/help/onesource-indirect-tax/indirect-tax-compliance/saf-t/romania-saf-t-duk-validator-integration/validate-saf-t-xml-file)).

**`d406t` față de `d406`.**

- D406T e exclusiv pentru testare înainte de depunere. ANAF nu păstrează datele și declarația nu are valoare juridică ([Thomson Reuters, tipuri de declarație](https://www.thomsonreuters.com/en-us/help/onesource-indirect-tax/indirect-tax-compliance/saf-t/romania-saf-t-duk-validator-integration/declaration-types-d406-d406t)).
- Spațiul de nume de producție este, din ce știu, `mfp:anaf:dgti:d406:declaratie:v1`. **Neverificat pe XSD-ul curent.**
- O sursă terță descrie schema v2.4.9 (republicată 19.02.2026) cu spațiul de nume `mfp:anaf:dgti:d406t:declaratie:v1` ([anafpy, D406](https://anafpy.readthedocs.io/en/latest/anaf-reference/declaratii/forms/d406/)). Eroarea de namespace lipsă sau greșit în `AuditFile` e documentată și de SAP ([KBA 3585403](https://userapps.support.sap.com/sap/support/knowledge/en/3585403)).
- De făcut: citește `targetNamespace` din XSD-ul descărcat de pe [pagina SAF-T ANAF](https://static.anaf.ro/static/10/Anaf/Informatii_R/saf_t.htm) și confirmă cu DUK.

**D406 active.**

- Se poate depune ca declarație independentă, doar cu zonele obligatorii pentru active ([Ghidul contribuabilului D406](https://static.anaf.ro/static/10/Anaf/Informatii_R/SAF_T_Ghidul_D406_1712021.pdf)).
- Raportare anuală, cu termen data depunerii situațiilor financiare ([Clarificare ANAF 14.11.2022](https://static.anaf.ro/static/10/Anaf/Informatii_R/Clarificare_D406_14112022.pdf)).
- Formular și documentație: [pagina D406](https://static.anaf.ro/static/10/Anaf/Declaratii_R/406.html).

**D101.**

- Formularul în vigoare: OPANAF 206/2025, pentru ani încheiați începând cu 2024 ([pagina D101](https://static.anaf.ro/static/10/Anaf/Declaratii_R/101.html)).
- ANAF are un proiect de actualizare a formularelor 101 și 101 Grup fiscal după OUG 8/2026 ([StartupCafe](https://startupcafe.ro/proiect-anaf-pentru-modificarea-declaratiei-privind-impozitul-pe-profit-formular-101-si-101-grup-fiscal-111569)). Validarea pentru 2026 se face pe versiunea care va fi publicată.

---

## 2. Codurile de tranzacție D406: 10 și 130

**Premisa „10 = modernizare" e greșită.** Nomenclatorul de mișcări ale activelor ([SoftOne, manual D406](https://wikiromania.softone.ro/home/efactura-etransport-saft/saft/d406-saf-t-2/)):

| Cod | Denumire |
|-----|----------|
| 10 | Achiziție |
| 20 | Vânzare |
| 30 | Amortizare |
| 40 | Transfer intern |
| 50 | Casare mijloace fixe |
| 60 | Reevaluare negativă |
| 70 | Reevaluare pozitivă |
| 80 | Plus de inventar |
| 90 | Minus de inventar |
| 100 | Ajustare de valoare negativă |
| 110 | Reversare ajustare de valoare |
| 120 | Bunuri acordate cu titlu gratuit |
| 130 | Alte tranzacții |

Modernizarea nu are cod propriu. ANAF indică 130 pentru tranzacțiile fără corespondență în nomenclator, iar valorile din afara lui duc la respingere ([Întrebări frecvente SAF-T v1.2](https://static.anaf.ro/static/10/Anaf/Informatii_R/Intrebari_rasp_specifice_SAF-T_v_1_2_200422.pdf)).

Recomandare:

| Operațiune | Cod | Motiv | Stare |
|------------|-----|-------|-------|
| Modernizare | 10 | Majorează costul de achiziție/producție. „Modernizare" în descrierea tranzacției | Alegere de documentat |
| Predare în obiecte de inventar | 130 | Nu e casare (bunul rămâne în folosință), nu e vânzare | Conform regulii ANAF pentru cazuri fără corespondență |
| Gruparea fișelor | 40 | Valoarea trece între fișe fără să iasă din registru | Alegere de documentat; ANAF nu tratează explicit cazul |

---

## 3. Clasa 8 în SAF-T: `8035` cu debit ≠ credit

**Contul se raportează, tranzacția nu.**

- Întrebările frecvente ANAF cer raportarea soldurilor conturilor de clasa 8 utilizate ([v1.2](https://static.anaf.ro/static/10/Anaf/Informatii_R/Intrebari_rasp_specifice_SAF-T_v_1_2_200422.pdf)).
- Ghidul scutește planurile OMFP 1802/2014 și 2844/2016 de raportarea postărilor pe clasele 8 și 9 ([Ghidul contribuabilului](https://static.anaf.ro/static/10/Anaf/Informatii_R/SAF_T_Ghidul_D406_1712021.pdf)).
- Aceeași lectură: [Keez, glosar D406](https://www.keez.ro/glosar/declaratia-informativa-d406).

Implementare:

- `8035` apare în `GeneralLedgerAccounts` cu sold inițial și final.
- Nota în partidă simplă se exclude din `GeneralLedgerEntries`.
- Clasa 9 nu se raportează deloc.

---

## 4. Formulele F40

Nu e întrebare fiscală, e regulă de proces. Rândurile și corelațiile se schimbă prin ordinul anual de închidere. Formulele se țin versionate pe an de raportare, nu suprascrise, și se reverifică la fiecare versiune a formularului.

---

## 5. Aportul: art. 32–33 sau aport simplu (răspunsurile 1 și 7)

### Încadrarea

- Art. 32 Cod fiscal acoperă fuziuni, divizări, transferuri de active și achiziții de titluri între persoane juridice române ([Contabilul.ro, regimul aportului de active](https://contabilul.manager.ro/a/27709/majorarea-capitalului-social-prin-aportul-de-active-care-este-regimul-fiscals.html)).
- Neutralitatea cere, din ce știu, transferul unei **ramuri de activitate** (ansamblu care poate funcționa independent) în schimbul titlurilor. **Neverificat pe textul consolidat.**
- Active izolate = aport simplu, pe regulile generale. Testul e pe fapte, nu pe denumirea din actul constitutiv.
- Art. 33 privește operațiunile transfrontaliere în UE.

### Contabil, la aport simplu

- Plusul titlurilor peste valoarea neamortizată a imobilizărilor aportate: **768** ([OMFP 1802/2014](https://static.anaf.ro/static/10/Anaf/legislatie/OMFP_1802_2014.pdf); [Fiscalitatea.ro, monografie aport](https://www.fiscalitatea.ro/aport-in-natura-cum-facem-inregistrarile-contabile-13215/)). Sub vechiul ordin 3055/2009 mergea în `106`.
- Minusul la creanțe aportate: **654** (același ordin).
- Minusul la imobilizări aportate: **`668` — plauzibil, neconfirmat** (răspunsul 1). E simetric cu 768, dar nu am găsit litera. De verificat funcțiunea contului 668 în OMFP 1802/2014. Dacă operațiunea nu apare acolo, alternativa e `6583`, cu altă prezentare în contul de profit și pierdere.

### Valoarea fiscală a titlurilor

- Pentru titluri, valoarea fiscală este valoarea de achiziție sau de aport folosită la calculul câștigului ori pierderii ([InfoTVA, valoarea fiscală](https://infotva.manager.ro/articole/legislatie/documentar-fiscal-valoarea-fiscala-si-reglementari-actuale-11633.html)).
- Aport simplu: valoarea de aport.
- Transfer pe art. 32: logica neutralității cere continuitate. **Litera pentru titlurile primite de cedent e neverificată.**

### Puncte deschise pentru consultant

1. Venitul din 768 la aport simplu: impozabil imediat sau amânat până la cesionarea titlurilor?
2. Textul exact al definiției „transfer de active" și al valorii fiscale a titlurilor primite pe art. 32.

---

## 6. Surplusul la reevaluarea fișei cu valoare netă zero (răspunsul 6)

Răspunsul 6: „costul de înlocuire și durata obligatorie".

**Contabil: corect în mare.**

- La reevaluarea unei imobilizări complet amortizate i se stabilesc o valoare nouă și o durată de utilizare economică nouă ([OMFP 1802/2014](https://static.anaf.ro/static/10/Anaf/legislatie/OMFP_1802_2014.pdf); [Fiscalitatea.ro, activ complet amortizat](https://www.fiscalitatea.ro/reevaluare-activ-complet-amortizat-19454/)). Reevaluarea e opțională, durata nu.
- Ghidul MF formulează mai slab: societatea „poate stabili" o nouă durată ([MF, aspecte privind aplicarea OMFP 1802](https://mfinante.gov.ro/documents/35673/218917/GHIDVAR11aprilie2016.pdf)).
- Ordinul cere **valoarea justă**, stabilită de regulă de evaluatori autorizați. Costul de înlocuire net e metoda evaluatorului, nu regula ordinului. ERP-ul preia valoarea din raport, nu o calculează.

**Fiscal: lipsește din răspuns, și aici era întrebarea.**

- Regula: nu se recuperează prin amortizare fiscală reevaluările de după 1 ianuarie 2004 la mijloacele fixe care nu mai au valoare fiscală rămasă neamortizată la data reevaluării ([HG 1620/2009, pct. 71^5](https://legislatie.just.ro/Public/DetaliiDocumentAfis/115033); [ANAF, întrebare-răspuns](https://chat.anaf.ro/ANAFI.nsf/0/36CC86DCDE4A5B4EC22574E400482D53)).
- **Stare: confirmat doar în normele vechiului cod.** Nu am găsit-o în normele actuale ([HG 1/2016](https://legislatie.just.ro/Public/FormaPrintabila/00000G1EUV04OTUC5HH34A9779AQD610)). De verificat.

Consecințe pentru implementare:

- Testul se face pe valoarea **fiscală** rămasă, nu pe cea contabilă. Condiția se pune pe registrul fiscal.
- Amortizarea surplusului e nedeductibilă.
- Pentru că nu se deduce, rezerva nu se impozitează pe art. 26 alin. (6) pe măsura amortizării.

---

## 7. Rezerva din reevaluare la aportul simplu (răspunsul 7)

Răspunsul 7: „după deductibilitatea ieșirii".

**Principiul e corect.** Art. 26 alin. (6): rezervele din reevaluări ulterioare lui 1 ianuarie 2004, deduse prin amortizare fiscală sau prin cheltuielile cu activele cedate ori casate, se impozitează concomitent cu deducerea amortizării, respectiv la scăderea din gestiune ([CECCAR Business Review 5/2020](https://www.ceccarbusinessreview.ro/descarca-articol/5Z3wyU5Sd3z1UXuSTxhtF-EAgZzzuaw3VfM18wbaIn0/); [Contabilul.ro, studii de caz](https://contabilul.manager.ro/a/29982/impozitul-pe-profit-explicat-prin-3-studii-de-caz-pentru-contabili.html)).

**Problema de mecanism.**

- La aportul simplu, valoarea neamortizată trece direct în `261`, fără cheltuială în contul de profit și pierdere.
- Nu există o „ieșire deductibilă" de care să fie legată impozitarea.
- Regula aplicată literal dă zero impozit la momentul aportului, iar rezerva rămâne latentă în valoarea titlurilor.

De decis și de scris explicit: rezerva se impozitează la aport (scădere din gestiune) sau rămâne latentă până la cesionarea titlurilor. Altfel ERP-ul va impozita sau nu în funcție de cum e modelată nota contabilă. Punct pentru consultant.

---

## 11. `7584` în baza microîntreprinderii în 2027 (răspunsul 11)

Răspunsul 11: „impozabil, amortizarea deductibilă".

**Corect doar pentru plătitorul de impozit pe profit:** `7584` e venit impozabil, iar amortizarea activului subvenționat e deductibilă.

**Greșit pentru microîntreprindere, în ambele jumătăți:**

- Art. 53 alin. (1) lit. d) scade veniturile din subvenții din baza impozabilă ([ANAF, material micro 2026](https://static.anaf.ro/static/10/Galati/micro.pdf); [ANAF Brașov, micro 2025](https://static.anaf.ro/static/10/Brasov/Brasov/micro_2025.pdf)).
- Amortizarea nu contează: impozitul se aplică pe venituri.
- La plafonul de venituri se iau în calcul aceleași elemente ca la bază, deci `7584` nu contează nici la limita de 100.000 euro aplicabilă din 1 ianuarie 2026.

Implementare: două ramuri, comutate pe regimul fiscal al perioadei. Textul e cel în vigoare în decembrie 2026; de reverificat forma codului la 1 ianuarie 2027.

---

## De dus la consultantul fiscal

1. Venitul din 768 la aport simplu: impozabil imediat sau amânat.
2. Rezerva din reevaluare la aport simplu: impozitată la aport sau latentă în titluri.
3. Regula „nu se recuperează" pentru fișa cu valoare fiscală zero: unde e în normele actuale.
4. Definiția „transfer de active" și valoarea fiscală a titlurilor primite pe art. 32.
5. Contul pentru minusul la imobilizări aportate: `668` sau `6583`.
6. Codurile 10 / 130 / 40 pentru modernizare, predare în OB și grupare: confirmare a mapării.

## De verificat tehnic

1. `targetNamespace` în XSD-ul curent D406.
2. Rulare DUKIntegrator pe D406 active și pe D101.
3. Versiunea D101 publicată pentru anul 2026.

## Surse

**ANAF și legislație**

- [Pagina SAF-T ANAF (schemă, XSD, validator)](https://static.anaf.ro/static/10/Anaf/Informatii_R/saf_t.htm)
- [Pagina D406](https://static.anaf.ro/static/10/Anaf/Declaratii_R/406.html)
- [Ghidul contribuabilului D406](https://static.anaf.ro/static/10/Anaf/Informatii_R/SAF_T_Ghidul_D406_1712021.pdf)
- [Întrebări frecvente SAF-T v1.2](https://static.anaf.ro/static/10/Anaf/Informatii_R/Intrebari_rasp_specifice_SAF-T_v_1_2_200422.pdf)
- [Clarificare D406 active, 14.11.2022](https://static.anaf.ro/static/10/Anaf/Informatii_R/Clarificare_D406_14112022.pdf)
- [Pagina D101](https://static.anaf.ro/static/10/Anaf/Declaratii_R/101.html)
- [OMFP 1802/2014](https://static.anaf.ro/static/10/Anaf/legislatie/OMFP_1802_2014.pdf)
- [Norme metodologice Cod fiscal, HG 1/2016](https://legislatie.just.ro/Public/FormaPrintabila/00000G1EUV04OTUC5HH34A9779AQD610)
- [HG 1620/2009](https://legislatie.just.ro/Public/DetaliiDocumentAfis/115033)
- [ANAF, întrebare-răspuns reevaluare](https://chat.anaf.ro/ANAFI.nsf/0/36CC86DCDE4A5B4EC22574E400482D53)
- [ANAF, material microîntreprinderi 2026](https://static.anaf.ro/static/10/Galati/micro.pdf)
- [ANAF Brașov, microîntreprinderi 2025](https://static.anaf.ro/static/10/Brasov/Brasov/micro_2025.pdf)
- [MF, aspecte privind aplicarea OMFP 1802/2014](https://mfinante.gov.ro/documents/35673/218917/GHIDVAR11aprilie2016.pdf)

**Surse secundare**

- [Thomson Reuters, D406 și D406T](https://www.thomsonreuters.com/en-us/help/onesource-indirect-tax/indirect-tax-compliance/saf-t/romania-saf-t-duk-validator-integration/declaration-types-d406-d406t)
- [Thomson Reuters, validarea fișierului SAF-T](https://www.thomsonreuters.com/en-us/help/onesource-indirect-tax/indirect-tax-compliance/saf-t/romania-saf-t-duk-validator-integration/validate-saf-t-xml-file)
- [anafpy, D406](https://anafpy.readthedocs.io/en/latest/anaf-reference/declaratii/forms/d406/)
- [SAP KBA 3585403](https://userapps.support.sap.com/sap/support/knowledge/en/3585403)
- [SoftOne, manual D406 (nomenclator mișcări active)](https://wikiromania.softone.ro/home/efactura-etransport-saft/saft/d406-saf-t-2/)
- [Keez, glosar D406](https://www.keez.ro/glosar/declaratia-informativa-d406)
- [StartupCafe, proiect modificare D101](https://startupcafe.ro/proiect-anaf-pentru-modificarea-declaratiei-privind-impozitul-pe-profit-formular-101-si-101-grup-fiscal-111569)
- [Contabilul.ro, regimul fiscal al aportului de active](https://contabilul.manager.ro/a/27709/majorarea-capitalului-social-prin-aportul-de-active-care-este-regimul-fiscals.html)
- [Fiscalitatea.ro, monografie aport în natură](https://www.fiscalitatea.ro/aport-in-natura-cum-facem-inregistrarile-contabile-13215/)
- [InfoTVA, valoarea fiscală](https://infotva.manager.ro/articole/legislatie/documentar-fiscal-valoarea-fiscala-si-reglementari-actuale-11633.html)
- [CECCAR Business Review 5/2020, rezerve din reevaluare](https://www.ceccarbusinessreview.ro/descarca-articol/5Z3wyU5Sd3z1UXuSTxhtF-EAgZzzuaw3VfM18wbaIn0/)
- [Contabilul.ro, impozit pe profit și rezerve din reevaluare](https://contabilul.manager.ro/a/29982/impozitul-pe-profit-explicat-prin-3-studii-de-caz-pentru-contabili.html)
- [Fiscalitatea.ro, reevaluare activ complet amortizat](https://www.fiscalitatea.ro/reevaluare-activ-complet-amortizat-19454/)
