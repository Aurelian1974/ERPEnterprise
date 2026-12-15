CREATE OR ALTER PROCEDURE fa.usp_DisposalReport_Register
    @CompanyId          int,
    @From               date,
    @To                 date,
    @TransactionTypeId  int = NULL,
    @AssetGroupId       int = NULL
AS
BEGIN
    -- Registrul iesirilor (02.15 M5 10, macheta m5-05; pasul M5.7): iesirile validate (nestornate) din perioada, pe fisa (si componentele ei), cu
    -- valorile la iesire BOOK, valoarea fiscala ramasa (TAX) si venitul liniei (pretul facturii, valoarea de aport). Rezultatul il calculeaza C#.
    -- Filtrele: tranzactia si grupa fisei la iesire. Baza si pentru „Rezultatul din cedari”. Venitul cuprinde notele de credit valorice (decizia D4).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT d.Id AS DisposalId, d.Number, d.DocumentDate, tt.Code AS TransactionCode, d.DisposalKind, l.AssetId, a.InventoryNumber, a.Name,
           g.Code AS AssetGroupCode, CAST(CASE WHEN l.ParentLineId IS NULL THEN 0 ELSE 1 END AS bit) AS IsComponent, p.Name AS PartnerName,
           ISNULL(b.GrossValue, 0) AS GrossValue, ISNULL(b.AccumulatedDepreciation, 0) AS AccumulatedDepreciation, ISNULL(b.Impairment, 0) AS Impairment,
           ISNULL(b.NetValue, 0) AS NetValue, ISNULL(x.NetValue, 0) AS TaxNetValue,
           l.IncomeAmount + (SELECT ISNULL(SUM(j.Amount), 0) FROM fa.AssetDisposalIncomeAdjustment AS j WHERE j.AssetDisposalLineId = l.Id) AS IncomeAmount
    FROM fa.AssetDisposal AS d
    JOIN core.TransactionType AS tt ON tt.Id = d.TransactionTypeId
    JOIN fa.AssetDisposalLine AS l ON l.AssetDisposalId = d.Id
    JOIN fa.Asset AS a ON a.Id = l.AssetId
    JOIN fa.AssetGroup AS g ON g.Id = ISNULL(l.AssetGroupId, a.AssetGroupId)
    LEFT JOIN core.Partner AS p ON p.Id = d.PartnerId
    LEFT JOIN fa.AssetDisposalLineBook AS b ON b.AssetDisposalLineId = l.Id AND b.BookCode = 'BOOK'
    LEFT JOIN fa.AssetDisposalLineBook AS x ON x.AssetDisposalLineId = l.Id AND x.BookCode = 'TAX'
    WHERE d.CompanyId = @CompanyId AND d.Status = 3 AND d.DocumentDate >= @From AND d.DocumentDate <= @To
      AND (@TransactionTypeId IS NULL OR d.TransactionTypeId = @TransactionTypeId)
      AND (@AssetGroupId IS NULL OR ISNULL(l.AssetGroupId, a.AssetGroupId) = @AssetGroupId)
    ORDER BY d.DocumentDate, d.Id, l.LineNumber;
END;
