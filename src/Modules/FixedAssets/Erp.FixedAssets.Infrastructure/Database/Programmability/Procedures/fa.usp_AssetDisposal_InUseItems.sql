CREATE OR ALTER PROCEDURE fa.usp_AssetDisposal_InUseItems
    @CompanyId  int,
    @Id         bigint
AS
BEGIN
    -- Articolele obiectelor de inventar alese pe trecerea in OB (02.15 M5 3.7; pasul M6.4) si darea OBF-MF legata (numarul ei).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT x.AssetId, x.ItemId, i.Code AS ItemCode, i.Name AS ItemName
    FROM fa.AssetDisposalInUseItem AS x
    JOIN fa.AssetDisposal AS d ON d.Id = x.AssetDisposalId AND d.CompanyId = @CompanyId
    JOIN core.Item AS i ON i.Id = x.ItemId
    WHERE x.AssetDisposalId = @Id
    ORDER BY x.AssetId;

    SELECT d.InUseIssueId, u.Number AS InUseIssueNumber
    FROM fa.AssetDisposal AS d
    LEFT JOIN fa.InUseIssue AS u ON u.Id = d.InUseIssueId
    WHERE d.Id = @Id AND d.CompanyId = @CompanyId;
END;
