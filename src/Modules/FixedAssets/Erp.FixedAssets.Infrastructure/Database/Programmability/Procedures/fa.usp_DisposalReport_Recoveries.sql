CREATE OR ALTER PROCEDURE fa.usp_DisposalReport_Recoveries
    @CompanyId  int,
    @From       date,
    @To         date
AS
BEGIN
    -- Materialele recuperate (02.15 M5 10; pasul M5.7): din casarile validate (nestornate) in perioada, articolul, cantitatea, pretul de
    -- valorificare, valoarea si intrarea NIR-REC creata in Stocuri.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT d.Id AS DisposalId, d.Number, d.DocumentDate, v.Code AS VariantCode, v.Name AS VariantName, u.Code AS UomCode, r.Qty, r.UnitPrice, r.Amount,
           d.RecoveryStockNumber
    FROM fa.AssetDisposalRecovery AS r
    JOIN fa.AssetDisposal AS d ON d.Id = r.AssetDisposalId
    JOIN core.ItemVariant AS v ON v.Id = r.ItemVariantId
    JOIN core.Item AS i ON i.Id = v.ItemId
    JOIN core.UnitOfMeasure AS u ON u.Id = i.BaseUomId
    WHERE d.CompanyId = @CompanyId AND d.Status = 3 AND d.DocumentDate >= @From AND d.DocumentDate <= @To
    ORDER BY d.DocumentDate, d.Id, r.LineNumber;
END;
