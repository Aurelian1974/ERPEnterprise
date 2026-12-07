CREATE OR ALTER PROCEDURE fin.usp_InvoiceItemLine_Write
    @CompanyId           int,
    @SourceDocumentType  varchar(50),
    @SourceDocumentId    bigint,
    @DocumentDate        date,
    @Items               nvarchar(max)
AS
BEGIN
    -- Articolele unei facturi contate (C4.5b), din blocul de contare al modulului emitent: inlocuiesc liniile documentului (contarea e idempotenta).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    DELETE FROM fin.InvoiceItemLine WHERE CompanyId = @CompanyId AND SourceDocumentType = @SourceDocumentType AND SourceDocumentId = @SourceDocumentId;
    INSERT INTO fin.InvoiceItemLine (CompanyId, SourceDocumentType, SourceDocumentId, DocumentDate, LineNumber, ItemCode, Description, Quantity, UomCode,
        UnitPrice, AmountRon, VatRateCode, VatPercent, VatAmountRon)
    SELECT @CompanyId, @SourceDocumentType, @SourceDocumentId, @DocumentDate, j.LineNumber, j.ItemCode, j.Description, j.Quantity, j.UomCode,
        j.UnitPrice, j.AmountRon, j.VatRateCode, j.VatPercent, j.VatAmountRon
    FROM OPENJSON(@Items) WITH (LineNumber int '$.lineNumber', ItemCode nvarchar(50) '$.itemCode', Description nvarchar(500) '$.description',
        Quantity decimal(19,6) '$.quantity', UomCode nvarchar(20) '$.uomCode', UnitPrice decimal(19,6) '$.unitPrice', AmountRon decimal(19,2) '$.amountRon',
        VatRateCode nvarchar(10) '$.vatRateCode', VatPercent decimal(19,6) '$.vatPercent', VatAmountRon decimal(19,2) '$.vatAmountRon') AS j;
END;
