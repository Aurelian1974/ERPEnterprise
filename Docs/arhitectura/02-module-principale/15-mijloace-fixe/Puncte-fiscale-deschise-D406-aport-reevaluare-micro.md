# Puncte fiscale deschise: D406, D101, aport, reevaluare, microîntreprindere

Versiunea 2, 13 decembrie 2026. Față de versiunea 1: patru puncte închise pe text (art. 32, contul 668, venitul din 768, surplusul la fișa cu valoare zero) și o corecție la punctul 6.

Document de lucru, nu opinie de consultant fiscal autorizat.

Legendă stare:

- **Confirmat**: text de lege sau sursă oficială găsită.
- **Confirmat indirect**: nu am putut citi textul integral, dar concluzia rezultă din surse concordante.
- **Judecată**: nu există text explicit; e nevoie de o poziție asumată.

## Sinteză

| # | Punct | Concluzie | Stare |
|---|-------|-----------|-------|
| 1 | Validare D406 active și D101 | XSD nu ajunge; trebuie rulat DUKIntegrator. Namespace de citit din XSD | Verificare tehnică |
| 2 | Coduri tranzacție 10 și 130 | 10 = Achiziție, nu modernizare. Modernizare pe 10, predare în OB pe 130, grupare pe 40 | Judecată |
| 3 | Clasa 8 (`8035`) în SAF-T | Contul cu solduri da, tranzacția nu | Confirmat |
| 4 | Formule F40 | Versionare pe an de raportare | Regulă de proces |
| 5a | Art. 32 sau aport simplu | Art. 32 cere ramură de activitate; active izolate = aport simplu | Confirmat |
| 5b | Valoarea fiscală a titlurilor | Art. 32: valoarea fiscală a activelor transferate. Aport simplu: valoarea de aport | Confirmat |
| 5c | Minusul la aport de imobilizări | `668` (răspunsul 1 e corect) | Confirmat |
| 5d | Venitul din 768 la aport simplu | Impozabil la momentul aportului, pe regula generală | Confirmat indirect |
| 6 | Surplus la fișa cu valoare netă zero | Efect fiscal net zero: amortizare dedusă, rezervă impozitată concomitent | Confirmat indirect |
| 7 | Rezerva din reevaluare la aport simplu | Fără cheltuială la ieșire, textul nu spune clar când se impozitează | Judecată |
| 11 | `7584` la micro în 2027 | Nu intră în bază; „impozabil" e valabil doar la impozit pe profit | Confirmat |

---

## 1. Validarea D406 active și D101 cu DUKIntegrator

