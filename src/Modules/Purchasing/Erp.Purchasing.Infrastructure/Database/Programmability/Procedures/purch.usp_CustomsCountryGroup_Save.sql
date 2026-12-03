CREATE OR ALTER PROCEDURE purch.usp_CustomsCountryGroup_Save
    @Id        int = NULL,
    @Code      nvarchar(20),
    @Name      nvarchar(150),
    @IsActive  bit,
    @Countries nvarchar(max)
AS
BEGIN
    -- Grupul de tari al unui acord de liber schimb (02.04 A6 3.1.1), cu membrii lui rescrisi; cod unic (50018), tari existente (50021).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @M TABLE (CountryCode char(2) PRIMARY KEY);
    INSERT INTO @M SELECT DISTINCT CAST([value] AS char(2)) FROM OPENJSON(@Countries);
    IF EXISTS (SELECT 1 FROM @M AS m WHERE NOT EXISTS (SELECT 1 FROM core.Country WHERE Code = m.CountryCode))
        THROW 50021, N'O țară a grupului nu există.', 1;
    IF EXISTS (SELECT 1 FROM purch.CustomsCountryGroup WHERE CodeKey = UPPER(@Code) AND (@Id IS NULL OR Id <> @Id))
        THROW 50018, N'Codul grupului există deja.', 1;

    BEGIN TRANSACTION;
    IF @Id IS NULL
    BEGIN
        INSERT INTO purch.CustomsCountryGroup (Code, Name, IsActive) VALUES (@Code, @Name, @IsActive);
        SET @Id = SCOPE_IDENTITY();
    END
    ELSE
        UPDATE purch.CustomsCountryGroup SET Code = @Code, Name = @Name, IsActive = @IsActive WHERE Id = @Id;

    DELETE FROM purch.CustomsCountryGroupMember WHERE GroupId = @Id;
    INSERT INTO purch.CustomsCountryGroupMember (GroupId, CountryCode) SELECT @Id, CountryCode FROM @M;
    COMMIT;

    SELECT @Id;
END;
