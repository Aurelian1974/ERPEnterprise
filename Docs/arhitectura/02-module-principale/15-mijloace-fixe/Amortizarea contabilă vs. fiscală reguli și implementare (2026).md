# Amortizarea contabilă vs. fiscală: reguli și implementare (2026)

Dec 10, 2026 · @Aurelian

Amortizarea fiscală se calculează separat de cea contabilă, pe fiecare mijloc fix, după art. 28 din Codul fiscal: valoarea fiscală, durata normală din Catalog (HG 2139/2004) și metoda permisă pentru tipul bunului. În D101, amortizarea contabilă intră integral la cheltuieli nedeductibile (rd. 28), iar cea fiscală la deduceri (rd. 11). Autoturismele M1 sunt un caz special, cu plafon de 1.500 lei pe lună.

Nu sunt consultant fiscal autorizat. Punctele care merită confirmare înainte de implementare: aplicarea plafoanelor lunare când lunile dintr-un an închis se corectează prin profit și pierdere, numărarea anilor de funcționare la metoda degresivă și forma D101 aferentă anului 2026.

## Principiul: două evidențe paralele

Art. 28 alin. (17) cere ca deducerile de amortizare să se calculeze fără a lua în calcul amortizarea contabilă. Fiecare mijloc fix are deci un plan contabil și un plan fiscal, cu parametri proprii.

| Element | Evidența contabilă (OMFP 1802/2014) | Evidența fiscală (art. 28 Cod fiscal) |
| --- | --- | --- |
| Valoarea amortizabilă | Costul, eventual reevaluat, minus valoarea reziduală, pe componente dacă e cazul | Valoarea fiscală (art. 7 pct. 44): costul plus reevaluările contabile efectuate potrivit legii |
| Durata | Durata de utilizare economică stabilită de entitate | Durata normală din Catalogul aprobat prin HG 2139/2004 |
| Metoda | Liniară, degresivă, accelerată sau pe unitate de produs, după politica contabilă | Limitată pe tipuri de active (alin. 5): clădiri doar liniar, echipamente și calculatoare liniar, degresiv sau accelerat, restul liniar sau degresiv |
| Început | După politica contabilă | Luna următoare punerii în funcțiune (alin. 12 lit. a) |
| Plafonare | Nu există | Autoturisme M1: 1.500 lei pe lună (alin. 14) |
| La ieșire | Valoarea contabilă neamortizată trece la cheltuieli | Se deduce valoarea fiscală rămasă (alin. 17), cu excepțiile din alin. (14) |

Când parametrii coincid, cele două planuri dau aceeași sumă și ajustarea din D101 este zero. Orice diferență de valoare, durată, metodă sau lună de început produce o diferență temporară, care se închide la ieșirea bunului. Plafonul pentru autoturisme produce o diferență permanentă.

## Ce se amortizează fiscal

Un mijloc fix este amortizabil fiscal dacă îndeplinește trei condiții (art. 28 alin. 2):

- este folosit în producție, livrări, prestări, închiriere către terți sau administrare;
- are la intrare o valoare fiscală de cel puțin 5.000 lei. Pragul a crescut de la 2.500 lei prin OUG 8/2026, din anul fiscal 2026, și se actualizează anual cu inflația;
- are o durată normală de utilizare de peste un an.

Bunurile existente la 31.12.2025 cu valoare de intrare între 2.500 și 5.000 lei nu se reclasifică. Valoarea lor fiscală rămasă se recuperează pe durata normală rămasă (art. 45 alin. 21^3). Un bun sub prag poate fi totuși amortizat fiscal, dacă așa e tratat (alin. 21).

| Categorie | Exemple | Baza legală |
| --- | --- | --- |
| Amortizabile și ele | Investiții la bunuri închiriate sau concesionate; bunuri puse parțial în funcțiune; îmbunătățiri care măresc valoarea; amenajări de terenuri; active biologice | art. 28 alin. (3) |
| Neamortizabile | Terenuri; opere de artă; fond comercial; lacuri și bălți care nu provin din investiții; bunuri care nu se depreciază prin utilizare; case de odihnă, locuințe de protocol, nave și aeronave nefolosite în activitate; necorporale cu durată nedeterminată | art. 28 alin. (4) |

## Metode și durate fiscale

Metoda fiscală depinde de tipul activului, iar durata vine din Catalogul aprobat prin HG 2139/2004. Contribuabilul alege o durată din intervalul pe care îl dă Catalogul pentru fiecare cod.

