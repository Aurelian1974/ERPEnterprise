-- Tranzactiile livrate ale achizitiilor (02.04, A1 3.2): cele 28, ca tranzactii de sistem pentru toate firmele (CompanyId NULL, IsSystem = 1), cu sursele lor.
-- Comportamentul (Behavior) e definit in cod (Erp.Purchasing.Application.Behaviors.PurchaseBehaviors); un test verifica ca seed-ul si codul coincid.
-- MERGE (MIG-06): la rulari repetate se reiau doar campurile fixate de comportament; denumirea, descrierea, ordinea si activitatea raman ale clientului.
-- Drepturile pe roluri raman goale: o tranzactie fara drepturi e a tuturor (Nucleu 3.6.1); clientul le restrange din ecranul Tranzactii.
-- Toleranta implicita a tranzactiilor livrate e 0; cele cu toleranta „permisa” se copiaza si primesc toleranta (A0.2).
SET NOCOUNT ON;
SET XACT_ABORT ON;

DECLARE @Types TABLE (Code nvarchar(20) NOT NULL, Name nvarchar(150) NOT NULL, DocumentType varchar(40) NOT NULL, Behavior varchar(60) NOT NULL,
    Mode tinyint NOT NULL, ConsumptionGroup varchar(20) NULL, LimitsConsumption bit NOT NULL, AllowManualLines bit NOT NULL, AllowCostCenter bit NOT NULL,
    SortOrder int NOT NULL);

INSERT INTO @Types (Code, Name, DocumentType, Behavior, Mode, ConsumptionGroup, LimitsConsumption, AllowManualLines, AllowCostCenter, SortOrder) VALUES
    (N'RF-MAN',  N'Înregistrare referat',                                  'Purchasing.PurchaseRequest',          'PurchaseRequest.Manual',       1, NULL,      1, 1, 1, 10),
    (N'NC-GEN',  N'Necesar din referate și stoc sub minim',                'Purchasing.PurchaseNeed',             'PurchaseNeed.FromRequests',    2, 'NEED',    1, 0, 0, 10),
    (N'CO-MAN',  N'Cerere de ofertă',                                      'Purchasing.RequestForQuotation',      'Rfq.Manual',                   1, NULL,      1, 1, 0, 10),
    (N'CO-NC',   N'Cerere de ofertă din necesar',                          'Purchasing.RequestForQuotation',      'Rfq.FromNeed',                 2, 'RFQ',     0, 0, 0, 20),
    (N'OF-MAN',  N'Înregistrare ofertă furnizor',                          'Purchasing.SupplierQuotation',        'Quotation.Manual',             1, NULL,      1, 1, 0, 10),
    (N'OF-CO',   N'Ofertă furnizor din cerere de ofertă',                  'Purchasing.SupplierQuotation',        'Quotation.FromRfq',            2, 'QUOTE',   0, 0, 0, 20),
    (N'CF-MAN',  N'Emitere comandă la furnizor',                           'Purchasing.PurchaseOrder',            'PurchaseOrder.Manual',         1, NULL,      1, 1, 1, 10),
    (N'CF-OF',   N'Comandă din oferta câștigătoare',                       'Purchasing.PurchaseOrder',            'PurchaseOrder.FromQuotation',  2, 'ORDER',   1, 0, 0, 20),
    (N'CF-NC',   N'Comandă din necesar',                                   'Purchasing.PurchaseOrder',            'PurchaseOrder.FromNeed',       2, 'ORDER',   1, 0, 0, 30),
    (N'AV-CF',   N'Aviz furnizor din comandă',                             'Purchasing.SupplierDeliveryNote',     'DeliveryNote.FromOrder',       2, 'DELIVER', 1, 0, 0, 10),
    (N'AV-MAN',  N'Înregistrare aviz furnizor',                            'Purchasing.SupplierDeliveryNote',     'DeliveryNote.Manual',          1, NULL,      1, 1, 0, 20),
    (N'NIR-MAN', N'Înregistrare NIR fără document sursă',                  'Purchasing.GoodsReceipt',             'GoodsReceipt.Manual',          1, NULL,      1, 1, 0, 40),
    (N'NIR-CF',  N'NIR din comanda furnizorului',                          'Purchasing.GoodsReceipt',             'GoodsReceipt.FromOrder',       2, 'RECEIVE', 1, 0, 0, 10),
    (N'NIR-AV',  N'NIR din avizul furnizorului',                           'Purchasing.GoodsReceipt',             'GoodsReceipt.FromDeliveryNote', 2, 'RECEIVE', 1, 0, 0, 20),
    (N'NIR-FF',  N'NIR din factura furnizorului',                          'Purchasing.GoodsReceipt',             'GoodsReceipt.FromInvoice',     2, 'RECEIVE', 1, 0, 0, 30),
    (N'NIR-IMP', N'NIR din factura de import cu DVI și facturi auxiliare', 'Purchasing.GoodsReceipt',             'GoodsReceipt.FromImport',      2, 'RECEIVE', 1, 0, 0, 50),
    (N'RT-NIR',  N'Retur la furnizor din NIR',                             'Purchasing.SupplierReturn',           'SupplierReturn.FromReceipt',   2, 'RETURN',  1, 0, 0, 10),
    (N'RT-MAN',  N'Retur la furnizor fără NIR',                            'Purchasing.SupplierReturn',           'SupplierReturn.Manual',        1, NULL,      1, 1, 0, 20),
    (N'FF-MAN',  N'Factură de furnizor fără sursă (servicii, utilități, chirii)', 'Purchasing.SupplierInvoice',   'SupplierInvoice.Manual',       1, NULL,      1, 1, 1, 50),
    (N'FF-NIR',  N'Factură din NIR-uri',                                   'Purchasing.SupplierInvoice',          'SupplierInvoice.FromReceipts', 2, 'INVOICE', 1, 0, 0, 10),
    (N'FF-CF',   N'Factură din comandă (servicii, avansuri, „factura înaintea mărfii”)', 'Purchasing.SupplierInvoice', 'SupplierInvoice.FromOrder', 2, 'INVOICE', 1, 1, 1, 20),
    (N'FF-REC',  N'Factură cu recepție (generează și NIR-ul)',             'Purchasing.SupplierInvoice',          'SupplierInvoice.WithReceipt',  2, 'INVOICE', 1, 1, 1, 30),
    (N'FF-EF',   N'Factură din e-Factura primită',                         'Purchasing.SupplierInvoice',          'SupplierInvoice.FromEInvoice', 2, 'INVOICE', 1, 0, 1, 40),
    (N'FS-FF',   N'Storno din factura furnizorului',                       'Purchasing.SupplierCreditNote',       'CreditNote.FromInvoice',       2, 'CREDIT',  1, 0, 0, 10),
    (N'FS-RT',   N'Factură de stornare pentru un retur',                   'Purchasing.SupplierCreditNote',       'CreditNote.FromReturn',        2, 'CREDIT',  1, 0, 0, 20),
    (N'FS-MAN',  N'Reducere comercială primită (fără retur)',              'Purchasing.SupplierCreditNote',       'CreditNote.Discount',          1, NULL,      1, 1, 1, 30),
    (N'DVI-FF',  N'DVI din factura de import',                             'Purchasing.ImportCustomsDeclaration', 'Customs.FromImportInvoice',    2, 'CUSTOMS', 1, 0, 0, 10),
    (N'CA-NIR',  N'Repartizare costuri de achiziție pe NIR-uri',           'Purchasing.LandedCostAllocation',     'LandedCost.FromReceipts',      2, 'LANDED',  1, 0, 0, 10);

