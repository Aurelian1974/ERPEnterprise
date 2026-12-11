-- Tranzactiile livrate ale vanzarilor (02.03, V1 3.2): cele 27 (FV-MF din 02.15 M5), ca tranzactii de sistem pentru toate firmele (CompanyId NULL, IsSystem = 1), cu sursele lor.
-- Comportamentul (Behavior) e definit in cod (Erp.Sales.Application.Behaviors.SalesBehaviors); un test verifica ca seed-ul si codul coincid.
-- MERGE (MIG-06): la rulari repetate se reiau doar campurile fixate de comportament; denumirea, descrierea, ordinea si activitatea raman ale clientului.
-- Drepturile pe roluri raman goale: o tranzactie fara drepturi e a tuturor (Nucleu 3.6.1); clientul le restrange din ecranul Tranzactii.
-- Toleranta implicita a tranzactiilor livrate e 0 (decizia 5); cele cu toleranta „permisa” se copiaza si primesc toleranta.
SET NOCOUNT ON;
SET XACT_ABORT ON;

DECLARE @Types TABLE (Code nvarchar(20) NOT NULL, Name nvarchar(150) NOT NULL, DocumentType varchar(40) NOT NULL, Behavior varchar(60) NOT NULL,
    Mode tinyint NOT NULL, ConsumptionGroup varchar(20) NULL, LimitsConsumption bit NOT NULL, AllowManualLines bit NOT NULL, AllowCostCenter bit NOT NULL,
    SortOrder int NOT NULL);

INSERT INTO @Types (Code, Name, DocumentType, Behavior, Mode, ConsumptionGroup, LimitsConsumption, AllowManualLines, AllowCostCenter, SortOrder) VALUES
    (N'OV-MAN', N'Emitere ofertă către client',                              'Sales.Quote',          'Quote.Manual',                     1, NULL,       1, 1, 1, 10),
    (N'CV-MAN', N'Înregistrare comandă de la client',                        'Sales.Order',          'SalesOrder.Manual',                1, NULL,       1, 1, 1, 10),
    (N'CV-OV',  N'Comandă din oferta către client',                          'Sales.Order',          'SalesOrder.FromQuote',             2, 'ORDER',    0, 1, 1, 20),
    (N'CV-IMP', N'Comandă importată (Excel, EDI, e-mail)',                   'Sales.Order',          'SalesOrder.Import',                1, NULL,       1, 1, 1, 30),
    (N'PF-MAN', N'Proformă fără sursă',                                      'Sales.Proforma',       'Proforma.Manual',                  1, NULL,       1, 1, 0, 30),
    (N'PF-CV',  N'Proformă din comandă',                                     'Sales.Proforma',       'Proforma.FromOrder',               2, 'PROFORMA', 0, 0, 0, 10),
    (N'PF-OV',  N'Proformă din ofertă',                                      'Sales.Proforma',       'Proforma.FromQuote',               2, 'PROFORMA', 0, 0, 0, 20),
    (N'DL-CV',  N'Dispoziție de livrare din comenzi',                        'Sales.DeliveryOrder',  'DeliveryOrder.FromOrders',         2, 'PREPARE',  1, 0, 0, 10),
    (N'AV-MAN', N'Aviz fără comandă',                                        'Sales.DeliveryNote',   'SalesDeliveryNote.Manual',              1, NULL,       1, 1, 0, 40),
    (N'AV-CV',  N'Aviz din comanda clientului',                              'Sales.DeliveryNote',   'SalesDeliveryNote.FromOrder',           2, 'DELIVER',  1, 0, 0, 10),
    (N'AV-DL',  N'Aviz din dispoziția de livrare',                           'Sales.DeliveryNote',   'DeliveryNote.FromDeliveryOrder',   2, 'DELIVER',  1, 0, 0, 20),
    (N'AV-CSG', N'Aviz de consignație',                                      'Sales.DeliveryNote',   'DeliveryNote.Consignment',         2, 'DELIVER',  1, 1, 0, 30),
    (N'AV-STO', N'Stornare aviz nefacturat',                                 'Sales.DeliveryNote',   'DeliveryNote.Reversal',            2, 'REVERSE',  1, 0, 0, 50),
    (N'FV-MAN', N'Factură fără sursă (servicii, refacturări, chirii)',       'Sales.Invoice',        'Invoice.Manual',                   1, NULL,       1, 1, 1, 50),
    (N'FV-AV',  N'Factură din avize',                                        'Sales.Invoice',        'Invoice.FromDeliveryNotes',        2, 'INVOICE',  1, 0, 1, 10),
    (N'FV-CV',  N'Factură din comandă (servicii și linii nestocabile)',      'Sales.Invoice',        'Invoice.FromOrder',                2, 'INVOICE',  1, 0, 1, 20),
    (N'FV-LIV', N'Factură cu livrare (generează avizul intern)',             'Sales.Invoice',        'Invoice.WithDelivery',             2, 'INVOICE',  1, 1, 1, 30),
    (N'FV-AVS', N'Factură de avans',                                         'Sales.Invoice',        'Invoice.Advance',                  2, 'ADVANCE',  1, 1, 1, 40),
    (N'FV-REC', N'Factură din planul de facturare recurentă',                'Sales.Invoice',        'Invoice.FromBillingPlan',          2, 'BILLING',  1, 0, 1, 60),
    (N'FV-CSG', N'Factură din consumul raportat în consignație',             'Sales.Invoice',        'Invoice.FromConsignment',          2, 'INVOICE',  1, 0, 1, 70),
    (N'FV-MF',  N'Factură de vânzare a mijloacelor fixe',                    'Sales.Invoice',        'Invoice.AssetSale',                1, NULL,       1, 1, 1, 80),
    (N'RC-AV',  N'Retur de la client din aviz',                              'Sales.CustomerReturn', 'Return.FromDeliveryNote',          2, 'RETURN',   1, 0, 0, 10),
    (N'RC-MAN', N'Retur de la client fără document sursă',                   'Sales.CustomerReturn', 'Return.Manual',                    1, NULL,       1, 1, 0, 20),
    (N'RC-SGR', N'Retur de ambalaje SGR goale',                              'Sales.CustomerReturn', 'Return.Deposit',                   1, NULL,       1, 1, 0, 30),
    (N'FS-FV',  N'Storno din factura de vânzare',                            'Sales.CreditNote',     'SalesCreditNote.FromInvoice',           2, 'CREDIT',   1, 0, 1, 10),
    (N'FS-RC',  N'Factură de stornare pentru un retur',                      'Sales.CreditNote',     'SalesCreditNote.FromReturn',            2, 'CREDIT',   1, 0, 1, 20),
    (N'FS-RED', N'Reducere comercială ulterioară (rabat, bonus de volum)',   'Sales.CreditNote',     'SalesCreditNote.Discount',              1, NULL,       1, 1, 1, 30);

