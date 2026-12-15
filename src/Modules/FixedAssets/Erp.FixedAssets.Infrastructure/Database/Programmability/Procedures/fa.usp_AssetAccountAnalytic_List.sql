CREATE OR ALTER PROCEDURE fa.usp_AssetAccountAnalytic_List
    @CompanyId  int,
    @Date       date,
    @Assets     fa.AssetIdList READONLY
AS
BEGIN
    -- Analiticul de loc si gestiune al fiselor la o data (02.15 M4 3.1, pasul M4.1b; fa.fn_AssetAccountAnalytic): il pune contarea evenimentelor
    -- Mijloacelor fixe pe componentele cu fisa, la data contarii. Numai fisele cu analitic.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT f.AssetId, f.AccountAnalytic
    FROM fa.fn_AssetAccountAnalytic(@CompanyId, @Date) AS f
    JOIN @Assets AS s ON s.Id = f.AssetId
    WHERE f.AccountAnalytic IS NOT NULL;
END;
