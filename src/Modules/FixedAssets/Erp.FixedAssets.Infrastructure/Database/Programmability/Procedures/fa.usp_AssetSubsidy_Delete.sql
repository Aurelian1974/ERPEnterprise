CREATE OR ALTER PROCEDURE fa.usp_AssetSubsidy_Delete
    @CompanyId  int,
    @Id         bigint
AS
BEGIN
    -- Stergerea unei subventii trecute gresit (02.15 M7.8, raspunsul 14): numai cat amortizarea lunii ei sau a unei luni ulterioare nu e validata (65871),
    -- adica nicio reluare nu a pornit din ea. Intoarce fisa.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @AssetId bigint, @GrantDate date;
    SELECT @AssetId = AssetId, @GrantDate = GrantDate FROM fa.AssetSubsidy WITH (UPDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @AssetId IS NULL
        THROW 65015, N'Subvenția nu există în firma curentă.', 1;
    IF EXISTS (SELECT 1 FROM fa.DepreciationRun WHERE CompanyId = @CompanyId AND Status = 3 AND PeriodMonth >= DATEFROMPARTS(YEAR(@GrantDate), MONTH(@GrantDate), 1))
        THROW 65871, N'Amortizarea de după subvenție este validată: subvenția a început să se reia și nu se mai șterge.', 1;

    DELETE FROM fa.AssetSubsidy WHERE Id = @Id;
    SELECT @AssetId AS AssetId;
END;
