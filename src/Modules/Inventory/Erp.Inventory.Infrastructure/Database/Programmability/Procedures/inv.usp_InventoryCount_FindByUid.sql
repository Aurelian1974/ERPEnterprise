CREATE OR ALTER PROCEDURE inv.usp_InventoryCount_FindByUid
    @CompanyId int,
    @Uid       uniqueidentifier
AS
BEGIN
    -- Inventarul dupa identificatorul lui public (02.05, S6 6), folosit de terminale si WMS.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT Id FROM inv.InventoryCount WHERE Uid = @Uid AND CompanyId = @CompanyId;
END;
