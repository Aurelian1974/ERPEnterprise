CREATE OR ALTER PROCEDURE inv.usp_Consumption_Source
    @CompanyId int,
    @Mode      tinyint,
    @Ids       nvarchar(max) = NULL,
    @Statuses  nvarchar(max) = NULL,
    @WarehouseId int = NULL
AS
BEGIN
    -- Bonul de consum ca document sursa (02.05 S2 3.7; Nucleu 3.6.2): INC-BC (grupul CIP_IN, liniile pe investitie, pasul M2.5b al Mijloacelor fixe).
    -- @Mode 1: bonurile validate ale firmei (nu stornarile); 2: liniile bonurilor din @Ids (JSON), in cantitate de baza, doar din firma data.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @Mode = 1
        SELECT d.Id AS DocumentId, d.Number, d.DocumentDate AS DocDate, d.[Status]
        FROM inv.StockDocument AS d
        WHERE d.CompanyId = @CompanyId AND d.DocumentType = 'BC' AND d.IsReversal = 0 AND d.Number IS NOT NULL
          AND (@Statuses IS NULL OR d.[Status] IN (SELECT TRY_CAST([value] AS tinyint) FROM OPENJSON(@Statuses)))
          AND (@WarehouseId IS NULL OR d.FromWarehouseId = @WarehouseId)
        ORDER BY d.DocumentDate DESC, d.Id DESC;
    ELSE
        SELECT d.Id AS DocumentId, l.Id AS LineId, d.[Status] AS DocumentStatus, ABS(l.QtyBase) AS Qty, v.Code + N' · ' + l.ItemNameSnapshot AS Label, u.Code AS Unit
        FROM inv.StockDocument AS d
        JOIN inv.StockDocumentLine AS l ON l.DocumentId = d.Id
        JOIN core.ItemVariant AS v ON v.Id = l.ItemVariantId
        JOIN core.Item AS i ON i.Id = v.ItemId
        JOIN core.UnitOfMeasure AS u ON u.Id = i.BaseUomId
        WHERE d.CompanyId = @CompanyId AND d.DocumentType = 'BC' AND d.Id IN (SELECT TRY_CAST([value] AS int) FROM OPENJSON(@Ids))
        ORDER BY d.Id, l.LineNumber;
END;