| Tip de activ | Metode fiscale permise | Durată | Baza legală |
| --- | --- | --- | --- |
| Construcții | Liniară | Catalog | art. 28 alin. (5) lit. a) |
| Echipamente tehnologice (mașini, unelte, instalații), calculatoare și periferice | Liniară, degresivă sau accelerată | Catalog | art. 28 alin. (5) lit. b) |
| Echipamente noi din subgrupa 2.1 și active din subgrupa 2.4, puse în funcțiune în 2026 | Și superaccelerată | Catalog | art. 28 alin. (8^1)–(8^3) |
| Alte mijloace fixe, inclusiv mijloace de transport | Liniară sau degresivă | Catalog | art. 28 alin. (5) lit. c) |
| Programe informatice | Liniară sau degresivă | 3 ani | art. 28 alin. (9) |
| Brevete | Liniară, degresivă sau accelerată | Contract sau durată de utilizare | art. 28 alin. (9) |
| Alte necorporale (licențe, mărci, cheltuieli de dezvoltare) | Liniară | Contract sau durată de utilizare | art. 28 alin. (9) |
| Cheltuieli de constituire înregistrate ca necorporale | Liniară | Cel mult 5 ani | art. 28 alin. (11) |

Formulele de calcul:

- **Liniară:** cota 100 / durata normală, aplicată valorii fiscale de intrare (alin. 6).
- **Degresivă:** cota liniară înmulțită cu 1,5 pentru 2–5 ani, cu 2,0 pentru 6–10 ani și cu 2,5 peste 10 ani (alin. 7). Din anul 2 cota se aplică valorii rămase. În anul în care amortizarea degresivă devine egală sau mai mică decât valoarea rămasă împărțită la anii rămași, se trece la acest calcul liniar până la final. Baza fiscală este exemplul de la pct. 25 din Norme (HG 1/2016), nu textul art. 28, care dă doar coeficienții; vezi nota de mai jos.
- **Accelerată:** în primul an cel mult 50 % din valoarea fiscală. Apoi se împarte valoarea rămasă la durata rămasă (alin. 8).
- **Superaccelerată (doar 2026):** în primul an cel mult 65 % din valoarea fiscală. Apoi se împarte valoarea rămasă la durata rămasă. Pentru imobilizările în curs începute până la 31.12.2025 se aplică doar valorii puse în funcțiune în 2026.

**Nota despre metoda degresivă.** Regula de trecere la liniar are trei surse, cu valoare juridică diferită:

| Sursă | Ce spune | Se aplică fiscal? |
| --- | --- | --- |
| Codul fiscal, art. 28 alin. (7) | Doar coeficienții: 1,5 (2–5 ani), 2,0 (6–10 ani), 2,5 (peste 10 ani). Nu spune pe ce valoare se aplică cota și nici când se trece la liniar | Da |
| Norme HG 1/2016, pct. 25 | Exemplu: 350.000 lei, 10 ani, cotă 20 %. Anii 1–5 se calculează degresiv pe valoarea rămasă; din anul 6, 114.688 lei se împarte la 5 ani (22.937,6 lei/an). Fără o frază explicită despre regulă | Da: e singura sursă fiscală pentru bază și trecere |
| HG 909/1997 (normele Legii 15/1994), varianta AD1 | Regula explicită: aceeași cotă pe valoarea rămasă până în anul în care amortizarea e egală sau mai mică decât valoarea rămasă împărțită la anii rămași, apoi liniar | Nu direct: art. 28 alin. (25) exclude Legea 15/1994 de la calculul fiscal (cu excepția art. 8). Rămâne referința contabilă |

Cele două surse dau același rezultat. În exemplul din Norme, în anul 6 cele două calcule sunt egale (114.688 × 20 % = 114.688 / 5), deci e indiferent dacă criteriul e „mai mic” sau „mai mic sau egal”. Varianta AD2 din HG 909/1997 (cu uzură morală) nu are corespondent fiscal.

Două diferențe de care trebuie să țină cont codul:

- **Coeficientul la 5 ani:** Codul fiscal dă 1,5 pentru 2–5 ani și 2,0 pentru 6–10 ani. HG 909/1997 dă 2,0 pentru „între 5 și 10 ani”, deci se suprapune la 5 ani. Pentru planul fiscal se folosește Codul fiscal.
- **Ani de funcționare, nu ani calendaristici:** exemplul lucrează pe ani de funcționare. Recomandarea mea pentru ERP, fără bază legală explicită: anii se numără în perioade de 12 luni de la luna de început, iar amortizarea lunară = amortizarea anului de funcționare / 12. Testul de trecere se face la începutul fiecărui an de funcționare.

