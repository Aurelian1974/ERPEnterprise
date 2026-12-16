CREATE OR ALTER PROCEDURE sales.usp_Proforma_Lookup
    @CompanyId    int,
    @Mode         tinyint,
    @PartnerId    int = NULL,
    @Ref          nvarchar(200) = NULL,
    @SalesOrderId bigint = NULL,
    @Id           bigint = NULL
AS
BEGIN
    -- Cautarile proformei (V3 3.11, 6): 1 proforma emisa a clientului al carei numar apare in referinta incasarii (cea mai lunga potrivire) · 2 proformele
    -- emise si neincasate ale comenzii (anularea comenzii) · 3 proformele emise neincasate ale clientului (IProformaQueries) · 4 incasarile active ale
    -- proformei.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    IF @Mode = 1
        SELECT TOP (1) p.Id, p.CurrencyCode, p.ExchangeRate
        FROM sales.SalesProforma AS p
        WHERE p.CompanyId = @CompanyId AND p.PartnerId = @PartnerId AND p.[Status] IN (3, 4) AND p.Number IS NOT NULL
          AND (UPPER(LTRIM(RTRIM(@Ref))) = UPPER(p.Number) OR CHARINDEX(UPPER(p.Number), UPPER(@Ref)) > 0)
        ORDER BY LEN(p.Number) DESC, p.Id DESC;
    ELSE IF @Mode = 2
        SELECT p.Id FROM sales.SalesProforma AS p
        WHERE p.CompanyId = @CompanyId AND p.SalesOrderId = @SalesOrderId AND p.[Status] IN (1, 3)
          AND NOT EXISTS (SELECT 1 FROM sales.SalesProformaPayment AS y WHERE y.ProformaId = p.Id AND y.UnlinkedAt IS NULL);
    ELSE IF @Mode = 3
        SELECT p.Id, p.Number, p.DocDate, p.DueDate, p.Kind, p.PartnerId, p.SalesOrderId, p.CurrencyCode, p.TotalAmount, p.PaidAmount
        FROM sales.SalesProforma AS p
        WHERE p.CompanyId = @CompanyId AND p.PartnerId = @PartnerId AND p.[Status] = 3
        ORDER BY p.DueDate, p.Id;
    ELSE IF @Mode = 4
        SELECT y.Id, y.ProformaId, y.SourceModule, y.SourceDocumentId, y.SourceLineId, y.Number, y.PaymentDate, y.Amount, y.AmountRon, y.MatchedBy, y.LinkedAt
        FROM sales.SalesProformaPayment AS y
        JOIN sales.SalesProforma AS p ON p.Id = y.ProformaId AND p.CompanyId = @CompanyId
        WHERE y.ProformaId = @Id AND y.UnlinkedAt IS NULL
        ORDER BY y.PaymentDate, y.Id;
END;
