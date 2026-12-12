CREATE OR ALTER PROCEDURE fa.usp_Asset_SavePropertyVat
    @CompanyId          int,
    @UserId             int,
    @Id                 bigint,
    @PropertyVatClass   tinyint = NULL,
    @PropertyVatOption  bit = 0,
    @RowVersion         binary(8)
AS
BEGIN
    -- Clasificarea imobilului pentru TVA (02.15 M5.3, raspunsul 13, plan 5.1): numai pe fisele grupelor cu contul 211x sau 212x (terenuri si cladiri);
    -- optiunea de taxare numai pentru constructia veche si terenul neconstruibil (65123). Fisa-ciorna si cea anulata nu se modifica aici (65122).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint, @Current binary(8), @Account varchar(20);
    SELECT @Status = a.Status, @Current = a.RowVersion, @Account = g.AssetAccountCode
    FROM fa.Asset AS a WITH (UPDLOCK, HOLDLOCK)
    JOIN fa.AssetGroup AS g ON g.Id = a.AssetGroupId
    WHERE a.Id = @Id AND a.CompanyId = @CompanyId;
    IF @Status IS NULL
        THROW 65015, N'Fișa nu există în firma curentă.', 1;
    IF @Status IN (0, 9)
        THROW 65122, N'Fișa-ciornă se modifică în intrarea ei, iar fișa anulată nu se mai modifică.', 1;
    IF @Current <> @RowVersion
        THROW 65016, N'Fișa a fost modificată între timp de alt utilizator; reîncărcați fișa.', 1;
    IF @PropertyVatClass IS NOT NULL AND @PropertyVatClass NOT IN (1, 2, 3, 4)
        THROW 65123, N'Felul imobilului nu este valid.', 1;
    IF @PropertyVatClass IS NOT NULL AND @Account NOT LIKE '211%' AND @Account NOT LIKE '212%'
        THROW 65123, N'Clasificarea pentru TVA se completează numai pe terenuri și clădiri (grupe cu contul 211 sau 212).', 1;
    IF ISNULL(@PropertyVatOption, 0) = 1 AND ISNULL(@PropertyVatClass, 0) NOT IN (3, 4)
        THROW 65123, N'Opțiunea de taxare se exercită numai pentru construcțiile vechi și terenurile neconstruibile.', 1;

    UPDATE fa.Asset
    SET PropertyVatClass = @PropertyVatClass, PropertyVatOption = ISNULL(@PropertyVatOption, 0), ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE Id = @Id;

    SELECT RowVersion FROM fa.Asset WHERE Id = @Id;
END;
