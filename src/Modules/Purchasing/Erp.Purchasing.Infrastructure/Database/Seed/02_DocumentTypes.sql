-- Tipurile de documente numerotate ale Achizitiilor (02.04, A1 3.1; Nucleu 4.2): codul „Purchasing.” + tipul de document, acelasi in core.NumberSeries,
-- core.TransactionType si core.DocumentLink. Proforma si DVI poarta numarul furnizorului, respectiv al vamii, fara serie proprie, dar sunt tipuri
-- de document pentru tranzactii si legaturi. MERGE pe Code (MIG-06).
SET NOCOUNT ON;
SET XACT_ABORT ON;

MERGE core.DocumentType AS target
USING (VALUES
    (N'Purchasing.PurchaseRequest',          N'Purchasing', N'Referat de necesitate',            0),
    (N'Purchasing.PurchaseNeed',             N'Purchasing', N'Necesar de aprovizionare',         0),
    (N'Purchasing.RequestForQuotation',      N'Purchasing', N'Cerere de ofertă',                 0),
    (N'Purchasing.SupplierQuotation',        N'Purchasing', N'Ofertă furnizor',                  0),
    (N'Purchasing.PurchaseOrder',            N'Purchasing', N'Comandă furnizor',                 0),
    (N'Purchasing.SupplierDeliveryNote',     N'Purchasing', N'Aviz furnizor',                    0),
    (N'Purchasing.GoodsReceipt',             N'Purchasing', N'Notă de intrare-recepție (NIR)',   0),
    (N'Purchasing.ReceiptReport',            N'Purchasing', N'Proces-verbal de constatare la recepție', 0),
    (N'Purchasing.SupplierReturn',           N'Purchasing', N'Retur la furnizor',                0),
    (N'Purchasing.SupplierInvoice',          N'Purchasing', N'Factură furnizor',                 0),
    (N'Purchasing.SupplierCreditNote',       N'Purchasing', N'Factură de stornare furnizor',     0),
    (N'Purchasing.SupplierProforma',         N'Purchasing', N'Factură proforma furnizor',        0),
    (N'Purchasing.ImportCustomsDeclaration', N'Purchasing', N'Declarație vamală de import (DVI)', 0),
    (N'Purchasing.LandedCostAllocation',     N'Purchasing', N'Repartizare costuri de achiziție', 0),
    (N'Purchasing.SupplierEvaluation',       N'Purchasing', N'Evaluare furnizor',                0)
) AS source (Code, ModuleCode, Name, IsFiscalDefault)
ON target.Code = source.Code
WHEN MATCHED AND (target.Name <> source.Name OR target.IsFiscalDefault <> source.IsFiscalDefault) THEN
    UPDATE SET Name = source.Name, IsFiscalDefault = source.IsFiscalDefault, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = 1
WHEN NOT MATCHED BY TARGET THEN
    INSERT (Code, ModuleCode, Name, IsFiscalDefault, CreatedBy)
    VALUES (source.Code, source.ModuleCode, source.Name, source.IsFiscalDefault, 1);
