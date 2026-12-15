CREATE OR ALTER PROCEDURE fa.usp_AssetGroup_Get
    @CompanyId int,
    @Id        int
AS
BEGIN
    -- Fisa grupei (02.15 M1 3.5): grupa, regimurile si profilurile permise pe regim.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT g.Id, g.Code, g.Name, g.Nature, g.DefaultClassificationId, g.AssetAccountCode, g.DepreciationAccountCode, g.DepreciationExpenseAccountCode,
           g.ImpairmentAccountCode, g.RevaluationReserveAccountCode, g.RevaluationAffectsTax, g.NonDeductibleShare, g.FiscalDepreciationCap,
           g.MinCapitalizationAmount, g.AllowBelowThreshold, g.ComponentPolicy, g.TrackSerialNumber, g.RequireResponsible, g.RequireLocation,
           g.LabelFormatId, g.InventoryNumberSeriesId, g.IsActive, g.RowVersion, g.IntangibleKind
    FROM fa.AssetGroup AS g
    WHERE g.Id = @Id AND g.CompanyId = @CompanyId;

    SELECT b.BookCode, b.DepreciationProfileId, b.DefaultLifeMonths, b.StartConvention
    FROM fa.AssetGroupBook AS b
    JOIN fa.AssetGroup AS g ON g.Id = b.AssetGroupId AND g.CompanyId = @CompanyId
    WHERE b.AssetGroupId = @Id;

    SELECT b.BookCode, a.DepreciationProfileId
    FROM fa.AssetGroupAllowedProfile AS a
    JOIN fa.AssetGroupBook AS b ON b.Id = a.AssetGroupBookId
    JOIN fa.AssetGroup AS g ON g.Id = b.AssetGroupId AND g.CompanyId = @CompanyId
    WHERE b.AssetGroupId = @Id;
END;
