CREATE OR ALTER PROCEDURE purch.usp_CustomsDeclaration_List
    @CompanyId int,
    @From      date = NULL,
    @To        date = NULL,
    @Status    tinyint = NULL,
    @AfterDate date = NULL,
    @AfterId   bigint = NULL,
    @Take      int = 1000
AS
BEGIN
    -- DVI-urile firmei pentru rapoarte (02.04 A6 10), pe perioada si stare, cele mai noi intai. Ecranul citeste purch.usp_CustomsDeclaration_Register.
    -- Furnizorul e cel efectiv (SP-24): DVI-ul unui furnizor unit in altul apare la cel pastrat.
    -- Pe pagini (SP-10): @Take randuri de dupa ultimul rand citit (@AfterDate, @AfterId; NULL = prima pagina).
    -- Marginea simpla pe data si RECOMPILE (SP-11) pornesc cautarea din index de la ultimul rand citit.
    -- Starea DVI-ului (ImportCustomsDeclaration.Status): 1 ciorna, 3 validat, 4 stornat, 9 anulat.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT TOP (@Take) d.Id, d.Number, d.Mrn, d.DeclarationDate, p.Id AS PartnerId, p.Name AS PartnerName, d.VatPaymentMode, d.CustomsValueRon, d.DutyRon, d.VatRon, d.[Status]
    FROM purch.ImportCustomsDeclaration AS d
    LEFT JOIN core.v_PartnerEffective AS e ON e.PartnerId = d.PartnerId
    JOIN core.Partner AS p ON p.Id = COALESCE(e.EffectivePartnerId, d.PartnerId)
    WHERE d.CompanyId = @CompanyId AND (@From IS NULL OR d.DeclarationDate >= @From) AND (@To IS NULL OR d.DeclarationDate <= @To)
      AND (@Status IS NULL OR d.[Status] = @Status)
      AND (@AfterDate IS NULL OR d.DeclarationDate <= @AfterDate) AND (@AfterId IS NULL OR d.DeclarationDate < @AfterDate OR d.Id < @AfterId)
    ORDER BY d.DeclarationDate DESC, d.Id DESC
    OPTION (RECOMPILE);
END;
