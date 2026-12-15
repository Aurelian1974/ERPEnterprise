CREATE OR ALTER PROCEDURE fa.usp_AssetGroupAccount_List
    @CompanyId int
AS
BEGIN
    -- Conturile grupelor firmei pentru lantul cheilor de contare din Finante (02.15 M1 3.9, IAssetGroupAccountSource); si grupele inactive,
    -- pentru documentele bunurilor ramase pe ele.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT Id, Nature, AssetAccountCode, DepreciationAccountCode, DepreciationExpenseAccountCode, ImpairmentAccountCode, RevaluationReserveAccountCode
    FROM fa.AssetGroup
    WHERE CompanyId = @CompanyId;
END;