Cine aplică scutirea de impozit pe profitul reinvestit nu poate alege metoda accelerată sau superaccelerată pentru acele active (art. 22 alin. 9). Excepție în 2026: metoda accelerată e permisă pentru subgrupa 2.1, calculatoare și periferice.

## Reguli de calcul

Amortizarea fiscală începe în luna următoare punerii în funcțiune și se calculează lunar pe fiecare mijloc fix. Art. 28 alin. (12) adaugă reguli pentru situații speciale.

| Situație | Regula fiscală | Baza legală |
| --- | --- | --- |
| Punere în funcțiune | Amortizarea începe în luna următoare, cu metoda aleasă | alin. (12) lit. a) |
| Conservare | Valoarea fiscală rămasă la intrarea în conservare se recuperează pe durata normală rămasă, din luna următoare ieșirii din conservare, cu o cotă recalculată; depinde de politica contabilă | alin. (12) lit. k) |
| Seturi, loturi, un singur corp | Se amortizează pe valoarea întregului | alin. (12) lit. m) |
| Componente cu durată diferită | Se pot amortiza separat | alin. (12) lit. n) |
| Înlocuirea unei componente | Valoarea fiscală neamortizată a părții înlocuite e deductibilă; valoarea fiscală a activului se recalculează | alin. (18) |
| Subvenție scăzută din valoarea activului | Valoarea rezultată e și valoarea fiscală | alin. (13) |
| Reorganizări (fuziuni, divizări) | Beneficiarul continuă regimul de amortizare anterior | alin. (12) lit. l) |

**Reevaluări.** Reevaluările contabile făcute potrivit legii intră în valoarea fiscală (art. 7 pct. 44 lit. c), deci creșterea mărește amortizarea fiscală. Rezerva din reevaluare se impozitează pe măsură ce surplusul e dedus prin amortizare sau la scăderea din gestiune (art. 26 alin. 6). Cheltuiala dintr-o descreștere la reevaluare e nedeductibilă (art. 25 alin. 4 lit. l).

**Legea 15/1994.** Nu se aplică la calculul rezultatului fiscal, cu excepția art. 8. Din 2026, OUG 8/2026 a eliminat excepția pentru art. 3 alin. (2) lit. a), legată de prag (art. 28 alin. 25).

### Amortizare pentru luni dintr-un an fiscal închis

Când amortizarea unor luni dintr-un an fiscal deja închis (de exemplu după un PIF înregistrat cu întârziere) se înregistrează abia în anul curent, efectul fiscal urmează modul în care eroarea se corectează contabil (art. 19 alin. 3 Cod fiscal).

| Corectare contabilă (OMFP 1802/2014, pct. 67) | Efect fiscal (art. 19 alin. 3) | Ce face ERP-ul |
| --- | --- | --- |
| Pe seama rezultatului reportat, cont 1174: obligatoriu pentru erorile semnificative (alin. 2), opțional pentru cele nesemnificative (alin. 3) | lit. a): se ajustează rezultatul fiscal al anului la care se referă eroarea și se depune D101 rectificativă pentru acel an | Amortizarea fiscală a lunilor vechi intră în rd. 11 al anului lor; anul curent nu o primește |
| Pe seama contului de profit și pierdere: permis doar pentru erorile nesemnificative, dacă politicile contabile aprobate prevăd asta (alin. 3) | lit. b): corecția intră în rezultatul fiscal al anului în care se face | Lunile vechi intră în rd. 28 și rd. 11 ale anului curent |

Limitele rectificativei, din Codul de procedură fiscală:

- **Termen:** declarația se poate corecta doar în termenul de prescripție (art. 105). Termenul este de 5 ani și începe la 1 iulie al anului următor celui pentru care se datorează impozitul (art. 110).
- **Inspecție:** după anularea rezervei verificării ulterioare declarația nu mai poate fi corectată, în afara excepțiilor din cod. Rectificativele depuse în timpul unei inspecții pentru perioadele verificate nu sunt luate în considerare.
- **Pierderi fiscale:** o rectificativă pentru un an în pierdere schimbă pierderea de reportat, deci și D101 din anii următori care au folosit-o.

Plafonul lunar (de exemplu 1.500 lei la autoturisme) se aplică pe luna la care se referă amortizarea, pe oricare dintre cele două căi. Calea b) mută doar anul în care se deduce. Aceasta e interpretarea mea: art. 19 alin. (3) lit. b) nu spune nimic explicit despre plafoanele lunare.

