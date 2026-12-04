-- Tipurile de documente ale Vanzarilor (02.03, V1 3.1; Nucleu 4.2), cu codurile scurte „Sales.*” (decizia 1 din planul modulului): acelasi cod in
-- core.NumberSeries, core.TransactionType, core.DocumentLink si in evenimente (FacturaEmisa.DocumentType = „Sales.Invoice”). Avizul si factura sunt
-- fiscale (numerotare continua). Nota de credit e numerotata pe seria facturilor (V6). MERGE pe Code (MIG-06).
SET NOCOUNT ON;
SET XACT_ABORT ON;

MERGE core.DocumentType AS target
USING (VALUES
    (N'Sales.Quote',          N'Sales', N'Ofertă către client',             0),
    (N'Sales.Order',          N'Sales', N'Comandă client',                  0),
    (N'Sales.Proforma',       N'Sales', N'Factură proforma',                0),
    (N'Sales.DeliveryOrder',  N'Sales', N'Dispoziție de livrare',           0),
    (N'Sales.DeliveryNote',   N'Sales', N'Aviz de însoțire a mărfii',       1),
    (N'Sales.Invoice',        N'Sales', N'Factură fiscală',                 1),
    (N'Sales.CreditNote',     N'Sales', N'Factură storno',                  1),
    (N'Sales.CustomerReturn', N'Sales', N'Retur de la client',              0),
    (N'Sales.BillingPlan',    N'Sales', N'Plan de facturare recurentă',     0),
    (N'Sales.PriceChange',    N'Sales', N'Modificare de preț de vânzare',   0),
    (N'Sales.DeliveryPlan',   N'Sales', N'Plan de livrare',                 0),
    (N'Sales.ConsignmentReport', N'Sales', N'Raport de consum (consignație)', 0)
) AS source (Code, ModuleCode, Name, IsFiscalDefault)
ON target.Code = source.Code
WHEN MATCHED AND (target.Name <> source.Name OR target.IsFiscalDefault <> source.IsFiscalDefault) THEN
    UPDATE SET Name = source.Name, IsFiscalDefault = source.IsFiscalDefault, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = 1
WHEN NOT MATCHED BY TARGET THEN
    INSERT (Code, ModuleCode, Name, IsFiscalDefault, CreatedBy)
    VALUES (source.Code, source.ModuleCode, source.Name, source.IsFiscalDefault, 1);
