CREATE OR ALTER PROCEDURE sales.usp_Invoice_Delete
    @CompanyId  int,
    @Id         bigint,
    @RowVersion binary(8)
AS
BEGIN
    -- Sterge ciorna facturii (02.03, V5 3.1) si avizul ei intern in ciorna (factura cu livrare). Factura validata se storneaza (52504). Lipsa (52020);
    -- versiune diferita (52017). Legaturile in ciorna le dezactiveaza aplicatia, in aceeasi tranzactie.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    BEGIN TRANSACTION;
    DECLARE @Status tinyint, @Current binary(8);
    SELECT @Status = [Status], @Current = RowVersion FROM sales.SalesInvoice WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @Status IS NULL
        THROW 52020, N'Factura nu există în firmă.', 1;
    IF @Current <> @RowVersion
        THROW 52017, N'Factura a fost schimbată de alt utilizator; reîncărcați datele.', 1;
    IF @Status <> 1
        THROW 52504, N'Factura validată nu se șterge; stornați-o.', 1;

    DECLARE @Notes TABLE (Id bigint PRIMARY KEY);
    INSERT INTO @Notes (Id) SELECT Id FROM sales.SalesDeliveryNote WHERE InvoiceId = @Id AND IsInvoiceDelivery = 1 AND [Status] = 1;
    DELETE FROM sales.SalesInvoiceLine WHERE InvoiceId = @Id;
    DELETE FROM sales.SalesInvoiceVatSummary WHERE InvoiceId = @Id;
    DELETE FROM sales.SalesInvoiceDueDate WHERE InvoiceId = @Id;
    DELETE FROM sales.PenaltyInvoice WHERE InvoiceId = @Id;
    UPDATE sales.SalesDeliveryNote SET InvoiceId = NULL WHERE InvoiceId = @Id;
    UPDATE sales.CustomerReturn SET CreditNoteId = NULL WHERE CreditNoteId = @Id;
    -- Nota de rabat stearsa: decontul redevine aprobat, fara nota (V6 3.5).
    UPDATE sales.SalesInvoice SET RebateSettlementId = NULL WHERE Id = @Id AND RebateSettlementId IS NOT NULL;
    UPDATE sales.RebateSettlement SET CreditNoteId = NULL, [Status] = 2 WHERE CreditNoteId = @Id;
    DELETE lot FROM sales.SalesDeliveryNoteLot AS lot JOIN sales.SalesDeliveryNoteLine AS l ON l.Id = lot.LineId WHERE l.DeliveryNoteId IN (SELECT Id FROM @Notes);
    DELETE FROM sales.SalesDeliveryNoteLine WHERE DeliveryNoteId IN (SELECT Id FROM @Notes);
    DELETE FROM sales.SalesDeliveryNote WHERE Id IN (SELECT Id FROM @Notes);
    DELETE FROM sales.SalesInvoice WHERE Id = @Id;
    COMMIT;
END;