**Pentru ERP:** fiecare linie din registrul fiscal reține luna de referință și luna înregistrării, plus calea de corectare (1174 sau profit și pierdere). Calea 1174 generează o rectificativă pentru anul de referință, cu verificarea termenului de prescripție. Cealaltă cale include sumele în D100/D101 din anul curent.

## Deduceri speciale și limitări

Câteva categorii au un regim diferit de regula generală, în ambele sensuri.

| Caz | Regim fiscal | Baza legală |
| --- | --- | --- |
| Mijloace fixe pentru prevenirea accidentelor de muncă și a bolilor profesionale | Deducere integrală la punerea în funcțiune sau amortizare normală, la alegere | art. 28 alin. (20); D101 rd. 11.1 |
| Mijloace fixe pentru cabinete medicale | Deducere integrală la punerea în funcțiune sau amortizare normală, la alegere | art. 28 alin. (20); D101 rd. 11.2 |
| Bunuri sub pragul de 5.000 lei | Cheltuială la darea în folosință sau amortizare, dacă sunt tratate ca mijloace fixe | art. 28 alin. (21); D101 rd. 11.3 |
| Locuințe de serviciu | Amortizare deductibilă doar până la suprafața din Legea locuinței nr. 114/1996 | art. 28 alin. (12) lit. i) |
| Autoturisme M1 | Amortizare deductibilă până la 1.500 lei pe lună per vehicul, cu excepții | art. 28 alin. (14); detaliat mai jos |
| Active cu scutire de impozit pe profitul reinvestit | Fără metodă accelerată sau superaccelerată, cu excepția din 2026 | art. 22 alin. (9) |
| Bunuri nefolosite în activitatea economică | Amortizare nedeductibilă, pentru că nu e o cheltuială făcută în scopul activității | art. 25 alin. (1); art. 28 alin. (4) lit. g) |

Evaluarea mea pentru rândul cu bunurile nefolosite: regula generală din art. 25 alin. (1) acoperă cazul, dar fiecare situație trebuie documentată.

## Ieșirea din gestiune

La vânzare sau casare se deduce valoarea fiscală rămasă, adică valoarea fiscală minus amortizarea fiscală cumulată, nu valoarea contabilă neamortizată (art. 28 alin. 17). Excepția sunt autoturismele din alin. (14), unde se aplică pct. 27 din Norme (vezi mai jos).

- **Vânzare:** venitul din vânzare e impozabil. Cheltuiala deductibilă este valoarea fiscală rămasă.
- **Casare:** valoarea fiscală rămasă e deductibilă, ca o cheltuială făcută în scopul activității.
- **Înlocuirea unei componente:** valoarea fiscală neamortizată a părții înlocuite e deductibilă, iar valoarea fiscală a activului se recalculează (alin. 18). Dacă durata de utilizare era deja împlinită, o comisie tehnică sau un expert stabilește o durată nouă (alin. 19).
- **Bun reevaluat:** rezerva din reevaluare rămasă neimpozitată devine impozabilă la scăderea din gestiune (art. 26 alin. 6).

**Pentru ERP:** la ieșire se închid ambele planuri. Diferența cumulată între amortizarea contabilă și cea fiscală se recuperează automat, pentru că D101 primește valoarea contabilă rămasă la rd. 28 și valoarea fiscală rămasă la rd. 11.

## Raportarea în D101

D101 (formularul aprobat prin OPANAF 206/2025) nu cere diferența dintre amortizări. Amortizarea contabilă se scoate integral ca nedeductibilă, iar cea fiscală se scade integral ca deducere.

| Rând | Denumire | Ce se trece din registrul de mijloace fixe |
| --- | --- | --- |
| rd. 8 | Elemente similare veniturilor | Rezerva din reevaluare care devine impozabilă în perioadă (art. 26 alin. 6) |
| rd. 11 | Amortizare fiscală | Amortizarea fiscală conform art. 28, inclusiv valoarea fiscală rămasă a bunurilor ieșite și plafonarea pentru autoturisme |
| rd. 11.1 | din care: mijloace fixe pentru prevenirea accidentelor și bolilor profesionale | Deducerea integrală din alin. (20) |
| rd. 11.2 | din care: mijloace fixe pentru cabinete medicale | Deducerea integrală din alin. (20) |
| rd. 11.3 | din care: mijloace fixe sub pragul fiscal | Bunurile din alin. (21) |
| rd. 28 | Cheltuieli cu amortizarea contabilă | Toată amortizarea înregistrată în contabilitate, plus valoarea contabilă rămasă a bunurilor ieșite |
| rd. 33 | Alte cheltuieli nedeductibile | Descreșterile din reevaluare (art. 25 alin. 4 lit. l), dacă sunt înregistrate pe cheltuieli |

