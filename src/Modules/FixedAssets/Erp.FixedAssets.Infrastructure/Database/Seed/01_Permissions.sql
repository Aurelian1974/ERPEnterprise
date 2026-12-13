-- Catalogul permisiunilor Mijloacelor fixe (02.15 M1 8): coduri tehnice fixe „FixedAssets.*”, comparate exact (SQL-21). MERGE pe Code (MIG-06).
-- Permisiunile documentelor M2–M7 se adauga odata cu partea care le foloseste.
SET NOCOUNT ON;
SET XACT_ABORT ON;

MERGE core.Permission AS target
USING (VALUES
    (N'FixedAssets.Configuration.View',    N'Configurarea mijloacelor fixe: grupele, regimurile, profilurile, pragul, seriile numerelor de inventar, etichetele, setările firmei'),
    (N'FixedAssets.Configuration.Manage',  N'Modificarea configurării mijloacelor fixe'),
    (N'FixedAssets.Classification.Manage', N'Catalogul HG 2139/2004: rândurile proprii și denumirile'),
    (N'FixedAssets.Nomenclature.Manage',   N'Modurile de obținere, motivele, stările fizice și formatele de etichetă'),
    (N'FixedAssets.UsefulLife.OutOfRange', N'Durată contabilă în afara intervalului clasei din catalog'),
    (N'FixedAssets.Book.Ifrs',             N'Documente și vederi pe regimul IFRS'),
    (N'FixedAssets.Asset.View',            N'Fișele mijloacelor fixe, fără valori'),
    (N'FixedAssets.Asset.ViewValues',      N'Valorile fișelor pe regimuri (de intrare, amortizată, rămasă)'),
    (N'FixedAssets.Asset.EditDescriptive', N'Câmpurile descriptive ale fișei și datele tehnice'),
    (N'FixedAssets.Intake.Create',         N'Intrările de mijloace fixe: ciorna'),
    (N'FixedAssets.Intake.Validate',       N'Validarea intrărilor de mijloace fixe'),
    (N'FixedAssets.Intake.Reverse',        N'Stornarea intrărilor de mijloace fixe'),
    (N'FixedAssets.Commissioning.Manage',  N'Procesele-verbale de recepție și punere în funcțiune (PIF), comisia și stornarea lor'),
    (N'FixedAssets.Construction.Manage',   N'Investițiile în curs: fișa, costurile, stornarea lor și decontarea pe mijloace fixe'),
    (N'FixedAssets.Opening.Import',        N'Preluarea inițială a fișelor din Excel (MFI-INI) și verificarea față de balanța de deschidere'),
    (N'FixedAssets.Label.Print',           N'Tipărirea și retipărirea etichetelor fișelor (cod de bare sau QR)'),
    (N'FixedAssets.Depreciation.View',     N'Planurile de amortizare, fișa de amortizare lunară și comparația contabil vs fiscal'),
    (N'FixedAssets.Depreciation.Generate', N'Generarea și simularea fișei de amortizare lunare, completarea planurilor'),
    (N'FixedAssets.Depreciation.Validate', N'Validarea fișei de amortizare lunare'),
    (N'FixedAssets.Depreciation.Reverse',  N'Stornarea fișei de amortizare lunare'),
    (N'FixedAssets.UsageReading.Enter',    N'Citirile lunare pentru amortizarea pe unități produse'),
    (N'FixedAssets.Forecast.View',         N'Proiecția amortizării pe anii următori'),
    -- M4 Operațiile (M4 8; pasul M4.1).
    (N'FixedAssets.Transfer.Create',         N'Bonurile de mișcare: ciorna'),
    (N'FixedAssets.Transfer.Validate',       N'Validarea și stornarea bonurilor de mișcare'),
    (N'FixedAssets.Transfer.ConfirmReceipt', N'Confirmarea primirii bunurilor mutate (responsabilul de loc doar ca primitor)'),
    (N'FixedAssets.ValueChange.Create',      N'Documentele de modificare a valorii (modernizare, depreciere, reevaluare, estimări, reclasificare): ciorna'),
    (N'FixedAssets.ValueChange.Validate',    N'Validarea documentelor de modificare a valorii'),
    (N'FixedAssets.Revaluation.Import',      N'Importul raportului evaluatorului în reevaluarea în masă'),
    (N'FixedAssets.Conservation.Manage',     N'Punerea în conservare și repunerea în funcțiune'),
    (N'FixedAssets.Restructure.Create',      N'Compunerea și descompunerea fișelor: ciorna'),
    (N'FixedAssets.Restructure.Validate',    N'Validarea compunerii și descompunerii fișelor'),
    (N'FixedAssets.Operation.Reverse',       N'Stornarea operațiilor (modificări de valoare, conservare, restructurare)'),
    -- M5 Ieșirile (M5 8; pasul M5.1).
    (N'FixedAssets.Disposal.Create',         N'Ieșirile de mijloace fixe (casare, donație, aport, trecere în obiecte de inventar): ciorna'),
    (N'FixedAssets.Disposal.Approve',        N'Aprobarea ieșirilor de mijloace fixe (casarea, trecerea în obiecte de inventar)'),
    (N'FixedAssets.Disposal.Validate',       N'Validarea ieșirilor de mijloace fixe'),
    (N'FixedAssets.Disposal.Reverse',        N'Stornarea ieșirilor de mijloace fixe'),
    -- M6 Obiectele de inventar în folosință (M6 8; pasul M6.1).
    (N'FixedAssets.InUse.View',              N'Vederea obiectelor de inventar în folosință'),
    (N'FixedAssets.InUse.Issue',             N'Darea în folosință a obiectelor de inventar'),
    (N'FixedAssets.InUse.Transfer',          N'Transferul obiectelor de inventar între persoane și locații'),
    (N'FixedAssets.InUse.Return',            N'Restituirea obiectelor de inventar în depozitarea obiectelor folosite'),
    (N'FixedAssets.InUse.WriteOff',          N'Casarea și lipsa obiectelor de inventar'),
    (N'FixedAssets.InUse.ConfirmReceipt',    N'Confirmarea primirii obiectelor de inventar („Bunurile mele”)'),
    (N'FixedAssets.Handover.Manage',         N'Predarea la plecarea angajatului'),
    (N'FixedAssets.ThirdParty.Manage',       N'Bunurile terților în folosința firmei'),
    -- M7 Inventarierea și rapoartele (M7 8; pasul M7.1).
    (N'FixedAssets.Count.View',              N'Inventarierea: vederea inventarelor, a liniilor și a listelor'),
    (N'FixedAssets.Count.Create',            N'Inventarierea: documentul, perimetrul și comisiile'),
    (N'FixedAssets.Count.Start',             N'Inventarierea: pornirea cu instantaneul și reîmprospătarea liniilor'),
    (N'FixedAssets.Count.Scan',              N'Inventarierea: scanarea și constatarea în locațiile comisiei'),
    (N'FixedAssets.Count.Resolve',           N'Inventarierea: rezolvarea diferențelor'),
    (N'FixedAssets.Count.Validate',          N'Inventarierea: validarea și închiderea, procesul-verbal'),
    (N'FixedAssets.Count.ForceUnfinished',   N'Inventarierea: validarea cu locații neîncheiate, cu motiv (jurnalizat)'),
    (N'FixedAssets.Reports.View',            N'Rapoartele mijloacelor fixe (registre, balanțe, tablou de bord)'),
    (N'FixedAssets.Reports.Statutory',       N'Situațiile statutare: situația activelor imobilizate, D406 active')
) AS source (Code, Description)
ON target.Code = source.Code
WHEN MATCHED AND target.Description <> source.Description THEN
    UPDATE SET Description = source.Description, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = 1
WHEN NOT MATCHED BY TARGET THEN
    INSERT (Code, ModuleCode, Description, CreatedBy)
    VALUES (source.Code, N'FixedAssets', source.Description, 1);
