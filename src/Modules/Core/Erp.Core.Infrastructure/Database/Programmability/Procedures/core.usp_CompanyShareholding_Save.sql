CREATE OR ALTER PROCEDURE core.usp_CompanyShareholding_Save
    @Id                        int = NULL,
    @HeldCompanyId             int,
    @HolderCompanyId           int = NULL,
    @ExternalHolderName        nvarchar(200) = NULL,
    @ExternalHolderCountryCode char(2) = NULL,
    @ExternalHolderFiscalCode  nvarchar(30) = NULL,
    @CapitalPercent            decimal(5,2),
    @RowVersion                binary(8) = NULL,
    @UserId                    int
AS
BEGIN
    -- Participatia la capitalul unei firme (02.01, 3.1.1): detinatorul e o firma din instalare sau o societate din afara grupului;
    -- o singura participatie pe pereche; suma pe firma detinuta cel mult 100%. Peste 50% inseamna control (filiala), deci o firma
    -- are cel mult o firma-mama; lantul de control nu poate forma un ciclu (A filiala a lui B, B filiala a lui A).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM core.Company WHERE Id = @HeldCompanyId)
       OR (@HolderCompanyId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM core.Company WHERE Id = @HolderCompanyId))
       OR (@HolderCompanyId IS NULL AND NOT EXISTS (SELECT 1 FROM core.Country WHERE Code = @ExternalHolderCountryCode AND IsActive = 1))
        THROW 50021, N'Firma sau țara deținătorului nu există.', 1;

    IF EXISTS (SELECT 1 FROM core.CompanyShareholding WITH (UPDLOCK, HOLDLOCK)
               WHERE HeldCompanyId = @HeldCompanyId AND (@Id IS NULL OR Id <> @Id)
                 AND ((@HolderCompanyId IS NOT NULL AND HolderCompanyId = @HolderCompanyId)
                      OR (@HolderCompanyId IS NULL AND HolderCompanyId IS NULL
                          AND ExternalHolderKey = @ExternalHolderName COLLATE Latin1_General_100_CI_AI_SC_UTF8)))
        THROW 50058, N'Deținătorul are deja o participație la această firmă; modificați-o pe cea existentă.', 1;

    IF @CapitalPercent + ISNULL((SELECT SUM(CapitalPercent) FROM core.CompanyShareholding WITH (UPDLOCK, HOLDLOCK)
                                 WHERE HeldCompanyId = @HeldCompanyId AND (@Id IS NULL OR Id <> @Id)), 0) > 100
        THROW 50056, N'Participațiile la capitalul firmei depășesc împreună 100%%.', 1;

    -- Ciclu de control: urcand de la detinator pe firmele-mama (detinere peste 50%) nu trebuie sa ajungem la firma detinuta.
    IF @HolderCompanyId IS NOT NULL AND @CapitalPercent > 50
    BEGIN
        DECLARE @Cycle bit = 0;
        WITH Parents AS (
            SELECT s.HolderCompanyId AS CompanyId, 1 AS Depth
            FROM core.CompanyShareholding AS s
            WHERE s.HeldCompanyId = @HolderCompanyId AND s.HolderCompanyId IS NOT NULL AND s.CapitalPercent > 50 AND (@Id IS NULL OR s.Id <> @Id)
            UNION ALL
            SELECT s.HolderCompanyId, p.Depth + 1
            FROM core.CompanyShareholding AS s
            JOIN Parents AS p ON s.HeldCompanyId = p.CompanyId
            WHERE s.HolderCompanyId IS NOT NULL AND s.CapitalPercent > 50 AND (@Id IS NULL OR s.Id <> @Id) AND p.Depth < 100
        )
        SELECT @Cycle = 1 FROM Parents WHERE CompanyId = @HeldCompanyId;

        IF @Cycle = 1
            THROW 50057, N'Firma deținătoare este controlată, direct sau indirect, de firma deținută; controlul nu poate fi circular.', 1;
    END;

    IF @Id IS NULL
    BEGIN
        INSERT INTO core.CompanyShareholding (HeldCompanyId, HolderCompanyId, ExternalHolderName, ExternalHolderCountryCode, ExternalHolderFiscalCode,
                                              CapitalPercent, CreatedBy)
        VALUES (@HeldCompanyId, @HolderCompanyId, @ExternalHolderName, @ExternalHolderCountryCode, @ExternalHolderFiscalCode, @CapitalPercent, @UserId);
        SET @Id = SCOPE_IDENTITY();
    END
    ELSE
    BEGIN
        UPDATE core.CompanyShareholding
        SET HolderCompanyId = @HolderCompanyId, ExternalHolderName = @ExternalHolderName, ExternalHolderCountryCode = @ExternalHolderCountryCode,
            ExternalHolderFiscalCode = @ExternalHolderFiscalCode, CapitalPercent = @CapitalPercent, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        WHERE Id = @Id AND HeldCompanyId = @HeldCompanyId AND RowVersion = @RowVersion;

        IF @@ROWCOUNT = 0
        BEGIN
            IF NOT EXISTS (SELECT 1 FROM core.CompanyShareholding WHERE Id = @Id AND HeldCompanyId = @HeldCompanyId)
                THROW 50027, N'Participația nu există la această firmă.', 1;
            THROW 50006, N'Participația a fost modificată de alt utilizator; reîncărcați datele.', 1;
        END;
    END;

    SELECT Id, RowVersion FROM core.CompanyShareholding WHERE Id = @Id;
END;