Un rând la care trebuie atenție: dacă rd. 28 conține deja amortizarea contabilă întreagă, diferențele de amortizare nu se trec și la rd. 33, altfel sunt numărate de două ori.

Formularul e cel pentru anul 2025, depus în 2026. Pentru D101 pe 2026, depus în 2027, trebuie verificat dacă apare un ordin nou, de exemplu cu un rând pentru amortizarea superaccelerată.

## Contribuabili vizați

Ajustarea dintre amortizarea contabilă și cea fiscală contează doar unde există un rezultat fiscal: la plătitorii de impozit pe profit și la persoanele fizice în sistem real.

| Contribuabil | Se aplică? | Observații |
| --- | --- | --- |
| Plătitor de impozit pe profit | Da | D100 trimestrial cumulat, D101 anual |
| Microîntreprindere | Nu, cât timp e micro | Impozit de 1 % pe venit în 2026, fără rezultat fiscal și fără D101. Peste plafonul de 100.000 euro trece la impozit pe profit din trimestrul depășirii |
| PFA în sistem real | Da | Amortizarea fiscală după regulile din Titlul II, prin art. 68; plafonul de 1.500 lei pentru autoturisme se aplică și aici |

**Pentru ERP:** planul fiscal se calculează pentru toate entitățile, ca evidență paralelă. Intră în D100/D101 doar pentru trimestrele în care firma plătește impozit pe profit. O micro care trece la profit în cursul anului are astfel valorile fiscale gata calculate.

## Model de date pentru ERP

Fiecare mijloc fix are un registru fiscal separat de cel contabil, calculat lunar și păstrat pe toată viața bunului. Rezultatul lunar se agregă apoi în D100 și D101.

| Câmp sau tabel | Conținut | Folosit pentru |
| --- | --- | --- |
| Cod Catalog (HG 2139/2004) | Grupa, subgrupa și intervalul de durată | Metodele permise, superaccelerata (2.1, 2.4), validarea duratei |
| Valoare fiscală de intrare | Cost plus reevaluări recunoscute, minus subvenții scăzute din valoare | Baza de calcul |
| Metodă și durată fiscală | Alese separat de cele contabile, validate pe tipul activului | Calculul lunar |
| Data PIF și luna de început | Luna următoare PIF | Începutul amortizării fiscale |
| Perioade de conservare | De la – până la, cu recalcularea cotei la ieșire | Suspendarea și reluarea amortizării |
| Marcaje de regim | Deducere integrală (11.1, 11.2, 11.3), autoturism M1 și excepții, locuință de serviciu, profit reinvestit, nefolosit în activitate | Plafonări și rândurile D101 |
| Linii lunare | Amortizare fiscală calculată, sumă deductibilă, sumă nedeductibilă, cumulat | D100/D101 și calculul de la ieșire |
| Reevaluări | Dată, diferență, rezervă rămasă neimpozitată | rd. 8 și valoarea fiscală |
| Tabel de parametri legali | Prag, plafoane, coeficienți, cote maxime pe primul an, fiecare cu `valid_from` / `valid_to` | Regulile din perioada fiscală a fiecărei luni |

Regula de citire a parametrilor: se folosește valoarea în vigoare în luna la care se referă amortizarea. Excepție fac măsurile legate explicit de data PIF, cum sunt superaccelerata (PIF în 2026) și pragul de 5.000 lei (verificat la intrare).

## Caz special: autoturisme M1 (art. 28 alin. 14)

La autoturismele M1, amortizarea fiscală se calculează după regulile generale de mai sus și apoi se plafonează la 1.500 lei pe lună pentru fiecare vehicul. Limita de 50 % din art. 25 alin. (3) lit. l) nu se aplică amortizării. La 2.500 lei/lună amortizare contabilă, deductibil = 1.500 lei, nedeductibil = 1.000 lei.

### Plafonul: 1.500 lei pe lună, art. 28 alin. (14)

Singurul plafon în vigoare este cel lunar. Art. 28 alin. (14) privește mijloacele de transport de persoane din categoria M1, cu cel mult 9 scaune inclusiv al șoferului: amortizarea e deductibilă până la 1.500 lei pe lună pentru fiecare vehicul.