MERGE core.TransactionType AS target
USING @Types AS source
ON target.CompanyId IS NULL AND target.DocumentType = source.DocumentType AND target.CodeKey = UPPER(source.Code)
WHEN MATCHED AND target.IsSystem = 1 AND (target.Module <> 'sales' OR target.Behavior <> source.Behavior OR target.Mode <> source.Mode
        OR target.ConsumptionGroup IS DISTINCT FROM source.ConsumptionGroup OR target.LimitsConsumption <> source.LimitsConsumption
        OR target.AllowManualLines <> source.AllowManualLines OR target.AllowCostCenter <> source.AllowCostCenter) THEN
    UPDATE SET Module = 'sales', Behavior = source.Behavior, Mode = source.Mode, ConsumptionGroup = source.ConsumptionGroup,
        LimitsConsumption = source.LimitsConsumption, AllowManualLines = source.AllowManualLines, AllowCostCenter = source.AllowCostCenter,
        ModifiedAt = SYSUTCDATETIME(), ModifiedBy = 1
WHEN NOT MATCHED BY TARGET THEN
    INSERT (CompanyId, Module, DocumentType, Behavior, Code, Name, Mode, ConsumptionGroup, OverTolerancePct, LimitsConsumption, AllowManualLines,
        AllowCostCenter, IsSystem, IsActive, SortOrder, CreatedBy)
    VALUES (NULL, 'sales', source.DocumentType, source.Behavior, source.Code, source.Name, source.Mode, source.ConsumptionGroup, 0, source.LimitsConsumption,
        source.AllowManualLines, source.AllowCostCenter, 1, 1, source.SortOrder, 1);

-- Sursele: TypeCode e codul tranzactiei livrate; Level 1 pe linie / 2 pe antet; Measure 1 cantitate / 2 valoare. Starile, ca in SalesBehaviors:
-- oferta 6, 7; comanda 3 (4 pentru facturare); dispozitia 6; avizul 3, 6, 7 (si 4 la retur); factura, returul si planul 3.
DECLARE @Sources TABLE (TypeCode nvarchar(20) NOT NULL, SourceDocumentType varchar(40) NOT NULL, IsPrimary bit NOT NULL, [Level] tinyint NOT NULL,
    Measure tinyint NOT NULL, AllowedStatuses nvarchar(100) NULL);

INSERT INTO @Sources (TypeCode, SourceDocumentType, IsPrimary, [Level], Measure, AllowedStatuses) VALUES
    (N'CV-OV',  'Sales.Quote',          1, 1, 1, N'[6,7]'),
    (N'PF-CV',  'Sales.Order',          1, 1, 1, N'[3]'),
    (N'PF-OV',  'Sales.Quote',          1, 1, 1, N'[6,7]'),
    (N'DL-CV',  'Sales.Order',          1, 1, 1, N'[3]'),
    (N'AV-CV',  'Sales.Order',          1, 1, 1, N'[3]'),
    (N'AV-DL',  'Sales.DeliveryOrder',  1, 1, 1, N'[6]'),
    (N'AV-DL',  'Sales.Order',          0, 1, 1, N'[3]'),
    (N'AV-CSG', 'Sales.Order',          0, 1, 1, N'[3]'),
    (N'AV-STO', 'Sales.DeliveryNote',   1, 1, 1, N'[3,6,7]'),
    (N'FV-AV',  'Sales.DeliveryNote',   1, 1, 1, N'[3,6,7]'),
    (N'FV-AV',  'Sales.Order',          0, 1, 1, N'[3,4]'),
    (N'FV-AV',  'Sales.Invoice',        0, 2, 2, N'[3]'),
    (N'FV-CV',  'Sales.Order',          1, 1, 1, N'[3,4]'),
    (N'FV-CV',  'Sales.Invoice',        0, 2, 2, N'[3]'),
    (N'FV-LIV', 'Sales.Order',          0, 1, 1, N'[3]'),
    (N'FV-LIV', 'Sales.Invoice',        0, 2, 2, N'[3]'),
    (N'FV-AVS', 'Sales.Order',          0, 2, 2, N'[3]'),
    (N'FV-REC', 'Sales.BillingPlan',    1, 1, 1, N'[3]'),
    (N'FV-CSG', 'Sales.DeliveryNote',   1, 1, 1, N'[3,6,7]'),
    (N'RC-AV',  'Sales.DeliveryNote',   1, 1, 1, N'[3,6,7,4]'),
    (N'FS-FV',  'Sales.Invoice',        1, 1, 1, N'[3]'),
    (N'FS-RC',  'Sales.CustomerReturn', 1, 1, 1, N'[3]');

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
