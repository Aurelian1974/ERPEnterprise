-- Catalogul permisiunilor Achizitiilor (02.04, A1 8): coduri tehnice fixe „Purch.*”, comparate exact (SQL-21). MERGE pe Code (MIG-06);
-- seed-ul purch ruleaza dupa cel al Nucleului (ordinea modulelor). Permisiunile partilor A2–A7 se adauga cu partile lor.
SET NOCOUNT ON;
SET XACT_ABORT ON;

MERGE core.Permission AS target
USING (VALUES
    (N'Purch.SupplierTerms.View',   N'Condițiile comerciale ale furnizorilor în firmă și achizitorii responsabili'),
    (N'Purch.SupplierTerms.Manage', N'Modificarea condițiilor comerciale ale furnizorilor, tab-ul Achiziții din fișa partenerului'),
    (N'Purch.Supplier.Block',       N'Blocarea și deblocarea furnizorului pentru comenzi noi'),
    (N'Purch.SupplierItem.Manage',  N'Catalogul furnizorului, regulile de potrivire și maparea UM-urilor'),
    (N'Purch.PriceList.View',       N'Listele de prețuri ale furnizorilor'),
    (N'Purch.PriceList.Manage',     N'Crearea, importul și activarea listelor de prețuri ale furnizorilor'),
    (N'Purch.Settings.Manage',      N'Setările de achiziții ale firmei'),
    (N'Purch.Buyer.Manage',         N'Achizitorii responsabili pe furnizor și pe grupă de articole'),
    (N'Purch.Order.View',           N'Comenzile la furnizor ale firmei'),
    (N'Purch.Order.Manage',         N'Crearea, modificarea și trimiterea spre aprobare a comenzilor la furnizor'),
    (N'Purch.Order.Send',           N'Trimiterea comenzilor aprobate către furnizor'),
    (N'Purch.Order.Cancel',         N'Anularea comenzilor la furnizor'),
    (N'Purch.Order.EditVat',        N'Schimbarea cotei de TVA pe linia comenzii (taxare inversă, scutiri)'),
    (N'Purch.Approval.Manage',      N'Regulile de aprobare ale achizițiilor (praguri, niveluri, aprobatori)'),
    (N'Purch.DeliveryNote.Manage',  N'Înregistrarea și anularea avizelor furnizorilor'),
    (N'Purch.Receipt.View',         N'NIR-urile gestiunilor la care are acces (prețurile doar cu Purch.PriceList.View)'),
    (N'Purch.Receipt.Edit',         N'Crearea NIR-urilor, numărarea, diferențele și procesul-verbal'),
    (N'Purch.Receipt.Validate',     N'Validarea NIR-urilor'),
    (N'Purch.Receipt.Reverse',      N'Stornarea NIR-urilor nefacturate'),
    (N'Purch.Receipt.EditPrice',    N'Prețul pe NIR fără comandă sau diferit de sursă'),
    (N'Purch.Receipt.AcceptOverTolerance', N'Acceptarea unui plus peste toleranță, cu motiv'),
    (N'Purch.Receipt.AcceptShortShelfLife', N'Acceptarea unui lot cu termen rămas sub prag'),
    (N'Purch.Receipt.NoSupplierDoc', N'NIR fără document al furnizorului'),
    (N'Purch.ReceiptCommittee.Manage', N'Comisia de recepție a gestiunii'),
    (N'Purch.Return.Edit',          N'Returul la furnizor din NIR'),
    (N'Purch.Return.Validate',      N'Validarea returului la furnizor'),
    (N'Purch.Return.Manual',        N'Returul la furnizor fără NIR'),
    -- Facturile de furnizor (A5 8).
    (N'Purch.Inbox.View',           N'Inbox-ul e-Factura: vizualizarea facturilor primite'),
    (N'Purch.Inbox.Process',        N'Inbox-ul e-Factura: potrivire, ignorare, respingere comercială, legare'),
    (N'Purch.Invoice.View',         N'Facturile de furnizor ale firmei'),
    (N'Purch.Invoice.Edit',         N'Crearea și modificarea ciornelor de facturi și proforme'),
    (N'Purch.Invoice.Validate',     N'Validarea facturilor de furnizor'),
    (N'Purch.Invoice.Reverse',      N'Stornarea internă a unei facturi înregistrate greșit'),
    (N'Purch.Invoice.DecideDifferences', N'Decizia pe diferențele de potrivire comandă–NIR–factură'),
    (N'Purch.Invoice.EditVat',      N'Tipul de operațiune TVA și procentul deductibil pe linia facturii'),
    (N'Purch.Invoice.ValidateWithoutSpv', N'Validarea unei facturi interne fără e-Factura, când setarea blochează'),
    (N'Purch.Invoice.ValidateBeforeApproval', N'Validarea de urgență înaintea aprobării (plata rămâne blocată)'),
    (N'Purch.CostSplitTemplate.Manage', N'Șabloanele de repartizare pe centre de cost'),
    (N'Purch.Customs.View',          N'Consultarea DVI-urilor'),
    (N'Purch.Customs.Edit',          N'Înregistrarea și corectarea DVI-urilor în ciornă'),
    (N'Purch.Customs.Validate',      N'Validarea DVI-urilor'),
    (N'Purch.Customs.Reverse',       N'Stornarea DVI-urilor'),
    (N'Purch.CustomsTariff.Manage',  N'Ratele de taxe vamale, preferențiale și antidumping, grupurile de țări'),
    (N'Purch.LandedCost.Edit',       N'Costurile NIR-ului de import și repartizarea costurilor de achiziție (CA-NIR)'),
    (N'Purch.LandedCost.Validate',   N'Validarea repartizărilor de costuri de achiziție'),
    (N'Purch.ImportShipment.Manage', N'Dosarele de import'),
    (N'Purch.Request.Create',        N'Referate proprii: creare, trimitere, retragere, anulare din ciornă'),
    (N'Purch.Request.ViewAll',       N'Toate referatele firmei și crearea în numele altui utilizator'),
    (N'Purch.Need.Manage',           N'Calculul, editarea și validarea necesarului; generarea cererilor de ofertă'),
    (N'Purch.Rfq.Manage',            N'Cereri de ofertă și oferte furnizori'),
    (N'Purch.Quotation.Award',       N'Atribuirea ofertelor'),
    (N'Purch.Report.View',           N'Rapoartele de achiziții (în vizibilitatea achizitorului)'),
    (N'Purch.Report.ViewValue',      N'Valorile din rapoartele de achiziții'),
    (N'Purch.Performance.View',      N'Performanța furnizorilor: fișa, clasamentul, propunerile de termen'),
    (N'Purch.Performance.Settings',  N'Ponderile scorului, pragurile claselor și criteriile de evaluare'),
    (N'Purch.SupplierEvaluation.Edit', N'Evaluările furnizorilor: notarea criteriilor, decizia propusă, planul de acțiuni'),
    (N'Purch.SupplierEvaluation.Approve', N'Aprobarea evaluărilor furnizorilor'),
    (N'Purch.SupplierEvaluation.Campaign', N'Campaniile de evaluare a furnizorilor'),
    (N'Purch.LeadTime.Accept',       N'Acceptarea propunerilor de termen de livrare'),
    (N'Purch.ExceptionLog.View',     N'Jurnalul de excepții aprobate'),
    (N'Purch.Dashboard.View',        N'Tabloul de bord al achizițiilor')
) AS source (Code, Description)
ON target.Code = source.Code
WHEN MATCHED AND target.Description <> source.Description THEN
    UPDATE SET Description = source.Description, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = 1
WHEN NOT MATCHED BY TARGET THEN
    INSERT (Code, ModuleCode, Description, CreatedBy)
    VALUES (source.Code, N'Purch', source.Description, 1);
