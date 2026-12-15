CREATE OR ALTER PROCEDURE fa.usp_AssetRestructure_Effects
    @CompanyId  int,
    @Id         bigint
AS
BEGIN
    -- Efectul compunerii sau descompunerii (02.15 M4 3.4) din jurnal, pe fisa si regim, numai randurile validarii (scrise inaintea ValidatedAt; stornarea le
    -- adauga negate, mai tarziu): fisa, numarul, regimul, felul miscarii si sumele. Pentru planul refacut si evenimentul MijlocFixRestructurat.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT g.AssetId, a.InventoryNumber, g.BookCode, g.MovementType, SUM(g.GrossDelta) AS GrossDelta, SUM(g.DepreciationDelta) AS DepreciationDelta,
           SUM(g.ImpairmentDelta) AS ImpairmentDelta, SUM(g.ReserveDelta) AS ReserveDelta
    FROM fa.AssetLedger AS g
    JOIN fa.Asset AS a ON a.Id = g.AssetId AND a.CompanyId = @CompanyId
    WHERE g.DocumentType = 'FixedAssets.AssetRestructure' AND g.DocumentId = @Id
      AND g.CreatedAt <= (SELECT r.ValidatedAt FROM fa.AssetRestructure AS r WHERE r.Id = @Id AND r.CompanyId = @CompanyId)
    GROUP BY g.AssetId, a.InventoryNumber, g.BookCode, g.MovementType
    ORDER BY CASE WHEN g.MovementType LIKE '%[_]OUT' THEN 0 ELSE 1 END, a.InventoryNumber, g.BookCode;
END;