- Nu există în Codul fiscal un plafon pe valoarea de intrare.
- Alin. (12) lit. h) nu se aplică acestor vehicule, deci nu se pot amortiza în funcție de kilometri sau ore de funcționare.
- Efect implicit: cu regula de la ieșire (pct. 27 din Norme), deducerea totală pe viața bunului nu poate depăși 1.500 × durata normală în luni. La 60 de luni ies 90.000 lei, la 72 de luni 108.000 lei, deci o durată mai lungă mărește deducerea totală.

### Plafonul și limita de 50 %: nu se combină

Amortizarea se plafonează la 1.500 lei, fără reducere de 50 %. Ultima frază din art. 25 alin. (3) lit. l) prevede că cheltuielile supuse limitării „nu includ cheltuielile privind amortizarea”.

| Variantă | Calcul la 2.500 lei/lună | Deductibil | Corect |
| --- | --- | --- | --- |
| A: plafon, apoi 50 % | min(2.500; 1.500) × 50 % | 750 lei | Nu |
| B: 50 %, apoi plafon | min(2.500 × 50 %; 1.500) | 1.250 lei | Nu |
| Corect: doar plafonul | min(2.500; 1.500) | 1.500 lei | Da |

Limita de 50 % se aplică doar cheltuielilor de funcționare: combustibil, reparații, asigurări și altele asemenea.

### Perioada de plafonare: luna la care se referă amortizarea

Plafonul se aplică fiecărei luni de amortizare fiscală, nu lunii în care se face înregistrarea. Art. 28 alin. (17) cere ca amortizarea fiscală să se calculeze independent de cea contabilă, iar ea curge lunar din luna următoare PIF.

- Exemplu: un PIF înregistrat cu 3 luni întârziere, cu 2.500 lei pe lună, dă un deductibil de 3 × 1.500 = 4.500 lei, nu de 1.500 lei.
- Dacă cele 3 luni sunt în același an fiscal, totalul e corect în D100 și D101, care se calculează cumulat.
- Dacă o parte din luni ține de un an fiscal închis, anul în care se deduce depinde de corectarea contabilă: prin 1174, rectificativă pentru anul acela; prin profit și pierdere, anul curent (art. 19 alin. 3). Detalii în secțiunea despre luni dintr-un an fiscal închis, la regulile de calcul. Plafonul rămâne 1.500 lei pe fiecare lună de referință.

### Valoarea plafonului și data de referință

În 2026 plafonul este 1.500 lei pe lună, nemodificat din 1 februarie 2013.

- 1 februarie 2013: plafonul a intrat în vigoare (OG 8/2013) și s-a aplicat și autoturismelor cumpărate înainte de această dată.
- 2016: Legea 227/2015 (Codul fiscal actual) l-a preluat în art. 28 alin. (14).
- 2026: OUG 8/2026 a ridicat pragul pentru mijloace fixe de la 2.500 la 5.000 lei. Plafonul de 1.500 lei a rămas neschimbat.
- Amortizarea superaccelerată din OUG 8/2026 privește doar subgrupele 2.1 și 2.4. Autoturismele sunt în subgrupa 2.3, deci nu sunt vizate.

**Data de referință.** Contează luna la care se referă amortizarea, după legea în vigoare în perioada fiscală respectivă, nu data PIF. Excepția apare doar dacă actul de modificare are dispoziții tranzitorii. Precedentul din 2013 a aplicat plafonul nou și mașinilor deja existente.

**Pentru ERP:** plafonul se ține într-un tabel de parametri cu `valid_from` / `valid_to` pe luna amortizării. O regulă pe data PIF se adaugă doar dacă o lege viitoare o cere.

**Limita verificării.** Copia consolidată a Codului fiscal citită pe static.anaf.ro are ca ultimă actualizare Legea 358/2015, deci reflectă forma inițială a art. 28 alin. (14). Starea din 2026 se sprijină pe sinteze ANAF și surse de specialitate din 2026. Verifică forma consolidată pe legislatie.just.ro înainte de a fixa valoarea în cod.

### Vehicule vizate și excepții: două teste separate

Plafonul de 1.500 lei și limita de 50 % au criterii de încadrare diferite și se evaluează separat.

