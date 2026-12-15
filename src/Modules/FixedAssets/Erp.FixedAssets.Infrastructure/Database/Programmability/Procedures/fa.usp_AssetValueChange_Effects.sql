CREATE OR ALTER PROCEDURE fa.usp_AssetValueChange_Effects
    @CompanyId  int,
    @Id         bigint
AS
BEGIN
    -- Efectele unui document de modificare a valorii validat (02.15 M4 3.2), pentru nota si evenimentul MijlocFixModificat: apelata de validare si de
    -- stornare (inaintea randurilor de storno). Liniile cu fisa contata pe BOOK (componenta, daca s-a creat), grupa, centrul de cost curent si sursa;
    -- apoi sumele documentului din jurnal pe linie, fisa, regim si tip de miscare.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT l.Id AS LineId, l.LineNumber, l.AssetId, l.ComponentAssetId, a.InventoryNumber, a.AssetGroupId, cc.CostCenterId, l.SourceDocumentType,
           l.SourceDocumentId, l.SourceLineId, l.Amount, l.OldAssetGroupId
    FROM fa.AssetValueChangeLine AS l
    JOIN fa.AssetValueChange AS d ON d.Id = l.AssetValueChangeId AND d.CompanyId = @CompanyId
    JOIN fa.Asset AS a ON a.Id = COALESCE(l.ComponentAssetId, l.AssetId)
    OUTER APPLY (SELECT TOP (1) p.CostCenterId FROM fa.AssetPlacement AS p WHERE p.AssetId = a.Id ORDER BY p.ValidFrom DESC) AS cc
    WHERE l.AssetValueChangeId = @Id
    ORDER BY l.LineNumber;

    SELECT g.DocumentLineId AS LineId, g.AssetId, g.BookCode, g.MovementType, SUM(g.GrossDelta) AS GrossDelta, SUM(g.DepreciationDelta) AS DepreciationDelta,
           SUM(g.ImpairmentDelta) AS ImpairmentDelta, SUM(g.ReserveDelta) AS ReserveDelta
    FROM fa.AssetLedger AS g
    JOIN fa.AssetValueChange AS d ON d.Id = g.DocumentId AND d.CompanyId = @CompanyId
    WHERE g.DocumentType = 'FixedAssets.AssetValueChange' AND g.DocumentId = @Id
    GROUP BY g.DocumentLineId, g.AssetId, g.BookCode, g.MovementType
    ORDER BY g.DocumentLineId, g.AssetId, g.BookCode;
END;
