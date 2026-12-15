CREATE OR ALTER PROCEDURE sales.usp_Vehicle_List
    @CompanyId int,
    @Search    nvarchar(30) = NULL
AS
BEGIN
    -- Vehiculele firmei (02.03, V4 3.4); cautarea dupa numar ignora spatiile, liniutele si literele mici (V4-A13).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SELECT Id, PlateNo, Name, CapacityKg, CapacityM3, DefaultTrailerNo, StrictCapacity, IsActive, RowVersion
    FROM sales.Vehicle
    WHERE CompanyId = @CompanyId
      AND (@Search IS NULL OR PlateNoKey LIKE N'%' + UPPER(REPLACE(REPLACE(@Search, N' ', N''), N'-', N'')) + N'%' OR Name LIKE N'%' + @Search + N'%')
    ORDER BY IsActive DESC, PlateNo;
END;
