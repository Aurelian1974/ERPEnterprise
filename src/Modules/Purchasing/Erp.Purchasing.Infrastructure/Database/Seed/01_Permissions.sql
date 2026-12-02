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
    (N'Purch.Return.Manual',        N'Returul la furnizor fără NIR')
) AS source (Code, Description)
ON target.Code = source.Code
WHEN MATCHED AND target.Description <> source.Description THEN
    UPDATE SET Description = source.Description, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = 1
WHEN NOT MATCHED BY TARGET THEN
    INSERT (Code, ModuleCode, Description, CreatedBy)
    VALUES (source.Code, N'Purch', source.Description, 1);
