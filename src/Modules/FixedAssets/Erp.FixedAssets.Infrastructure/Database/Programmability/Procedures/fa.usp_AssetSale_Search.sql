CREATE OR ALTER PROCEDURE fa.usp_AssetSale_Search
    @CompanyId       int,
    @Search          nvarchar(100) = NULL,
    @SalesInvoiceId  bigint = NULL,
    @Date            date
AS
BEGIN
    -- Fisele pentru linia facturii FV-MF (02.15 M5 3.2 pasul 1, pasul M5.3): ale firmei, in starile 1-4, fara componentele (ies cu parintele),
    -- neincluse in alta iesire in ciorna si nerezervate de alta factura decat @SalesInvoiceId; dupa prefixul numarului de inventar sau al denumirii
    -- (SARGable pe InventoryNumberKey si NameSearch), cel mult 30, cu centrul de cost la @Date (venitul 7583 il preia).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Prefix nvarchar(101) = NULLIF(LTRIM(RTRIM(@Search)), N'') + N'%';

    SELECT TOP (30) a.Id AS AssetId, a.InventoryNumber, a.Name,
           (SELECT TOP (1) p.CostCenterId FROM fa.AssetPlacement AS p
            WHERE p.AssetId = a.Id AND p.ValidFrom <= @Date AND (p.ValidTo IS NULL OR p.ValidTo >= @Date) ORDER BY p.ValidFrom DESC) AS CostCenterId,
           a.Status
    FROM fa.Asset AS a
    WHERE a.CompanyId = @CompanyId AND a.Status IN (1, 2, 3, 4) AND a.ParentAssetId IS NULL
      AND (@Prefix IS NULL OR a.InventoryNumberKey LIKE UPPER(@Prefix) OR a.NameSearch LIKE @Prefix)
      AND NOT EXISTS (SELECT 1 FROM fa.AssetDisposalLine AS l JOIN fa.AssetDisposal AS d ON d.Id = l.AssetDisposalId
                      WHERE l.AssetId = a.Id AND d.Status = 1)
      AND NOT EXISTS (SELECT 1 FROM fa.AssetSaleReservation AS r
                      WHERE r.AssetId = a.Id AND (@SalesInvoiceId IS NULL OR r.SalesInvoiceId <> @SalesInvoiceId))
    ORDER BY a.InventoryNumber;
END;
