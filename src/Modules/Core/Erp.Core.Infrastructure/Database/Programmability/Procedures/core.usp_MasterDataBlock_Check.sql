CREATE OR ALTER PROCEDURE core.usp_MasterDataBlock_Check
    @PartnerId int = NULL,
    @ItemId    int = NULL
AS
BEGIN
    -- Verificarea folosita de module pe documente (IMasterDataBlockCheck, 02.01, 6): blocarea partenerului sau a articolului,
    -- activ / inactiv. Limita de credit o tin si o verifica Vanzarile (sales.CustomerTerms).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @PartnerId IS NOT NULL
        SELECT p.Name, p.IsActive, ISNULL(b.BlockedFor, 0) AS BlockedFor, b.Reason
        FROM core.Partner AS p
        LEFT JOIN core.PartnerBlock AS b ON b.PartnerId = p.Id
        WHERE p.Id = @PartnerId;
    ELSE
        SELECT i.Name, i.IsActive, ISNULL(b.BlockedFor, 0) AS BlockedFor, b.Reason
        FROM core.Item AS i
        LEFT JOIN core.ItemBlock AS b ON b.ItemId = i.Id
        WHERE i.Id = @ItemId;
END;
