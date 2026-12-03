CREATE OR ALTER PROCEDURE purch.usp_CustomsDutyRate_Save
    @Id                int = NULL,
    @CnCode            varchar(10),
    @CountryCode       char(2) = NULL,
    @CountryGroupId    int = NULL,
    @PreferenceCode    varchar(3),
    @MeasureType       tinyint,
    @RatePct           decimal(9,4),
    @ProofOfOriginType nvarchar(20) = NULL,
    @ValidFrom         date,
    @ValidTo           date = NULL,
    @Source            tinyint,
    @UserId            int
AS
BEGIN
    -- O rata vamala (02.04 A6 3.1.1): introdusa, importata sau salvata din DVI (Source 3); o rata identica in vigoare nu se dubleaza.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF (@CountryCode IS NOT NULL AND NOT EXISTS (SELECT 1 FROM core.Country WHERE Code = @CountryCode))
       OR (@CountryGroupId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM purch.CustomsCountryGroup WHERE Id = @CountryGroupId))
        THROW 50021, N'Țara sau grupul de țări nu există.', 1;

    IF @Id IS NULL
    BEGIN
        SELECT @Id = Id FROM purch.CustomsDutyRate
        WHERE CnCode = @CnCode AND ISNULL(CountryCode, '') = ISNULL(@CountryCode, '') AND ISNULL(CountryGroupId, 0) = ISNULL(@CountryGroupId, 0)
          AND PreferenceCode = @PreferenceCode AND MeasureType = @MeasureType AND ValidFrom = @ValidFrom;
    END;

    IF @Id IS NULL
    BEGIN
        INSERT INTO purch.CustomsDutyRate (CnCode, CountryCode, CountryGroupId, PreferenceCode, MeasureType, RatePct, ProofOfOriginType, ValidFrom, ValidTo, Source, CreatedBy)
        VALUES (@CnCode, @CountryCode, @CountryGroupId, @PreferenceCode, @MeasureType, @RatePct, @ProofOfOriginType, @ValidFrom, @ValidTo, @Source, @UserId);
        SET @Id = SCOPE_IDENTITY();
    END
    ELSE
        UPDATE purch.CustomsDutyRate
        SET CnCode = @CnCode, CountryCode = @CountryCode, CountryGroupId = @CountryGroupId, PreferenceCode = @PreferenceCode, MeasureType = @MeasureType,
            RatePct = @RatePct, ProofOfOriginType = @ProofOfOriginType, ValidFrom = @ValidFrom, ValidTo = @ValidTo
        WHERE Id = @Id;

    SELECT @Id;
END;
