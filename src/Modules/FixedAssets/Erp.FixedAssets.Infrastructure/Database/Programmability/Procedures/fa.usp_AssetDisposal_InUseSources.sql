CREATE OR ALTER PROCEDURE fa.usp_AssetDisposal_InUseSources
    @CompanyId  int,
    @Id         bigint
AS
BEGIN
    -- Pozitiile darii OBF-MF din trecerea in OB (02.15 M5 3.7; pasul M6.4): fiecare fisa principala a iesirii cu articolul ales si persoana, locul si
    -- centrul de cost ale fisei la data iesirii (amplasarea valabila atunci). Apoi tranzactia OBF-MF activa (sau nimic) si darea deja legata.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Date date = (SELECT DocumentDate FROM fa.AssetDisposal WHERE Id = @Id AND CompanyId = @CompanyId);

    SELECT l.Id AS LineId, l.LineNumber, l.AssetId, a.InventoryNumber, a.Name AS AssetName, x.ItemId, p.ResponsibleEmployeeId AS EmployeeId,
           p.LocationId, p.CostCenterId
    FROM fa.AssetDisposalLine AS l
    JOIN fa.AssetDisposal AS d ON d.Id = l.AssetDisposalId AND d.CompanyId = @CompanyId
    JOIN fa.Asset AS a ON a.Id = l.AssetId
    LEFT JOIN fa.AssetDisposalInUseItem AS x ON x.AssetDisposalId = l.AssetDisposalId AND x.AssetId = l.AssetId
    OUTER APPLY (SELECT TOP (1) ap.ResponsibleEmployeeId, ap.LocationId, ap.CostCenterId
                 FROM fa.AssetPlacement AS ap
                 WHERE ap.AssetId = l.AssetId AND ap.ValidFrom <= @Date
                 ORDER BY ap.ValidFrom DESC, ap.Id DESC) AS p
    WHERE l.AssetDisposalId = @Id AND l.ParentLineId IS NULL
    ORDER BY l.LineNumber;

    SELECT TOP (1) t.Id
    FROM core.TransactionType AS t
    WHERE t.DocumentType = 'FixedAssets.InUseIssue' AND t.Behavior = 'InUse.FromAsset' AND t.IsActive = 1
      AND (t.CompanyId IS NULL OR t.CompanyId = @CompanyId)
    ORDER BY CASE WHEN t.CompanyId IS NULL THEN 1 ELSE 0 END, t.Id;

    SELECT InUseIssueId FROM fa.AssetDisposal WHERE Id = @Id AND CompanyId = @CompanyId;
END;
