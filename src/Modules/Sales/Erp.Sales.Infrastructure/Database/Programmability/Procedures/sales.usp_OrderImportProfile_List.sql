CREATE OR ALTER PROCEDURE sales.usp_OrderImportProfile_List
    @CompanyId int,
    @Id        int = NULL
AS
BEGIN
    -- Profilurile CSV ale importului (V3 3.10), toate sau unul.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SELECT p.Id, p.Code, p.Name, p.PartnerId, pa.Name AS PartnerName, p.Delimiter, p.HasHeader, p.DecimalSeparator, p.DateFormat, p.ColumnsJson, p.IsActive,
           p.RowVersion
    FROM sales.OrderImportProfile AS p LEFT JOIN core.Partner AS pa ON pa.Id = p.PartnerId
    WHERE p.CompanyId = @CompanyId AND (@Id IS NULL OR p.Id = @Id)
    ORDER BY p.Code;
END;
