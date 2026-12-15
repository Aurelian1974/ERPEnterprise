CREATE OR ALTER PROCEDURE fa.usp_AssetIntake_SourceAssets
    @CompanyId           int,
    @SourceDocumentType  varchar(40),
    @SourceLineId        bigint
AS
BEGIN
    -- Fisele intrate (sau in ciorna) dintr-o linie sursa (02.15 M2.4b, ajustarea de pret NIR -> factura): intrarile in ciorna (1) sau validate (2), fara fisele anulate.
    -- IsDepreciated: fisa are deja amortizare calculata in jurnal (ajustarea devine prospectiva).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT i.Id AS AssetIntakeId, i.[Status] AS IntakeStatus, l.Id AS IntakeLineId, l.AssetId,
           CAST(CASE WHEN EXISTS (SELECT 1 FROM fa.AssetLedger AS g WHERE g.AssetId = l.AssetId AND g.MovementType = 'DEPRECIATION') THEN 1 ELSE 0 END AS bit)
               AS IsDepreciated
    FROM fa.AssetIntakeLine AS l
    JOIN fa.AssetIntake AS i ON i.Id = l.AssetIntakeId
    JOIN fa.Asset AS a ON a.Id = l.AssetId
    WHERE i.CompanyId = @CompanyId AND l.SourceDocumentType = @SourceDocumentType AND l.SourceLineId = @SourceLineId AND i.[Status] IN (1, 2) AND a.[Status] <> 9
    ORDER BY l.AssetIntakeId, l.LineNumber;
END;
