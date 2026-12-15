CREATE OR ALTER PROCEDURE fa.usp_GroupTransfer_Intake
    @CompanyId        int,
    @AssetDisposalId  bigint
AS
BEGIN
    -- Ciorna MFI-GRP creata de transferul in grup IMF-GRP al firmei (02.15 M5 3.6; pasul M5.4), din orice firma primitoare: liniile ei au ca sursa
    -- iesirea. Pentru stornarea facturii: ciorna se anuleaza, intrarea validata o storneaza intai primitorul. Nimic daca nu exista.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT TOP (1) i.Id, i.CompanyId, i.[Status], i.Number, i.RowVersion
    FROM fa.AssetIntake AS i
    WHERE EXISTS (SELECT 1 FROM fa.AssetDisposal AS d WHERE d.Id = @AssetDisposalId AND d.CompanyId = @CompanyId)
      AND EXISTS (SELECT 1 FROM fa.AssetIntakeLine AS l
                  JOIN fa.AssetDisposalLine AS dl ON dl.Id = l.SourceLineId AND dl.AssetDisposalId = @AssetDisposalId
                  WHERE l.AssetIntakeId = i.Id AND l.SourceDocumentType = 'FixedAssets.AssetDisposal')
      AND i.[Status] <> 4
    ORDER BY i.Id DESC;
END;
