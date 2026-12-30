CREATE OR ALTER PROCEDURE inv.usp_LandedCost_AllocatedOfInvoice
    @CompanyId         int,
    @SourceKind        tinyint,
    @SupplierInvoiceId bigint
AS
BEGIN
    -- Cat au adaugat la fiecare miscare de intrare documentele CA validate, de felul @SourceKind, ale facturii de furnizor @SupplierInvoiceId (02.05, S3 3.3):
    -- sumele de intors la stornarea ei. Doar din firma data; factura fara CA nu are randuri.
    -- Cifrele: LandedCost.[Status] 2 = validat; SourceKind 1 = factura de servicii, 2 = diferenta de pret, 3 = reducere dupa receptie.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT l.MovementId, SUM(l.AllocatedAmount) AS Amount
    FROM inv.LandedCost AS c
    JOIN inv.LandedCostLine AS l ON l.LandedCostId = c.Id
    WHERE c.SupplierInvoiceId = @SupplierInvoiceId AND c.CompanyId = @CompanyId AND c.SourceKind = @SourceKind AND c.[Status] = 2
    GROUP BY l.MovementId
    ORDER BY l.MovementId;
END;
