CREATE OR ALTER PROCEDURE fa.usp_AssetTransfer_Accounting
    @CompanyId  int,
    @Id         bigint
AS
BEGIN
    -- Sumele notei bonului de miscare cu analitice pe loc si gestiune (02.15 M4 3.1, pasul M4.1b), dupa validare sau stornare: pe fiecare linie
    -- analiticul vechi (locul fixat la validare) si cel nou, dupa setarile firmei, si soldurile BOOK ale fisei (valoarea bruta, amortizarea
    -- cumulata, deprecierea). Numai liniile la care analiticul se schimba; nimic cand firma nu tine analitice pe loc sau gestiune. Un segment
    -- cerut care lipseste da analiticul NULL (Finantele trimit nota in coada, pe contul sintetic).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Placement tinyint, @Custody bit;
    SELECT @Placement = PlacementAccountAnalytics, @Custody = CustodyAccountAnalytics FROM fa.FixedAssetSettings WHERE CompanyId = @CompanyId;
    IF ISNULL(@Placement, 0) = 0 AND ISNULL(@Custody, 0) = 0
        RETURN;

    WITH Lines AS (
        SELECT l.LineNumber, l.AssetId, l.CostCenterId,
               CASE WHEN (@Placement = 1 AND ol.Code IS NULL) OR (@Placement = 2 AND ob.Code IS NULL) OR (@Custody = 1 AND oc.Code IS NULL) THEN NULL
                    ELSE CONCAT_WS(N'.', CASE @Placement WHEN 1 THEN ol.Code WHEN 2 THEN ob.Code END, CASE WHEN @Custody = 1 THEN oc.Code END) END AS FromAnalytic,
               CASE WHEN (@Placement = 1 AND nl.Code IS NULL) OR (@Placement = 2 AND nb.Code IS NULL) OR (@Custody = 1 AND nc.Code IS NULL) THEN NULL
                    ELSE CONCAT_WS(N'.', CASE @Placement WHEN 1 THEN nl.Code WHEN 2 THEN nb.Code END, CASE WHEN @Custody = 1 THEN nc.Code END) END AS ToAnalytic
        FROM fa.AssetTransferLine AS l
        JOIN fa.AssetTransfer AS t ON t.Id = l.AssetTransferId AND t.CompanyId = @CompanyId
        LEFT JOIN core.Location AS ol ON ol.Id = l.FromLocationId
        LEFT JOIN core.Branch AS ob ON ob.Id = ol.BranchId
        LEFT JOIN fa.AssetCustody AS oc ON oc.Id = l.FromCustodyId
        LEFT JOIN core.Location AS nl ON nl.Id = l.LocationId
        LEFT JOIN core.Branch AS nb ON nb.Id = nl.BranchId
        LEFT JOIN fa.AssetCustody AS nc ON nc.Id = l.CustodyId
        WHERE l.AssetTransferId = @Id
    )
    SELECT x.LineNumber, x.AssetId, a.InventoryNumber, a.AssetGroupId, x.CostCenterId, x.FromAnalytic, x.ToAnalytic,
           ISNULL(b.GrossValue, 0) AS GrossValue, ISNULL(b.AccumulatedDepreciation, 0) AS AccumulatedDepreciation, ISNULL(b.Impairment, 0) AS Impairment
    FROM Lines AS x
    JOIN fa.Asset AS a ON a.Id = x.AssetId
    LEFT JOIN fa.vw_AssetBookBalance AS b WITH (NOEXPAND) ON b.AssetId = x.AssetId AND b.BookCode = 'BOOK'
    WHERE EXISTS (SELECT x.FromAnalytic EXCEPT SELECT x.ToAnalytic)
    ORDER BY x.LineNumber;
END;