**Validarea doar cu XSD nu închide punctul.** Fișierul trece întâi de schema XSD, apoi de regulile de business din DUK ([Thomson Reuters, validare SAF-T](https://www.thomsonreuters.com/en-us/help/onesource-indirect-tax/indirect-tax-compliance/saf-t/romania-saf-t-duk-validator-integration/validate-saf-t-xml-file)).

**`d406t` față de `d406`.**

- D406T e exclusiv pentru testare. ANAF nu păstrează datele și declarația nu are valoare juridică ([Thomson Reuters, tipuri de declarație](https://www.thomsonreuters.com/en-us/help/onesource-indirect-tax/indirect-tax-compliance/saf-t/romania-saf-t-duk-validator-integration/declaration-types-d406-d406t)).
- Sursele se contrazic pe spațiul de nume al schemei curente. O sursă terță descrie schema v2.4.9 (republicată 19.02.2026) cu `mfp:anaf:dgti:d406t:declaratie:v1` ([anafpy, D406](https://anafpy.readthedocs.io/en/latest/anaf-reference/declaratii/forms/d406/)). SAP documentează eroarea de namespace lipsă sau greșit în `AuditFile` ([KBA 3585403](https://userapps.support.sap.com/sap/support/knowledge/en/3585403)).
- De făcut: citește `targetNamespace` din XSD-ul descărcat de pe [pagina SAF-T ANAF](https://static.anaf.ro/static/10/Anaf/Informatii_R/saf_t.htm) și confirmă cu DUK.

**D406 active.**

- Se poate depune ca declarație independentă, doar cu zonele obligatorii pentru active ([Ghidul contribuabilului D406](https://static.anaf.ro/static/10/Anaf/Informatii_R/SAF_T_Ghidul_D406_1712021.pdf)).
- Raportare anuală, cu termen data depunerii situațiilor financiare ([Clarificare ANAF 14.11.2022](https://static.anaf.ro/static/10/Anaf/Informatii_R/Clarificare_D406_14112022.pdf)).
- Formular și documentație: [pagina D406](https://static.anaf.ro/static/10/Anaf/Declaratii_R/406.html).

**D101.**

- Formularul în vigoare: OPANAF 206/2025, pentru ani încheiați începând cu 2024 ([pagina D101](https://static.anaf.ro/static/10/Anaf/Declaratii_R/101.html)).
- ANAF are un proiect de actualizare după OUG 8/2026 ([StartupCafe](https://startupcafe.ro/proiect-anaf-pentru-modificarea-declaratiei-privind-impozitul-pe-profit-formular-101-si-101-grup-fiscal-111569)). Validarea pentru 2026 se face pe versiunea care va fi publicată.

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

| Operațiune | Cod | Motiv |
|------------|-----|-------|
| Modernizare | 10 | Majorează costul de achiziție/producție. „Modernizare" în descrierea tranzacției |
| Predare în obiecte de inventar | 130 | Nu e casare (bunul rămâne în folosință), nu e vânzare |
| Gruparea fișelor | 40 | Valoarea trece între fișe fără să iasă din registru |

**Stare: judecată.** ANAF nu tratează explicit cele trei cazuri. Certitudine dă doar un răspuns scris de la ANAF (saft@anaf.ro). Varianta defensivă pentru modernizare este 130, dacă preferi litera nomenclatorului în locul sensului economic. Folosim varianta defensiva

---

## 3. Clasa 8 în SAF-T: `8035` cu debit ≠ credit

**Contul se raportează, tranzacția nu.**

- Întrebările frecvente ANAF cer soldurile conturilor de clasa 8 utilizate ([v1.2](https://static.anaf.ro/static/10/Anaf/Informatii_R/Intrebari_rasp_specifice_SAF-T_v_1_2_200422.pdf)).
- Ghidul scutește planurile OMFP 1802/2014 și 2844/2016 de raportarea postărilor pe clasele 8 și 9 ([Ghidul contribuabilului](https://static.anaf.ro/static/10/Anaf/Informatii_R/SAF_T_Ghidul_D406_1712021.pdf)).
- Aceeași lectură: [Keez, glosar D406](https://www.keez.ro/glosar/declaratia-informativa-d406).

Implementare:

- `8035` apare în `GeneralLedgerAccounts` cu sold inițial și final.
- Nota în partidă simplă se exclude din `GeneralLedgerEntries`.
- Clasa 9 nu se raportează deloc.

---

## 4. Formulele F40

Regulă de proces: rândurile și corelațiile se schimbă prin ordinul anual de închidere. Formulele se țin versionate pe an de raportare și se reverifică la fiecare versiune a formularului.

---

## 5. Aportul (răspunsurile 1 și 7)

### 5a. Art. 32 sau aport simplu — confirmat

- **Transfer de active** (art. 32): operațiunea prin care o societate transferă, fără a fi dizolvată, totalitatea sau una ori mai multe ramuri ale activității sale către altă societate, în schimbul titlurilor de participare ale beneficiarei ([Codul fiscal, text ANAF](https://static.anaf.ro/static/10/Anaf/legislatie/Cod_fiscal_norme.htm); [Legeaz, Legea 227/2015](https://legeaz.net/monitorul-oficial-688-2015/legea-227-2015-codul-fiscal)).
- **Ramură de activitate** (art. 32): totalitatea activelor și pasivelor unei diviziuni care, organizatoric, constituie o activitate independentă, capabilă să funcționeze prin propriile mijloace.
- Normele (pct. 34) exclud din ramura de activitate elementele izolate de activ și/sau de pasiv ([Contabilul.ro, regimul aportului de active](https://contabilul.manager.ro/a/27709/majorarea-capitalului-social-prin-aportul-de-active-care-este-regimul-fiscals.html)).

Regula pentru ERP: aportul unor fișe izolate **nu** intră pe art. 32. Art. 32 se aplică doar dacă se transferă o diviziune funcțională, cu activele și pasivele ei. Art. 33 privește operațiunile transfrontaliere în UE.

### 5b. Valoarea fiscală a titlurilor — confirmat

| Regim | Valoarea fiscală a titlurilor primite | Temei |
|-------|----------------------------------------|-------|
| Transfer de active, art. 32 | Valoarea fiscală pe care activele și pasivele transferate au avut-o la cedentă înainte de operațiune | Art. 32, lit. d) din regulile de valoare fiscală ([text ANAF](https://static.anaf.ro/static/10/Anaf/legislatie/Cod_fiscal_norme.htm); [CECCAR Business Magazine](https://ceccarbusinessmagazine.ro/fiscalitatea-si-contabilitatea-transferului-de-active-partea-i-a1702)) |
| Aport simplu | Valoarea de aport | Art. 7 pct. 44 lit. b) ([text ANAF](https://static.anaf.ro/static/10/Anaf/legislatie/Cod_fiscal_norme.htm)) |

Consecință pe art. 32: titlurile au contabil valoarea de aport și fiscal valoarea fiscală a activelor. ERP-ul are nevoie de două valori pe titlu.

### 5c. Contul pentru minus: `668` — confirmat, răspunsul 1 e corect

- Diferențele favorabile sau nefavorabile la titlurile primite pentru participarea în natură și/sau cu creanțe se înregistrează în 768, respectiv 668 ([MF, aspecte privind aplicarea OMFP 1802/2014](https://mfinante.gov.ro/documents/35673/218917/GHIDVAR11aprilie2016.pdf)).
- Textul ordinului: diferența dintre valoarea imobilizărilor financiare dobândite și valoarea neamortizată a imobilizărilor aportate merge pe 768 când e favorabilă și pe 668 când e nefavorabilă ([OMFP 1802/2014, text integral](https://auditeam.ro/wp-content/uploads/2016/07/OMFP-1802.pdf); [OMFP 1802/2014, ANAF](https://static.anaf.ro/static/10/Anaf/legislatie/OMFP_1802_2014.pdf)).
- `6583` nu se folosește la aport. Alternativa din versiunea 1 cade.

### 5d. Venitul din 768 la aport simplu — impozabil la aport, confirmat indirect

- Art. 32 scoate din impozitare diferența dintre prețul de piață și valoarea fiscală doar pentru operațiunile de reorganizare pe care le enumeră. Aportul simplu nu e printre ele.
- Singura amânare găsită în norme privește altceva: titlurile noi primite la majorarea capitalului prin încorporarea profitului sau a rezervelor, neimpozabile până la vânzarea titlurilor ([HG 284/2017](https://static.anaf.ro/static/10/Anaf/legislatie/HG_284_2017.pdf); [Norme metodologice, text integral](https://www.portalcontabilitate.ro/dbimg/files/Norme_metodologice.pdf)).
- Scutirea pentru evaluarea, reevaluarea și vânzarea titlurilor (deținere de minimum 10%, un an) privește titlurile, nu câștigul din activul aportat ([Contabilul.ro](https://contabilul.manager.ro/a/21385/aport-in-natura-ce-implicatii-fiscale-si-contabile-apars.html)).
- Concluzie: fără derogare, 768 intră în rezultatul fiscal al perioadei aportului. Coerent cu 5b: titlurile primesc ca valoare fiscală valoarea de aport, deci câștigul nu se mai impozitează a doua oară la vânzare.

**De ce „indirect":** concluzia e prin eliminare. Nu am găsit o frază din Cod care să spună „venitul din aport este impozabil", ci lipsa unei excepții.

---

## 6. Surplusul la reevaluarea fișei cu valoare netă zero (răspunsul 6)

**Corecție față de versiunea 1.** Acolo scria că surplusul e nedeductibil și că testul se pune pe valoarea fiscală rămasă. Regula aceea vine din normele vechiului cod și nu am găsit-o în cele actuale.

### Ce spune textul actual

- Art. 7 pct. 44 lit. c): în valoarea fiscală a mijloacelor fixe amortizabile se includ și reevaluările contabile efectuate potrivit legii. Singura limitare din text privește reevaluările în minus sub costul de achiziție ([Codul fiscal, ANAF](https://static.anaf.ro/static/10/Anaf/legislatie/L_227_2015.pdf)).
- Art. 26 alin. (6): rezerva din reevaluări ulterioare lui 1 ianuarie 2004, dedusă prin amortizare fiscală, se impozitează concomitent cu deducerea amortizării ([CECCAR Business Review 5/2020](https://www.ceccarbusinessreview.ro/descarca-articol/5Z3wyU5Sd3z1UXuSTxhtF-EAgZzzuaw3VfM18wbaIn0/)).
- Pentru activul complet amortizat și reevaluat, sub codul actual: amortizarea noii valori nu afectează rezultatul fiscal, tocmai pe temeiul art. 26 alin. (6) ([Fiscalitatea.ro, 2019](https://www.fiscalitatea.ro/reevaluare-activ-complet-amortizat-19454/)).

### Ce s-a întâmplat cu regula veche

- Text vechi (pct. 71^5 din normele la Legea 571/2003): nu se recuperează prin amortizare fiscală reevaluările la mijloacele fixe fără valoare fiscală rămasă ([HG 1620/2009](https://legislatie.just.ro/Public/DetaliiDocumentAfis/115033)).
- Materialul ANAF din ianuarie 2025 redă lista actuală din norme pentru determinarea valorii fiscale și fraza nu mai apare ([ANAF Cluj, amortizarea fiscală](https://static.anaf.ro/static/10/Cluj/cj_amortizare_27ian2025.pdf)).
- Căutarea frazei exacte întoarce doar texte dinainte de 2016.

**De ce „indirect":** portalul legislativ nu a putut fi citit, deci absența din HG 1/2016 e dedusă din cele trei indicii de mai sus, nu verificată pe textul integral.

### Regula pentru ERP

| Element | Tratament |
|---------|-----------|
| Valoare fiscală după reevaluare | Include surplusul |
| Amortizarea surplusului | Deductibilă |
| Rezerva din reevaluare | Element similar veniturilor, în aceeași perioadă și cu aceeași sumă |
| Efect net în rezultatul fiscal | Zero |
| Test pe valoarea fiscală rămasă zero | Nu mai e necesar |

Rezultatul economic e același ca în versiunea 1 (surplusul nu aduce economie de impozit), dar prezentarea în D101 diferă: apar și deducerea, și elementul similar veniturilor.

### Partea contabilă a răspunsului 6

- **Durata:** corect. Imobilizării complet amortizate și reevaluate i se stabilesc o valoare nouă și o durată de utilizare economică nouă ([OMFP 1802/2014](https://static.anaf.ro/static/10/Anaf/legislatie/OMFP_1802_2014.pdf)). Ghidul MF formulează mai slab, „poate stabili" ([MF](https://mfinante.gov.ro/documents/35673/218917/GHIDVAR11aprilie2016.pdf)).
- **Costul de înlocuire:** ordinul cere valoarea justă, stabilită de regulă de evaluatori autorizați. Costul de înlocuire net e metoda evaluatorului. ERP-ul preia valoarea din raport, nu o calculează.

---

## 7. Rezerva din reevaluare la aportul simplu (răspunsul 7)

Răspunsul 7: „după deductibilitatea ieșirii". **Stare: judecată.**

Ce e clar:

- Art. 26 alin. (6) impozitează rezerva dedusă prin amortizare sau prin cheltuielile cu activele cedate, la momentul deducerii, respectiv al scăderii din gestiune.
- Partea de rezervă deja dedusă prin amortizare a fost impozitată pe parcurs. Rămâne în discuție doar partea aferentă valorii neamortizate.

Ce nu e clar:

- La aportul simplu, valoarea neamortizată trece în `261` fără cheltuială în contul de profit și pierdere. Nu există o „cheltuială cu activul cedat" prin care rezerva să fie dedusă.
- Două citiri posibile:

| Citire | Efect | Argument |
|--------|-------|----------|
| A. Se impozitează la aport | Rezerva rămasă intră în rezultatul fiscal al perioadei | Aportul e scădere din gestiune; valoarea fiscală a activului (care include reevaluarea) reduce câștigul impozabil |
| B. Nu se impozitează la aport | Rămâne latentă | Nimic nu s-a dedus, deci condiția „deduse" nu e îndeplinită |

Observație care înclină spre A: valoarea de aport devine valoarea fiscală a titlurilor (5b). Dacă rezerva nu se impozitează nici la aport, partea reevaluată iese definitiv din impozitare la vânzarea titlurilor. E greu de susținut la un control.

Recomandare pentru ERP: implementează citirea A ca implicită, cu parametru de comutare, și notează poziția în politica fiscală. Certitudine dă doar o soluție fiscală individuală anticipată.

---

## 11. `7584` în baza microîntreprinderii în 2027 (răspunsul 11)

Răspunsul 11: „impozabil, amortizarea deductibilă".

**Corect doar pentru plătitorul de impozit pe profit.**

**Greșit pentru microîntreprindere, în ambele jumătăți:**

- Art. 53 alin. (1) lit. d) scade veniturile din subvenții din baza impozabilă ([ANAF, material micro 2026](https://static.anaf.ro/static/10/Galati/micro.pdf); [ANAF Brașov, micro 2025](https://static.anaf.ro/static/10/Brasov/Brasov/micro_2025.pdf)).
- Amortizarea nu contează: impozitul se aplică pe venituri.
- La plafonul de venituri se iau în calcul aceleași elemente ca la bază, deci `7584` nu contează nici la limita de 100.000 euro aplicabilă din 1 ianuarie 2026.

Implementare: două ramuri, comutate pe regimul fiscal al perioadei. De reverificat forma codului la 1 ianuarie 2027.

---

## Ce rămâne deschis

**Judecată (două puncte):**

1. Rezerva din reevaluare la aport simplu: citirea A sau B (punctul 7).
2. Maparea 10 / 130 / 40 pentru modernizare, predare în OB și grupare (punctul 2).

**Confirmare pe text integral (două puncte, risc mic):**

3. Absența regulii „nu se recuperează" din normele actuale (punctul 6).
4. Lipsa unei derogări pentru venitul din 768 la aport simplu (punctul 5d).

**Verificări tehnice:**

5. `targetNamespace` în XSD-ul curent D406.
6. Rulare DUKIntegrator pe D406 active și pe D101.
7. Versiunea D101 publicată pentru anul 2026.

## Surse

**ANAF și legislație**

- [Codul fiscal cu norme, text ANAF](https://static.anaf.ro/static/10/Anaf/legislatie/Cod_fiscal_norme.htm)
- [Legea 227/2015, ANAF](https://static.anaf.ro/static/10/Anaf/legislatie/L_227_2015.pdf)
- [HG 284/2017, modificarea normelor](https://static.anaf.ro/static/10/Anaf/legislatie/HG_284_2017.pdf)
- [HG 1620/2009, normele vechiului cod](https://legislatie.just.ro/Public/DetaliiDocumentAfis/115033)
- [OMFP 1802/2014](https://static.anaf.ro/static/10/Anaf/legislatie/OMFP_1802_2014.pdf)
- [MF, aspecte privind aplicarea OMFP 1802/2014](https://mfinante.gov.ro/documents/35673/218917/GHIDVAR11aprilie2016.pdf)
- [ANAF Cluj, amortizarea fiscală, ianuarie 2025](https://static.anaf.ro/static/10/Cluj/cj_amortizare_27ian2025.pdf)
- [Pagina SAF-T ANAF (schemă, XSD, validator)](https://static.anaf.ro/static/10/Anaf/Informatii_R/saf_t.htm)
- [Pagina D406](https://static.anaf.ro/static/10/Anaf/Declaratii_R/406.html)
- [Ghidul contribuabilului D406](https://static.anaf.ro/static/10/Anaf/Informatii_R/SAF_T_Ghidul_D406_1712021.pdf)
- [Întrebări frecvente SAF-T v1.2](https://static.anaf.ro/static/10/Anaf/Informatii_R/Intrebari_rasp_specifice_SAF-T_v_1_2_200422.pdf)
- [Clarificare D406 active, 14.11.2022](https://static.anaf.ro/static/10/Anaf/Informatii_R/Clarificare_D406_14112022.pdf)
- [Pagina D101](https://static.anaf.ro/static/10/Anaf/Declaratii_R/101.html)
- [ANAF, material microîntreprinderi 2026](https://static.anaf.ro/static/10/Galati/micro.pdf)
- [ANAF Brașov, microîntreprinderi 2025](https://static.anaf.ro/static/10/Brasov/Brasov/micro_2025.pdf)

**Surse secundare**

- [Legeaz, Legea 227/2015](https://legeaz.net/monitorul-oficial-688-2015/legea-227-2015-codul-fiscal)
- [Norme metodologice, text integral (PortalContabilitate)](https://www.portalcontabilitate.ro/dbimg/files/Norme_metodologice.pdf)
- [OMFP 1802/2014, text integral (Auditeam)](https://auditeam.ro/wp-content/uploads/2016/07/OMFP-1802.pdf)
- [CECCAR Business Magazine, transferul de active](https://ceccarbusinessmagazine.ro/fiscalitatea-si-contabilitatea-transferului-de-active-partea-i-a1702)
- [CECCAR Business Review 5/2020, rezerve din reevaluare](https://www.ceccarbusinessreview.ro/descarca-articol/5Z3wyU5Sd3z1UXuSTxhtF-EAgZzzuaw3VfM18wbaIn0/)
- [Contabilul.ro, regimul fiscal al aportului de active](https://contabilul.manager.ro/a/27709/majorarea-capitalului-social-prin-aportul-de-active-care-este-regimul-fiscals.html)
- [Contabilul.ro, aport în natură](https://contabilul.manager.ro/a/21385/aport-in-natura-ce-implicatii-fiscale-si-contabile-apars.html)
- [Fiscalitatea.ro, reevaluare activ complet amortizat](https://www.fiscalitatea.ro/reevaluare-activ-complet-amortizat-19454/)
- [Thomson Reuters, D406 și D406T](https://www.thomsonreuters.com/en-us/help/onesource-indirect-tax/indirect-tax-compliance/saf-t/romania-saf-t-duk-validator-integration/declaration-types-d406-d406t)
- [Thomson Reuters, validarea fișierului SAF-T](https://www.thomsonreuters.com/en-us/help/onesource-indirect-tax/indirect-tax-compliance/saf-t/romania-saf-t-duk-validator-integration/validate-saf-t-xml-file)
- [anafpy, D406](https://anafpy.readthedocs.io/en/latest/anaf-reference/declaratii/forms/d406/)
- [SAP KBA 3585403](https://userapps.support.sap.com/sap/support/knowledge/en/3585403)
- [SoftOne, manual D406 (nomenclator mișcări active)](https://wikiromania.softone.ro/home/efactura-etransport-saft/saft/d406-saf-t-2/)
- [Keez, glosar D406](https://www.keez.ro/glosar/declaratia-informativa-d406)
- [StartupCafe, proiect modificare D101](https://startupcafe.ro/proiect-anaf-pentru-modificarea-declaratiei-privind-impozitul-pe-profit-formular-101-si-101-grup-fiscal-111569)

## Aplicarea în ERP (13.12.2026)

- Punctul 2: varianta defensivă. Modernizarea pe 130, predarea în OB pe 130, gruparea și divizarea fișelor pe 40.
- Punctul 3: făcut în Finanțe. Conturile de clasa 8 apar cu soldurile, postările lor nu; clasa 9 nu apare.
- Punctele 5a–5d: `IMF-APT` rămâne aport simplu, cu o singură valoare fiscală pe titlu (valoarea de aport); `668` rămâne; `768` intră în rezultatul fiscal pe regula generală.
- Punctul 6: programul aplică deja regula (transferul lunar al rezervei pe regimul TAX); nu se adaugă testul pe valoarea fiscală rămasă.
- Punctul 7: citirea A implicită, cu setarea firmei „Rezerva din reevaluare impozabilă la aport” pentru citirea B.
- Punctul 11: rămâne la Finanțe (C4), în dependențele planului (5.5).
- Punctul 1: făcut (13.12.2026), cu Java instalat. D406 active și D101 trec DUKIntegrator după corecturile din C4 nota C4.6c (secțiunile goale și `SupplierID` la D406 active; antetul și rândurile D101). Spațiul de nume `d406` e confirmat.
- Punctul 4: formulele F40 se reverifică la fiecare ordin anual.