| Criteriu | Plafon 1.500 lei (art. 28 alin. 14) | Limită 50 % (art. 25 alin. 3 lit. l) |
| --- | --- | --- |
| Vehicule | Doar categoria M1, cel mult 9 scaune cu al șoferului | Orice vehicul rutier motorizat cu MMA ≤ 3.500 kg și ≤ 9 scaune, nefolosit exclusiv în activitate |
| Cheltuieli vizate | Doar amortizarea | Toate cheltuielile, în afară de amortizare |
| Excepții | a) urgență, pază, curierat; b) agenți de vânzări și achiziții, test drive, demonstrații; c) transport de persoane cu plată, taxi; d) servicii cu plată: închiriere, leasing operațional, școli de șoferi | Aceleași categorii, plus vehiculele ținute ca mărfuri |
| Sursa datelor în ERP | Categoria și numărul de scaune din cartea de identitate; excepția marcată de contabil | MMA și numărul de scaune din cartea de identitate; utilizarea exclusivă sau excepția marcată de contabil |

Definițiile pentru limita de 50 % vin din pct. 68 al Normelor de TVA, prin trimiterea de la pct. 16 din Norme.

Cazuri pe care trebuie să le acopere codul:

- **N1 sub 3,5 t, folosit mixt:** cheltuielile de funcționare se deduc 50 %, dar amortizarea integral, pentru că N1 nu este M1.
- **M1 folosit exclusiv în activitate, cu foaie de parcurs, fără excepție:** cheltuielile de funcționare se deduc 100 %, dar amortizarea rămâne plafonată la 1.500 lei.

**Pentru ERP:** se fac două marcaje separate, fiecare cu perioadă de valabilitate și justificare: excepție de la plafon și utilizare exclusivă sau excepție de la 50 %. Valori implicite: un M1 fără marcaj e plafonat; un vehicul de cel mult 3,5 t fără marcaj de utilizare exclusivă primește 50 % la cheltuielile de funcționare.

### Autoturismele în D101: exemplu

D101 cere valorile brute pe două rânduri, nu diferența pe un rând de cheltuieli nedeductibile.

| Rând | Denumire | Ce se trece | Exemplu la 2.500 lei/lună |
| --- | --- | --- | --- |
| rd. 28 | Cheltuieli cu amortizarea contabilă | Toată amortizarea înregistrată în contabilitate, plus valoarea neamortizată a mijloacelor fixe scoase din evidență | 2.500 |
| rd. 11 | Amortizare fiscală | Amortizarea fiscală determinată conform art. 28, inclusiv valoarea rămasă la ieșire; art. 28 conține și alin. (14), deci suma e plafonată | 1.500 |
| rd. 33 | Alte cheltuieli nedeductibile | Nimic pentru amortizare dacă rd. 28 conține deja amortizarea contabilă întreagă | 0 |

Efectul net este +1.000 lei la baza impozabilă. Dacă se trec 1.000 lei și la rd. 33, diferența e numărată de două ori.

Formularul de mai sus e cel pentru anul 2025, depus în 2026. Pentru D101 pe anul 2026, depus în 2027, trebuie verificat dacă apare un ordin nou: OUG 8/2026 a modificat mai multe elemente ale impozitului pe profit.

### Ieșirea autoturismului: vânzare sau casare

La scăderea din gestiune, valoarea rămasă neamortizată a unui M1 e deductibilă cel mult cât 1.500 lei × numărul de luni rămase din durata normală (pct. 27 din Norme). Excesul e nedeductibil, iar limita de 50 % nu se aplică.

- Limita contează doar dacă amortizarea lunară depășea 1.500 lei.
- La un N1, valoarea rămasă se deduce integral.
- La autoturismele din alin. (14), câștigul sau pierderea nu se calculează pe valoarea fiscală minus amortizarea fiscală (art. 28 alin. 17).

| Element | Valoare |
| --- | --- |
| Valoare de intrare | 144.000 lei |
| Durată normală | 72 luni (2.000 lei/lună) |
| Luni amortizate la ieșire | 44 |
| Valoare rămasă | 56.000 lei |
| Luni rămase | 28 |
| Deductibil (28 × 1.500) | 42.000 lei |
| Nedeductibil | 14.000 lei |
| D101 | rd. 28 = 56.000 lei; rd. 11 = 42.000 lei |

**Pentru ERP:** pentru fiecare vehicul se rețin durata normală fiscală, lunile deja amortizate și lunile rămase. Dacă durata se schimbă pe parcurs, se schimbă și formula de la ieșire.

## Surse

Pagini consultate integral:

