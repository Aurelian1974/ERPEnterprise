CREATE OR ALTER PROCEDURE fa.usp_AssetSubsidy_List
    @CompanyId  int,
    @AssetId    bigint
AS
BEGIN
    -- Subventiile fisei (02.15 M7.8, raspunsul 14) si restul de reluat al tuturor surselor ei (fa.tvf_AssetGrant).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT s.Id, s.SubsidyAccount, s.Amount, s.GrantDate, s.DocumentRef, s.Notes
    FROM fa.AssetSubsidy AS s
    WHERE s.CompanyId = @CompanyId AND s.AssetId = @AssetId
    ORDER BY s.GrantDate, s.Id;

    SELECT ISNULL((SELECT Remaining FROM fa.tvf_AssetGrant(@CompanyId) WHERE AssetId = @AssetId), 0) AS Remaining;
END;
