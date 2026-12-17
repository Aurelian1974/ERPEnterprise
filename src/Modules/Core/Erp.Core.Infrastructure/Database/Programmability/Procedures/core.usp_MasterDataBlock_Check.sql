CREATE OR ALTER PROCEDURE core.usp_MasterDataBlock_Check
    @ItemId int
AS
BEGIN
    -- Verificarea articolului folosita de module pe documente (IMasterDataBlockCheck, 02.01, 6): blocarea si activ / inactiv. Partenerii blocati:
    -- core.usp_PartnerBlock_ListBlocked.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT i.Name, i.IsActive, ISNULL(b.BlockedFor, 0) AS BlockedFor, b.Reason
    FROM core.Item AS i
    LEFT JOIN core.ItemBlock AS b ON b.ItemId = i.Id
    WHERE i.Id = @ItemId;
END;
