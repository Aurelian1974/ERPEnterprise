CREATE OR ALTER PROCEDURE fin.usp_Saft_ReadInvoiceItems
    @CompanyId  int,
    @Documents  nvarchar(max)
AS
BEGIN
    -- Articolele facturilor unei pagini D406 (C4.5b): liniile cu articole retinute la contare pentru documentele date ([{"type", "id"}]).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SELECT i.SourceDocumentType, i.SourceDocumentId, i.LineNumber, i.ItemCode, i.Description, i.Quantity, i.UomCode, i.UnitPrice, i.AmountRon,
        i.VatRateCode, i.VatPercent, i.VatAmountRon
    FROM OPENJSON(@Documents) WITH (DocumentType varchar(50) '$.type', DocumentId bigint '$.id') AS d
    JOIN fin.InvoiceItemLine AS i ON i.CompanyId = @CompanyId AND i.SourceDocumentType = d.DocumentType AND i.SourceDocumentId = d.DocumentId
    ORDER BY i.SourceDocumentType, i.SourceDocumentId, i.LineNumber;
END;
