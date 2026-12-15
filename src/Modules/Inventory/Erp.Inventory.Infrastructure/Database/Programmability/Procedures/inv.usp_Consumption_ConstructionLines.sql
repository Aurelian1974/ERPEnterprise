CREATE OR ALTER PROCEDURE inv.usp_Consumption_ConstructionLines
    @CompanyId int,
    @LineIds   nvarchar(max) = NULL,
    @ProjectId int = NULL
AS
BEGIN
    -- Liniile de investitie ale bonurilor de consum validate si nestornate (02.15 M2 3.5, pasul M2.5b), citite de Mijloace fixe (coada si adaugarea INC-BC):
    -- cantitatea de baza si costul inregistrat (contat pe 231.INV), proiectul efectiv (al liniei sau al bonului). @LineIds (JSON) sau @ProjectId restrang lista.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT d.Id AS DocumentId, d.Number, d.DocumentDate, d.AccountingDate, l.Id AS LineId, l.LineNumber, l.ItemVariantId, v.Code AS VariantCode,
        l.ItemNameSnapshot AS ItemName, ABS(l.QtyBase) AS QtyBase, ABS(ISNULL(l.CostAmountPosted, 0)) AS CostAmount, COALESCE(l.ProjectId, d.ProjectId) AS ProjectId,
        COALESCE(l.CostCenterId, d.CostCenterId) AS CostCenterId, COALESCE(l.FromWarehouseId, d.FromWarehouseId) AS WarehouseId, w.Code AS WarehouseCode
    FROM inv.StockDocument AS d
    JOIN inv.StockDocumentLine AS l ON l.DocumentId = d.Id
    JOIN core.ItemVariant AS v ON v.Id = l.ItemVariantId
    LEFT JOIN inv.Warehouse AS w ON w.Id = COALESCE(l.FromWarehouseId, d.FromWarehouseId)
    WHERE d.CompanyId = @CompanyId AND d.DocumentType = 'BC' AND d.[Status] = 2 AND d.IsReversal = 0 AND l.ToConstruction = 1
      AND (@LineIds IS NULL OR l.Id IN (SELECT TRY_CAST([value] AS bigint) FROM OPENJSON(@LineIds)))
      AND (@ProjectId IS NULL OR COALESCE(l.ProjectId, d.ProjectId) = @ProjectId)
    ORDER BY d.DocumentDate, d.Id, l.LineNumber;
END;