MERGE core.TransactionType AS target
USING @Types AS source
ON target.CompanyId IS NULL AND target.DocumentType = source.DocumentType AND target.CodeKey = UPPER(source.Code)
WHEN MATCHED AND target.IsSystem = 1 AND (target.Module <> 'purch' OR target.Behavior <> source.Behavior OR target.Mode <> source.Mode
        OR target.ConsumptionGroup IS DISTINCT FROM source.ConsumptionGroup OR target.LimitsConsumption <> source.LimitsConsumption
        OR target.AllowManualLines <> source.AllowManualLines OR target.AllowCostCenter <> source.AllowCostCenter) THEN
    UPDATE SET Module = 'purch', Behavior = source.Behavior, Mode = source.Mode, ConsumptionGroup = source.ConsumptionGroup,
        LimitsConsumption = source.LimitsConsumption, AllowManualLines = source.AllowManualLines, AllowCostCenter = source.AllowCostCenter,
        ModifiedAt = SYSUTCDATETIME(), ModifiedBy = 1
WHEN NOT MATCHED BY TARGET THEN
    INSERT (CompanyId, Module, DocumentType, Behavior, Code, Name, Mode, ConsumptionGroup, OverTolerancePct, LimitsConsumption, AllowManualLines,
        AllowCostCenter, IsSystem, IsActive, SortOrder, CreatedBy)
    VALUES (NULL, 'purch', source.DocumentType, source.Behavior, source.Code, source.Name, source.Mode, source.ConsumptionGroup, 0, source.LimitsConsumption,
        source.AllowManualLines, source.AllowCostCenter, 1, 1, source.SortOrder, 1);

-- Sursele: TypeCode e codul tranzactiei livrate; Level 1 pe linie / 2 pe antet; Measure 1 cantitate / 2 valoare.
DECLARE @Sources TABLE (TypeCode nvarchar(20) NOT NULL, SourceDocumentType varchar(40) NOT NULL, IsPrimary bit NOT NULL, [Level] tinyint NOT NULL,
    Measure tinyint NOT NULL, AllowedStatuses nvarchar(100) NULL);

