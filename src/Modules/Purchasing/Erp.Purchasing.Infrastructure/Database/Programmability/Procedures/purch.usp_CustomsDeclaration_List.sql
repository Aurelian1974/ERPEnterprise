CREATE OR ALTER PROCEDURE purch.usp_CustomsDeclaration_List
    @CompanyId int,
    @From      date = NULL,
    @To        date = NULL,
    @Status    tinyint = NULL
AS
BEGIN
    -- Registrul DVI (02.04 A6 10), pe perioada si stare (SP-11: cel mult 500 de randuri).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT TOP (500) d.Id, d.Number, d.Mrn, d.DeclarationDate, d.PartnerId, p.Name AS PartnerName, d.VatPaymentMode, d.CustomsValueRon, d.DutyRon, d.VatRon, d.[Status]
    FROM purch.ImportCustomsDeclaration AS d JOIN core.Partner AS p ON p.Id = d.PartnerId
    WHERE d.CompanyId = @CompanyId AND (@From IS NULL OR d.DeclarationDate >= @From) AND (@To IS NULL OR d.DeclarationDate <= @To)
      AND (@Status IS NULL OR d.[Status] = @Status)
    ORDER BY d.DeclarationDate DESC, d.Id DESC;
END;
