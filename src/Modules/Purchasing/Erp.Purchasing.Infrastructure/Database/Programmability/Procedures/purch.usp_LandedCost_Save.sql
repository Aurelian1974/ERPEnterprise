CREATE OR ALTER PROCEDURE purch.usp_LandedCost_Save
    @CompanyId         int,
    @TransactionTypeId int,
    @InvoiceId         bigint,
    @AllocationDate    date,
    @Basis             tinyint,
    @Component         tinyint,
    @AmountRon         decimal(19,4),
    @Sources           nvarchar(max),
    @Targets           nvarchar(max),
    @UserId            int
AS
BEGIN
    -- CA-NIR (02.04 A6 4.5): documentul cu sursele (liniile de cost ale facturii) si tintele (liniile NIR-urilor), consumul liniilor de cost (53655) si componenta noua pe
    -- fiecare linie NIR, ca structura costului sa ramana explicabila.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @S TABLE (InvoiceLineId bigint PRIMARY KEY, AmountRon decimal(19,4));
    INSERT INTO @S SELECT InvoiceLineId, AmountRon FROM OPENJSON(@Sources) WITH (InvoiceLineId bigint, AmountRon decimal(19,4));
    DECLARE @T TABLE (ReceiptLineId bigint PRIMARY KEY, BasisValue decimal(19,6), AmountRon decimal(19,4));
    INSERT INTO @T SELECT ReceiptLineId, BasisValue, AmountRon FROM OPENJSON(@Targets) WITH (ReceiptLineId bigint, BasisValue decimal(19,6), AmountRon decimal(19,4));

    IF EXISTS (SELECT 1 FROM @S AS s JOIN purch.LandedCostConsumption AS x WITH (UPDLOCK, HOLDLOCK)
               ON x.SourceType = 'SupplierInvoiceLine' AND x.SourceLineId = s.InvoiceLineId)
        THROW 53655, N'O linie de cost a fost deja repartizată pe un NIR sau într-un CA.', 1;

    BEGIN TRANSACTION;

    INSERT INTO purch.LandedCostAllocation (CompanyId, TransactionTypeId, SourceType, SourceDocumentId, AllocationDate, Basis, Component, AmountRon, CreatedBy)
    VALUES (@CompanyId, @TransactionTypeId, 'Purchasing.SupplierInvoice', @InvoiceId, @AllocationDate, @Basis, @Component, @AmountRon, @UserId);
    DECLARE @Id bigint = SCOPE_IDENTITY();

    INSERT INTO purch.LandedCostAllocationSource (AllocationId, SourceLineId, AmountRon) SELECT @Id, InvoiceLineId, AmountRon FROM @S;
    INSERT INTO purch.LandedCostAllocationTarget (AllocationId, ReceiptLineId, BasisValue, AmountRon) SELECT @Id, ReceiptLineId, BasisValue, AmountRon FROM @T;
    INSERT INTO purch.LandedCostConsumption (SourceType, SourceLineId, LandedCostId, Component, AmountRon)
    SELECT 'SupplierInvoiceLine', InvoiceLineId, @Id, @Component, AmountRon FROM @S;
    INSERT INTO purch.GoodsReceiptLineCost (ReceiptLineId, Component, SourceType, SourceLineId, AmountRon, AllocationBasis, LandedCostId)
    SELECT ReceiptLineId, @Component, 'LandedCostAllocation', @Id, AmountRon, @Basis, @Id FROM @T;

    COMMIT;

    SELECT @Id;
END;
