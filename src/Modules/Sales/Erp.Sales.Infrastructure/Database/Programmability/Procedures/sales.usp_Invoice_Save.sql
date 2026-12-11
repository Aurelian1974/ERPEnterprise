CREATE OR ALTER PROCEDURE sales.usp_Invoice_Save
    @CompanyId  int,
    @Header     nvarchar(max),
    @Lines      nvarchar(max),
    @Vat        nvarchar(max),
    @Dues       nvarchar(max),
    @RowVersion binary(8) = NULL,
    @UserId     int
AS
BEGIN
    -- Ciorna facturii (02.03, V5 3.1): antetul, liniile, rezumatul TVA si scadentele calculate de aplicatie (SP-13), rescrise integral. Factura validata nu se
    -- mai modifica (52504). Avizul intern al facturii cu livrare se leaga de factura (InvoiceId). V5.2: perioada planului (o factura pe perioada, 52540),
    -- raportul de consum validat al clientului (o factura pe raport, 52502), avansurile regularizate (facturi de avans validate ale clientului, 52520).
    -- Lipsa (52020); versiune diferita (52017). V6: nota de credit (IsReversal) isi salveaza felul, motivul, factura stornata, returul si perioada, iar
    -- liniile ei, linia de factura sau de retur creditata; linia FV-MF, fisa vanduta (AssetId, numarul de inventar; 02.15 M5.3); verificarile notei (52720, 52721, 52722, 52725) le face sales.usp_Credit_Check.
    -- Intoarce antetul (Id, RowVersion) si liniile (LineNo, Id).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Id bigint = JSON_VALUE(@Header, '$.Id'), @NoteId bigint = JSON_VALUE(@Header, '$.InternalDeliveryNoteId'),
        @PlanId bigint = JSON_VALUE(@Header, '$.BillingPlanId'), @PeriodFrom date = JSON_VALUE(@Header, '$.BillingPeriodFrom'),
        @ReportId bigint = JSON_VALUE(@Header, '$.ConsignmentReportId'), @PartnerId int = JSON_VALUE(@Header, '$.PartnerId');

    BEGIN TRANSACTION;

    IF @Id IS NOT NULL
    BEGIN
        DECLARE @Status tinyint, @Current binary(8);
        SELECT @Status = [Status], @Current = RowVersion FROM sales.SalesInvoice WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
        IF @Status IS NULL
            THROW 52020, N'Factura nu există în firmă.', 1;
        IF @RowVersion IS NULL OR @Current <> @RowVersion
            THROW 52017, N'Factura a fost schimbată de alt utilizator; reîncărcați datele.', 1;
        IF @Status <> 1
            THROW 52504, N'Factura validată nu se mai modifică; stornați-o.', 1;
    END;

    IF @NoteId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sales.SalesDeliveryNote WHERE Id = @NoteId AND CompanyId = @CompanyId AND IsInvoiceDelivery = 1
                                           AND [Status] = 1 AND (InvoiceId IS NULL OR InvoiceId = @Id))
        THROW 52020, N'Avizul intern al facturii nu există în firmă.', 1;

    IF @PlanId IS NOT NULL
    BEGIN
        IF NOT EXISTS (SELECT 1 FROM sales.BillingPlan WHERE Id = @PlanId AND CompanyId = @CompanyId AND PartnerId = @PartnerId)
            THROW 52020, N'Planul de facturare nu există în firmă.', 1;
        IF EXISTS (SELECT 1 FROM sales.SalesInvoice WITH (UPDLOCK, HOLDLOCK) WHERE BillingPlanId = @PlanId AND BillingPeriodFrom = @PeriodFrom
                   AND (@Id IS NULL OR Id <> @Id))
            THROW 52540, N'Perioada planului este deja facturată.', 1;
    END;

    IF @ReportId IS NOT NULL
    BEGIN
        IF NOT EXISTS (SELECT 1 FROM sales.ConsignmentReport WITH (UPDLOCK) WHERE Id = @ReportId AND CompanyId = @CompanyId AND PartnerId = @PartnerId
                       AND [Status] = 3)
            THROW 52020, N'Raportul de consum nu există, nu este validat sau este al altui client.', 1;
        IF EXISTS (SELECT 1 FROM sales.SalesInvoice WITH (UPDLOCK, HOLDLOCK) WHERE ConsignmentReportId = @ReportId AND (@Id IS NULL OR Id <> @Id))
            THROW 52502, N'Raportul de consum este deja facturat.', 1;
    END;

    IF @Id IS NULL
    BEGIN
        INSERT INTO sales.SalesInvoice (CompanyId, TransactionTypeId, InvoiceKind, DocDate, TaxPointDate, PartnerId, PayerPartnerId, DeliveryPointId, WarehouseId,
            CurrencyCode, ExchangeRate, ExchangeRateDate, VatOnCollection, PaymentMethodId, PaymentTermDays, PaymentScheduleTemplateId, DueDate, CustomerOrderRef,
            ContractRef, BuyerReference, SalesAgentId, CostCenterId, ProjectId, NetAmount, VatAmount, TotalAmount, AmountDue, NetAmountRon, VatAmountRon,
            TotalAmountRon, CostAmountRon, Notes, LegalMentions, BillingPlanId, BillingPeriodFrom, BillingPeriodTo, AdvanceOrderId, ConsignmentReportId,
            IsReversal, CreditKind, ReversedInvoiceId, ReasonId, ReasonNote, CustomerReturnId, CreditPeriodFrom, CreditPeriodTo, ReplacesInvoiceId, CreatedBy)
        SELECT @CompanyId, h.TransactionTypeId, h.InvoiceKind, h.DocDate, h.TaxPointDate, h.PartnerId, h.PayerPartnerId, h.DeliveryPointId, h.WarehouseId,
            h.CurrencyCode, h.ExchangeRate, h.ExchangeRateDate, h.VatOnCollection, h.PaymentMethodId, h.PaymentTermDays, h.PaymentScheduleTemplateId, h.DueDate,
            h.CustomerOrderRef, h.ContractRef, h.BuyerReference, h.SalesAgentId, h.CostCenterId, h.ProjectId, h.NetAmount, h.VatAmount, h.TotalAmount,
            h.AmountDue, h.NetAmountRon, h.VatAmountRon, h.TotalAmountRon, h.CostAmountRon, h.Notes, h.LegalMentions, h.BillingPlanId, h.BillingPeriodFrom,
            h.BillingPeriodTo, h.AdvanceOrderId, h.ConsignmentReportId, ISNULL(h.IsReversal, 0), h.CreditKind, h.ReversedInvoiceId, h.ReasonId, h.ReasonNote,
            h.CustomerReturnId, h.CreditPeriodFrom, h.CreditPeriodTo, h.ReplacesInvoiceId, @UserId
        FROM OPENJSON(@Header) WITH (TransactionTypeId int, InvoiceKind tinyint, DocDate date, TaxPointDate date, PartnerId int, PayerPartnerId int,
            DeliveryPointId int, WarehouseId int, CurrencyCode char(3), ExchangeRate decimal(19,6), ExchangeRateDate date, VatOnCollection bit,
            PaymentMethodId int, PaymentTermDays smallint, PaymentScheduleTemplateId int, DueDate date, CustomerOrderRef nvarchar(50), ContractRef nvarchar(50),
            BuyerReference nvarchar(100), SalesAgentId int, CostCenterId int, ProjectId int, NetAmount decimal(19,4), VatAmount decimal(19,4),
            TotalAmount decimal(19,4), AmountDue decimal(19,4), NetAmountRon decimal(19,4), VatAmountRon decimal(19,4), TotalAmountRon decimal(19,4),
            CostAmountRon decimal(19,4), Notes nvarchar(1000), LegalMentions nvarchar(1000), BillingPlanId bigint, BillingPeriodFrom date,
            BillingPeriodTo date, AdvanceOrderId bigint, ConsignmentReportId bigint, IsReversal bit, CreditKind tinyint, ReversedInvoiceId bigint,
            ReasonId int, ReasonNote nvarchar(500), CustomerReturnId bigint, CreditPeriodFrom date, CreditPeriodTo date, ReplacesInvoiceId bigint) AS h;
        SET @Id = SCOPE_IDENTITY();
    END
    ELSE
    BEGIN
        UPDATE i SET DocDate = h.DocDate, TaxPointDate = h.TaxPointDate, PayerPartnerId = h.PayerPartnerId, DeliveryPointId = h.DeliveryPointId,
            WarehouseId = h.WarehouseId, CurrencyCode = h.CurrencyCode, ExchangeRate = h.ExchangeRate, ExchangeRateDate = h.ExchangeRateDate,
            VatOnCollection = h.VatOnCollection, PaymentMethodId = h.PaymentMethodId, PaymentTermDays = h.PaymentTermDays,
            PaymentScheduleTemplateId = h.PaymentScheduleTemplateId, DueDate = h.DueDate, CustomerOrderRef = h.CustomerOrderRef, ContractRef = h.ContractRef,
            BuyerReference = h.BuyerReference, SalesAgentId = h.SalesAgentId, CostCenterId = h.CostCenterId, ProjectId = h.ProjectId, NetAmount = h.NetAmount,
            VatAmount = h.VatAmount, TotalAmount = h.TotalAmount, AmountDue = h.AmountDue, NetAmountRon = h.NetAmountRon, VatAmountRon = h.VatAmountRon,
            TotalAmountRon = h.TotalAmountRon, CostAmountRon = h.CostAmountRon, Notes = h.Notes, LegalMentions = h.LegalMentions,
            BillingPeriodTo = h.BillingPeriodTo, AdvanceOrderId = h.AdvanceOrderId, ConsignmentReportId = h.ConsignmentReportId,
            ReasonId = h.ReasonId, ReasonNote = h.ReasonNote, CreditPeriodFrom = h.CreditPeriodFrom, CreditPeriodTo = h.CreditPeriodTo, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        FROM sales.SalesInvoice AS i
        CROSS JOIN OPENJSON(@Header) WITH (DocDate date, TaxPointDate date, PayerPartnerId int, DeliveryPointId int, WarehouseId int, CurrencyCode char(3),
            ExchangeRate decimal(19,6), ExchangeRateDate date, VatOnCollection bit, PaymentMethodId int, PaymentTermDays smallint,
            PaymentScheduleTemplateId int, DueDate date, CustomerOrderRef nvarchar(50), ContractRef nvarchar(50), BuyerReference nvarchar(100),
            SalesAgentId int, CostCenterId int, ProjectId int, NetAmount decimal(19,4), VatAmount decimal(19,4), TotalAmount decimal(19,4),
            AmountDue decimal(19,4), NetAmountRon decimal(19,4), VatAmountRon decimal(19,4), TotalAmountRon decimal(19,4), CostAmountRon decimal(19,4),
            Notes nvarchar(1000), LegalMentions nvarchar(1000), BillingPeriodTo date, AdvanceOrderId bigint, ConsignmentReportId bigint, ReasonId int, ReasonNote nvarchar(500),
            CreditPeriodFrom date, CreditPeriodTo date) AS h
        WHERE i.Id = @Id;
        DELETE FROM sales.SalesInvoiceLine WHERE InvoiceId = @Id;
        DELETE FROM sales.SalesInvoiceVatSummary WHERE InvoiceId = @Id;
        DELETE FROM sales.SalesInvoiceDueDate WHERE InvoiceId = @Id;
    END;

    INSERT INTO sales.SalesInvoiceLine (InvoiceId, [LineNo], SourceKind, DeliveryNoteLineId, SalesOrderLineId, ItemVariantId, ServiceText, UomId, Qty, QtyBase,
        ListPrice, UnitPrice, DiscountPct, VatRateId, VatPercent, VatCategoryCode, VatExemptionReasonId, NetAmount, VatAmount, NetAmountRon, VatAmountRon,
        CustomerItemCode, CnCode, DeliveryPointId, DeliveryDate, UnitCostRon, CostAmountRon, BillingPlanLineId, ConsignmentReportLineId, AdvanceInvoiceId,
        OriginalInvoiceLineId, OriginalInvoiceId, ReturnLineId, AssetId, AssetInventoryNumber)
    SELECT @Id, j.[LineNo], j.SourceKind, j.DeliveryNoteLineId, j.SalesOrderLineId, j.ItemVariantId, j.ServiceText, j.UomId, j.Qty, j.QtyBase, j.ListPrice,
        j.UnitPrice, ISNULL(j.DiscountPct, 0), j.VatRateId, j.VatPercent, j.VatCategoryCode, j.VatExemptionReasonId, j.NetAmount, j.VatAmount, j.NetAmountRon,
        j.VatAmountRon, j.CustomerItemCode, j.CnCode, j.DeliveryPointId, j.DeliveryDate, j.UnitCostRon, j.CostAmountRon, j.BillingPlanLineId,
        j.ConsignmentReportLineId, j.AdvanceInvoiceId, j.OriginalInvoiceLineId, j.OriginalInvoiceId, j.ReturnLineId, j.AssetId, j.AssetInventoryNumber
    FROM OPENJSON(@Lines) WITH ([LineNo] smallint, SourceKind tinyint, DeliveryNoteLineId bigint, SalesOrderLineId bigint, ItemVariantId int,
        ServiceText nvarchar(300), UomId int, Qty decimal(19,6), QtyBase decimal(19,6), ListPrice decimal(19,6), UnitPrice decimal(19,6),
        DiscountPct decimal(9,4), VatRateId int, VatPercent decimal(9,4), VatCategoryCode varchar(2), VatExemptionReasonId int, NetAmount decimal(19,4),
        VatAmount decimal(19,4), NetAmountRon decimal(19,4), VatAmountRon decimal(19,4), CustomerItemCode nvarchar(50), CnCode nvarchar(10),
        DeliveryPointId int, DeliveryDate date, UnitCostRon decimal(19,6), CostAmountRon decimal(19,4), BillingPlanLineId bigint,
        ConsignmentReportLineId bigint, AdvanceInvoiceId bigint, OriginalInvoiceLineId bigint, OriginalInvoiceId bigint, ReturnLineId bigint, AssetId bigint,
        AssetInventoryNumber nvarchar(30)) AS j;

    INSERT INTO sales.SalesInvoiceVatSummary (InvoiceId, VatCategoryCode, VatRate, TaxableAmount, VatAmount, TaxableAmountRon, VatAmountRon, ExemptionReasonCode,
        ExemptionReasonText)
    SELECT @Id, v.Category, v.VatPercent, v.TaxableAmount, v.VatAmount, v.TaxableAmountRon, v.VatAmountRon, v.ReasonCode, v.ReasonText
    FROM OPENJSON(@Vat) WITH (Category varchar(2), VatPercent decimal(9,4), TaxableAmount decimal(19,4), VatAmount decimal(19,4),
        TaxableAmountRon decimal(19,4), VatAmountRon decimal(19,4), ReasonCode varchar(30), ReasonText nvarchar(300)) AS v;

    INSERT INTO sales.SalesInvoiceDueDate (InvoiceId, Seq, DueDate, Amount)
    SELECT @Id, d.Seq, d.DueDate, d.Amount FROM OPENJSON(@Dues) WITH (Seq tinyint, DueDate date, Amount decimal(19,4)) AS d;

    -- Liniile din aviz sau comanda sunt ale firmei si ale clientului facturii.
    IF EXISTS (SELECT 1 FROM sales.SalesInvoiceLine AS l
               JOIN sales.SalesInvoice AS i ON i.Id = l.InvoiceId
               LEFT JOIN sales.SalesDeliveryNoteLine AS dl ON dl.Id = l.DeliveryNoteLineId
               LEFT JOIN sales.SalesDeliveryNote AS d ON d.Id = dl.DeliveryNoteId
               LEFT JOIN sales.SalesOrderLine AS ol ON ol.Id = l.SalesOrderLineId
               LEFT JOIN sales.SalesOrder AS o ON o.Id = ol.SalesOrderId
               WHERE l.InvoiceId = @Id AND ((d.Id IS NOT NULL AND (d.CompanyId <> @CompanyId OR d.PartnerId <> i.PartnerId))
                                        OR (o.Id IS NOT NULL AND (o.CompanyId <> @CompanyId OR o.PartnerId <> i.PartnerId))))
        THROW 52500, N'Factura cuprinde avizele și comenzile unui singur client al firmei.', 1;

    -- Liniile planului si ale raportului sunt ale planului si raportului facturii; avansurile regularizate sunt facturi de avans validate ale clientului.
    IF EXISTS (SELECT 1 FROM sales.SalesInvoiceLine AS l
               LEFT JOIN sales.BillingPlanLine AS pl ON pl.Id = l.BillingPlanLineId
               LEFT JOIN sales.ConsignmentReportLine AS rl ON rl.Id = l.ConsignmentReportLineId
               WHERE l.InvoiceId = @Id AND ((l.BillingPlanLineId IS NOT NULL AND (@PlanId IS NULL OR pl.PlanId <> @PlanId))
                                        OR (l.ConsignmentReportLineId IS NOT NULL AND (@ReportId IS NULL OR rl.ReportId <> @ReportId))))
        THROW 52020, N'Linia facturii nu aparține planului sau raportului facturii.', 1;
    IF EXISTS (SELECT 1 FROM sales.SalesInvoiceLine AS l
               LEFT JOIN sales.SalesInvoice AS a ON a.Id = l.AdvanceInvoiceId
               WHERE l.InvoiceId = @Id AND l.AdvanceInvoiceId IS NOT NULL
                 AND (a.Id IS NULL OR a.CompanyId <> @CompanyId OR a.PartnerId <> @PartnerId OR a.InvoiceKind <> 2 OR a.[Status] NOT IN (3, 4)))
        THROW 52520, N'Se regularizează doar facturile de avans validate ale clientului.', 1;
    IF EXISTS (SELECT 1 FROM sales.SalesInvoiceLine AS l
               JOIN sales.SalesInvoice AS a ON a.Id = l.AdvanceInvoiceId
               JOIN sales.SalesInvoice AS i ON i.Id = l.InvoiceId
               WHERE l.InvoiceId = @Id AND a.CurrencyCode <> i.CurrencyCode)
        THROW 52521, N'Avansul se regularizează doar pe o factură în aceeași monedă.', 1;

    IF EXISTS (SELECT 1 FROM sales.SalesInvoice WHERE Id = @Id AND IsReversal = 1)
        EXEC sales.usp_Credit_Check @CompanyId = @CompanyId, @Id = @Id;
    ELSE IF EXISTS (SELECT 1 FROM sales.SalesInvoiceLine WHERE InvoiceId = @Id AND SourceKind IN (7, 8, 9))
        THROW 52725, N'Liniile de creditare stau doar pe o notă de credit.', 1;

    UPDATE sales.SalesDeliveryNote SET InvoiceId = NULL WHERE InvoiceId = @Id AND IsInvoiceDelivery = 1 AND (@NoteId IS NULL OR Id <> @NoteId);
    IF @NoteId IS NOT NULL
        UPDATE sales.SalesDeliveryNote SET InvoiceId = @Id WHERE Id = @NoteId;

    COMMIT;
    SELECT Id, RowVersion FROM sales.SalesInvoice WHERE Id = @Id;
    SELECT [LineNo], Id FROM sales.SalesInvoiceLine WHERE InvoiceId = @Id;
END;
