CREATE OR ALTER PROCEDURE purch.usp_ViesCheck_List
    @CompanyId int,
    @PartnerId int    = NULL,
    @Id        bigint = NULL
AS
BEGIN
    -- Verificarile VIES ale firmei (raportul „Verificari VIES”, 02.04 A6 10): ultimele intai.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT TOP (500) Id, PartnerId, CountryCode, VatNumber, RequestDate, IsValid, TraderName, TraderAddress, ConsultationNumber, ErrorMessage, CheckedAt
    FROM purch.ViesCheck
    WHERE CompanyId = @CompanyId AND (@PartnerId IS NULL OR PartnerId = @PartnerId) AND (@Id IS NULL OR Id = @Id)
    ORDER BY CheckedAt DESC, Id DESC;
END;