INSERT INTO @Sources (TypeCode, SourceDocumentType, IsPrimary, [Level], Measure, AllowedStatuses) VALUES
    (N'NC-GEN',  'Purchasing.PurchaseRequest',          1, 1, 1, N'[3]'),
    (N'CO-NC',   'Purchasing.PurchaseNeed',             1, 1, 1, N'[3]'),
    (N'OF-CO',   'Purchasing.RequestForQuotation',      1, 1, 1, N'[3]'),
    (N'CF-OF',   'Purchasing.SupplierQuotation',        1, 1, 1, N'[5]'),
    -- Comanda din oferta consuma ORDER si pe linia de necesar de la originea cererii, pana la restul ei (A2 4.6), deci necesarul e sursa secundara.
    (N'CF-OF',   'Purchasing.PurchaseNeed',             0, 1, 1, N'[3]'),
    (N'CF-NC',   'Purchasing.PurchaseNeed',             1, 1, 1, N'[3]'),
    (N'AV-CF',   'Purchasing.PurchaseOrder',            1, 1, 1, N'[6,3]'),
    (N'NIR-CF',  'Purchasing.PurchaseOrder',            1, 1, 1, N'[6,3]'),
    -- Avizul: 1 Sosit, 2 In receptie (A4 3.1). Comanda din spatele avizului se consuma prin acelasi NIR (RECEIVE, A4 4.2 pasul 3), deci e sursa secundara.
    (N'NIR-AV',  'Purchasing.SupplierDeliveryNote',     1, 1, 1, N'[1,2]'),
    (N'NIR-AV',  'Purchasing.PurchaseOrder',            0, 1, 1, N'[6,3]'),
    (N'NIR-FF',  'Purchasing.SupplierInvoice',          1, 1, 1, N'[3]'),
    (N'NIR-IMP', 'Purchasing.SupplierInvoice',          1, 1, 1, N'[3]'),
    (N'NIR-IMP', 'Purchasing.ImportCustomsDeclaration', 0, 1, 1, N'[3]'),
    (N'RT-NIR',  'Purchasing.GoodsReceipt',             1, 1, 1, N'[3]'),
    (N'FF-NIR',  'Purchasing.GoodsReceipt',             1, 1, 1, N'[3]'),
    (N'FF-CF',   'Purchasing.PurchaseOrder',            1, 1, 1, N'[6,3,4]'),
    (N'FF-REC',  'Purchasing.PurchaseOrder',            0, 1, 1, N'[6,3]'),
    (N'FF-EF',   'Purchasing.PurchaseOrder',            0, 1, 1, N'[6,3,4]'),
    (N'FF-EF',   'Purchasing.GoodsReceipt',             0, 1, 1, N'[3]'),
    (N'FS-FF',   'Purchasing.SupplierInvoice',          1, 1, 1, N'[3]'),
    (N'FS-RT',   'Purchasing.SupplierReturn',           1, 1, 1, N'[3]'),
    (N'DVI-FF',  'Purchasing.SupplierInvoice',          1, 1, 1, N'[3]'),
    (N'CA-NIR',  'Purchasing.SupplierInvoice',          1, 2, 2, N'[3]'),
    (N'CA-NIR',  'Purchasing.GoodsReceipt',             0, 2, 2, N'[3]');

MERGE core.TransactionTypeSource AS target
USING (
    SELECT t.Id AS TransactionTypeId, s.SourceDocumentType, s.IsPrimary, s.[Level], s.Measure, s.AllowedStatuses
    FROM @Sources AS s
    JOIN @Types AS d ON d.Code = s.TypeCode
    JOIN core.TransactionType AS t ON t.CompanyId IS NULL AND t.DocumentType = d.DocumentType AND t.CodeKey = UPPER(d.Code) AND t.IsSystem = 1
) AS source
ON target.TransactionTypeId = source.TransactionTypeId AND target.SourceDocumentType = source.SourceDocumentType
WHEN MATCHED AND (target.IsPrimary <> source.IsPrimary OR target.[Level] <> source.[Level] OR target.Measure <> source.Measure
        OR target.AllowedStatuses IS DISTINCT FROM source.AllowedStatuses) THEN
    UPDATE SET IsPrimary = source.IsPrimary, [Level] = source.[Level], Measure = source.Measure, AllowedStatuses = source.AllowedStatuses
WHEN NOT MATCHED BY TARGET THEN
    INSERT (TransactionTypeId, SourceDocumentType, IsPrimary, [Level], Measure, AllowedStatuses, FilterCode, IsRequired)
    VALUES (source.TransactionTypeId, source.SourceDocumentType, source.IsPrimary, source.[Level], source.Measure, source.AllowedStatuses, NULL, 0);