- [Codul fiscal, Legea 227/2015, copie consolidată ANAF](https://static.anaf.ro/static/10/Anaf/legislatie/L_227_2015.htm): art. 25 alin. (3) lit. l), art. 28 alin. (12), (14), (17); ultima actualizare indicată: Legea 358/2015
- [Formularul D101 și instrucțiunile, OPANAF 206/2025](https://static.anaf.ro/static/10/Anaf/formulare/101_OPANAF_206_2025.pdf)
- [ANAF, material informativ privind deductibilitatea cheltuielilor auto](https://static.anaf.ro/static/10/Galati/Vrancea/Deduct-ch-auto.pdf)
- [Fiscalitatea.ro, anunț ANAF privind deductibilitatea amortizării fiscale (pct. 27 din Norme)](https://www.fiscalitatea.ro/anunt-anaf-deductibilitate-amortizare-fiscala-15863/)
- [KPMG, sinteza OUG 8/2026](https://assets.kpmg.com/content/dam/kpmgsites/ro/pdf/2026/Ordonanta-8-2026RO.pdf.coredownload.inline.pdf)
- [AJFP Brașov, modificările Titlului II aduse de OUG 8/2026 (text înainte/după)](https://static.anaf.ro/static/10/Brasov/Brasov/legea_227_II.pdf)
- [Norme metodologice, HG 1/2016, copie ANAF (pct. 25: exemplul pentru amortizarea degresivă)](https://static.anaf.ro/static/10/Anaf/legislatie/HG_1_2016_norme%20CF.pdf)
- [AJFP Cluj, material informativ privind amortizarea, ianuarie 2025](https://static.anaf.ro/static/10/Cluj/cj_amortizare_27ian2025.pdf)

Surse secundare, consultate doar prin fragmente din rezultatele căutării (de confirmat):

- [ContApp, leasing la PFA în 2026 (plafonul de 1.500 lei în 2026)](https://contapp.ro/blog/inregistrarea-leasingului-la-pfa/)
- [ContApp, vânzarea autoturismului din PFA (exemplul de la ieșirea bunului)](https://contapp.ro/blog/vanzare-autoturism-neamortizat-pfa/)
- [InfoTVA, modificările din 2013 privind amortizarea mijloacelor de transport](https://infotva.manager.ro/articole/legislatie/noutati-2013-modificari-privind-amortizarea-mijloacelor-de-transport-6792.html)
- [Contabilul.ro, mijloace de transport și modificarea duratei de amortizare](https://contabilul.manager.ro/a/9269/amortizare-mijloace-de-transport-cum-procedam-pentru-modificarea-duratei-de-amortizares.html)
- [Financiarul.ro, plafonul micro de 100.000 euro în 2026](https://financiarul.ro/companii/100-000-de-euro-este-plafonul-micro-in-2026-cum-se-verifica/)
- [Fiscalitatea.ro, reevaluarea clădirilor și valoarea fiscală (art. 7 pct. 44 lit. c, art. 26 alin. 6)](https://www.fiscalitatea.ro/reevaluarea-cladirilor-pentru-refacerea-capitalurilor-proprii-inregistrari-contabile-efect-asupra-activului-net-si-tratament-fiscal-25103/)
- [Contabilul.ro, amortizarea superaccelerată introdusă prin OUG 8/2026](https://contabilul.manager.ro/a/36/amortizare-accelerata.html)
- [Fiscalitatea.ro, durate normale conform HG 2139/2004](https://www.fiscalitatea.ro/amortizarea-mijloacelor-fixe-ce-trebuie-sa-stii-in-2025-24252/)
- [HG 909/1997, normele Legii 15/1994 (variantele AD1 și AD2)](https://www.afahc.ro/ro/informari/posturi_vacante_2016/legislatie/HG%20909_1997.pdf)
- [Fiscalitatea.ro, vechile Norme pct. 71 (HG 44/2004): același exemplu degresiv](https://www.fiscalitatea.ro/titlul-ii-capitolul-ii-pct-71-861-282/)
- [Contabilul.ro, corectarea erorilor și art. 19 alin. (3) Cod fiscal (D101 rectificativă, art. 105 și 110 CPF)](https://contabilul.manager.ro/a/29581/impozit-pe-profit-declarat-eronat-cum-se-corecteaza-erorile-contabile.html)
- [Contabilul.ro, amortizare omisă în anii anteriori: 1174 și D101 rectificativă](https://contabilul.manager.ro/a/4330/omisiune-inregistrari-amortizare-fiscala-inregistrari-contabile.html)
- [Contzilla, răspuns ANAF despre corectarea declarațiilor în termenul de prescripție](https://www.contzilla.ro/corectarea-declaratiilor-fiscale-speta-anaf/)
