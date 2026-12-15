CREATE OR ALTER PROCEDURE purch.usp_ViesCheck_Save
    @CompanyId          int,
    @PartnerId          int,
    @CountryCode        char(2),
    @VatNumber          varchar(20),
    @RequestDate        date,
    @IsValid            bit = NULL,
    @TraderName         nvarchar(250) = NULL,
    @TraderAddress      nvarchar(500) = NULL,
    @ConsultationNumber varchar(50) = NULL,
    @ErrorMessage       nvarchar(500) = NULL,
    @UserId             int
AS
BEGIN
    -- Verificarea VIES salvata cu data si raspunsul (02.04 A6 4.1, A6-A6): dovada pentru taxarea inversa.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    INSERT INTO purch.ViesCheck (CompanyId, PartnerId, CountryCode, VatNumber, RequestDate, IsValid, TraderName, TraderAddress, ConsultationNumber, ErrorMessage,
        CheckedBy)
    VALUES (@CompanyId, @PartnerId, @CountryCode, @VatNumber, @RequestDate, @IsValid, LEFT(@TraderName, 250), LEFT(@TraderAddress, 500), @ConsultationNumber,
        LEFT(@ErrorMessage, 500), @UserId);

    SELECT CAST(SCOPE_IDENTITY() AS bigint);
END;
