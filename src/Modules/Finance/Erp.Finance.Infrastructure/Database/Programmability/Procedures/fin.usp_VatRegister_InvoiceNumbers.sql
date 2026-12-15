CREATE OR ALTER PROCEDURE fin.usp_VatRegister_InvoiceNumbers
    @CompanyId  int,
    @From       date,
    @To         date
AS
BEGIN
    -- Numerele facturilor emise (Sales.Invoice) din registrul de TVA, pentru completitudinea seriilor din D394 (C4 4.2, C4.4b): seria e partea
    -- de dinaintea cifrelor finale ale numarului, numarul e cifrele finale. Se intorc numerele din perioada (dupa data documentului), cu marcajul
    -- de factura anulata (nota ei stornata in aceeasi perioada), si, pe serie, ultimul numar din anul de dinaintea perioadei (continuitatea plajei).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    WITH d AS (
        SELECT DISTINCT v.DocumentNumber, v.DocumentDate, v.EntryId, v.IsReversal
        FROM fin.VatEntry AS v
        WHERE v.CompanyId = @CompanyId AND v.Direction = 1 AND v.SourceDocumentType = 'Sales.Invoice' AND v.ParentVatEntryId IS NULL
          AND v.DocumentDate BETWEEN DATEFROMPARTS(YEAR(@From), 1, 1) AND @To AND v.DocumentNumber LIKE N'%[0-9]'
    ), n AS (
        SELECT d.DocumentDate, x.Digits,
            LEFT(d.DocumentNumber, LEN(d.DocumentNumber) - x.Digits) AS Series, TRY_CAST(RIGHT(d.DocumentNumber, x.Digits) AS bigint) AS Number,
            CASE WHEN d.IsReversal = 0 AND EXISTS (SELECT 1 FROM fin.JournalEntry AS r
                                                   WHERE r.ReversalOfId = d.EntryId AND r.AccountingDate BETWEEN @From AND @To) THEN 1 ELSE 0 END AS Cancelled
        FROM d
        CROSS APPLY (SELECT CASE WHEN PATINDEX(N'%[^0-9]%', REVERSE(d.DocumentNumber)) = 0 THEN LEN(d.DocumentNumber)
                                 ELSE PATINDEX(N'%[^0-9]%', REVERSE(d.DocumentNumber)) - 1 END AS Digits) AS x
    )
    SELECT n.Series, n.Number, CAST(1 AS bit) AS InPeriod, CAST(MAX(n.Cancelled) AS bit) AS Cancelled
    FROM n WHERE n.DocumentDate >= @From AND n.Number IS NOT NULL AND n.Digits <= 18
    GROUP BY n.Series, n.Number
    UNION ALL
    SELECT n.Series, MAX(n.Number), CAST(0 AS bit), CAST(0 AS bit)
    FROM n WHERE n.DocumentDate < @From AND n.Number IS NOT NULL AND n.Digits <= 18
    GROUP BY n.Series
    ORDER BY Series, InPeriod, Number;
END;
