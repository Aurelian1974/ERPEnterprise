CREATE OR ALTER PROCEDURE fa.usp_InventoryNumber_Reserve
    @CompanyId        int,
    @UserId           int,
    @InventoryNumber  nvarchar(30),
    @ExcludeAssetId   bigint = NULL
AS
BEGIN
    -- Un numar de inventar existent al clientului (preluarea initiala MFI-INI, 02.15 M1 3.8): unic in firma pe tot istoricul (65104), iar daca are
    -- forma unei serii a firmei (prefixul, apoi doar cifre) seria continua dupa el: MF 009999 face ca urmatorul numar alocat sa fie MF 010000 (M1-A10).
    -- In tranzactia documentului care pastreaza numarul; seria se blocheaza prin UPDATE.
    -- Cifrele (SP-29): seria (InventoryNumberSeries.Kind) 1 mijloace fixe.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @@TRANCOUNT = 0
        THROW 65114, N'Numărul de inventar se rezervă doar în tranzacția documentului.', 1;

    DECLARE @Number nvarchar(30) = LTRIM(RTRIM(@InventoryNumber));
    IF @Number IS NULL OR @Number = N''
        THROW 65104, N'Numărul de inventar lipsește.', 1;

    IF EXISTS (SELECT 1 FROM fa.Asset WITH (UPDLOCK, HOLDLOCK)
               WHERE CompanyId = @CompanyId AND InventoryNumberKey = UPPER(@Number) AND (@ExcludeAssetId IS NULL OR Id <> @ExcludeAssetId))
    BEGIN
        DECLARE @Duplicate nvarchar(2048) = core.fn_ThrowMessage(CONCAT(N'Numărul de inventar ', @Number, N' există deja în firmă.'));
        THROW 65104, @Duplicate, 1;
    END;

    -- Partea numerica dupa prefixul seriei (cu sau fara spatiu); cel mai lung prefix potrivit castiga.
    DECLARE @SeriesId int, @Value bigint;
    SELECT TOP (1) @SeriesId = s.Id,
           @Value = TRY_CAST(LTRIM(SUBSTRING(@Number, LEN(s.Prefix) + 1, 30)) AS bigint)
    FROM fa.InventoryNumberSeries AS s
    WHERE s.CompanyId = @CompanyId AND s.Kind = 1
      AND UPPER(LEFT(@Number, LEN(s.Prefix))) = s.PrefixKey
      AND LEN(LTRIM(SUBSTRING(@Number, LEN(s.Prefix) + 1, 30))) BETWEEN 1 AND 18
      AND LTRIM(SUBSTRING(@Number, LEN(s.Prefix) + 1, 30)) NOT LIKE N'%[^0-9]%'
    ORDER BY LEN(s.Prefix) DESC, s.Id;

    IF @SeriesId IS NOT NULL AND @Value IS NOT NULL
        UPDATE fa.InventoryNumberSeries
        SET NextNumber = @Value + 1, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        WHERE Id = @SeriesId AND NextNumber <= @Value;
END;
