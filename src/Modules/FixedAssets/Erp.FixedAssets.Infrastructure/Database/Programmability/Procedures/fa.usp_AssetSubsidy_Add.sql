CREATE OR ALTER PROCEDURE fa.usp_AssetSubsidy_Add
    @CompanyId       int,
    @UserId          int,
    @AssetId         bigint,
    @SubsidyAccount  varchar(4),
    @Amount          decimal(19,2),
    @GrantDate       date,
    @DocumentRef     nvarchar(100),
    @Notes           nvarchar(400) = NULL
AS
BEGIN
    -- Subventia pe fisa (02.15 M7.8, raspunsul 14), in tranzactia aplicatiei (SP-03): fisa firmei in functiune, in conservare sau in curs de PIF (65870),
    -- cel mult valoarea neta BOOK ramasa fara soldurile de reluat existente (65870). Luna datei trebuie sa nu aiba amortizarea validata (65871):
    -- reluarea porneste cu prima AML de dupa data. Intoarce Id.
    -- Cifrele (SP-29): fisa (Asset.Status) 1 asteapta punerea in functiune, 2 in functiune, 3 conservata; amortizarea lunii (DepreciationRun.Status) 3 validata.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint = (SELECT Status FROM fa.Asset WITH (UPDLOCK) WHERE Id = @AssetId AND CompanyId = @CompanyId);
    IF @Status IS NULL
        THROW 65015, N'Fișa nu există în firma curentă.', 1;
    IF @Status NOT IN (1, 2, 3)
        THROW 65870, N'Subvenția se trece pe o fișă în curs de punere în funcțiune, în funcțiune sau în conservare.', 1;
    IF @SubsidyAccount NOT IN ('4751', '4752', '4758') OR @Amount <= 0 OR NULLIF(LTRIM(@DocumentRef), N'') IS NULL
        THROW 65870, N'Subvenția are contul (4751, 4752 sau 4758), suma pozitivă și documentul de acordare.', 1;
    IF EXISTS (SELECT 1 FROM fa.DepreciationRun WHERE CompanyId = @CompanyId AND Status = 3 AND PeriodMonth >= DATEFROMPARTS(YEAR(@GrantDate), MONTH(@GrantDate), 1))
        THROW 65871, N'Amortizarea lunii subvenției sau a unei luni ulterioare este deja validată; alegeți o dată după ultima lună validată.', 1;

    DECLARE @Net decimal(19,2) = ISNULL((SELECT GrossValue - AccumulatedDepreciation - Impairment FROM fa.vw_AssetBookBalance WITH (NOEXPAND)
                                         WHERE AssetId = @AssetId AND BookCode = 'BOOK'), 0);
    DECLARE @Remaining decimal(19,2) = ISNULL((SELECT Remaining FROM fa.tvf_AssetGrant(@CompanyId) WHERE AssetId = @AssetId), 0);
    IF @Amount > @Net - @Remaining
    BEGIN
        DECLARE @Message nvarchar(2048) = core.fn_ThrowMessage(CONCAT(N'Subvenția depășește valoarea netă a fișei neacoperită de alte surse de reluat: cel mult ',
            FORMAT(CASE WHEN @Net - @Remaining > 0 THEN @Net - @Remaining ELSE 0 END, 'N2', 'ro-RO'), N' lei.'));
        THROW 65870, @Message, 1;
    END;

    INSERT INTO fa.AssetSubsidy (CompanyId, AssetId, SubsidyAccount, Amount, GrantDate, DocumentRef, Notes, CreatedBy)
    VALUES (@CompanyId, @AssetId, @SubsidyAccount, @Amount, @GrantDate, LTRIM(RTRIM(@DocumentRef)), @Notes, @UserId);
    SELECT CAST(SCOPE_IDENTITY() AS bigint) AS Id;
END;
