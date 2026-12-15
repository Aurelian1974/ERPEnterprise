CREATE OR ALTER PROCEDURE purch.usp_Rfq_ResponseLines
    @CompanyId int,
    @Id        bigint,
    @PartnerId int
AS
BEGIN
    -- Liniile Excelului de raspuns pentru un furnizor (02.04 A2 3.4): codul si denumirea furnizorului din catalog, cand exista (A1 3.5).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT l.Id AS RfqLineId, l.LineNumber, v.Code AS VariantCode, si.SupplierCode, COALESCE(si.SupplierName, v.Name, l.Description) AS Name, m.Code AS UomCode, l.Qty,
           l.NeededBy, l.Specification
    FROM purch.RfqLine AS l
    JOIN purch.Rfq AS r ON r.Id = l.RfqId AND r.CompanyId = @CompanyId
    JOIN core.UnitOfMeasure AS m ON m.Id = l.UomId
    LEFT JOIN core.ItemVariant AS v ON v.Id = l.ItemVariantId
    OUTER APPLY (SELECT TOP (1) x.SupplierCode, x.SupplierName FROM purch.SupplierItem AS x
                 WHERE x.CompanyId = @CompanyId AND x.PartnerId = @PartnerId AND x.ItemVariantId = l.ItemVariantId AND x.IsActive = 1
                 ORDER BY x.IsPreferred DESC, x.Id) AS si
    WHERE l.RfqId = @Id
    ORDER BY l.LineNumber;
END;
GO
