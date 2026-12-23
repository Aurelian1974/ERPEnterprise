CREATE OR ALTER PROCEDURE purch.usp_CustomsDeclaration_List
    @CompanyId int,
    @From      date = NULL,
    @To        date = NULL,
    @Status    tinyint = NULL
AS
BEGIN
    -- DVI-urile firmei pentru rapoarte (02.04 A6 10), pe perioada si stare (cel mult 500 de randuri). Ecranul citeste purch.usp_CustomsDeclaration_Register.
    -- Furnizorul e cel efectiv (SP-24): DVI-ul unui furnizor unit in altul apare la cel pastrat.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT TOP (500) d.Id, d.Number, d.Mrn, d.DeclarationDate, p.Id AS PartnerId, p.Name AS PartnerName, d.VatPaymentMode, d.CustomsValueRon, d.DutyRon, d.VatRon, d.[Status]
    FROM purch.ImportCustomsDeclaration AS d
    LEFT JOIN core.v_PartnerEffective AS e ON e.PartnerId = d.PartnerId
    JOIN core.Partner AS p ON p.Id = COALESCE(e.EffectivePartnerId, d.PartnerId)
    WHERE d.CompanyId = @CompanyId AND (@From IS NULL OR d.DeclarationDate >= @From) AND (@To IS NULL OR d.DeclarationDate <= @To)
      AND (@Status IS NULL OR d.[Status] = @Status)
    ORDER BY d.DeclarationDate DESC, d.Id DESC;
END;
