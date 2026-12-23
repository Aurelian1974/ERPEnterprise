CREATE OR ALTER PROCEDURE purch.usp_CustomsDeclaration_Register
    @CompanyId int,
    @Search    nvarchar(300) = NULL,
    @Skip      int,
    @Take      int
AS
BEGIN
    -- Registrul DVI de pe ecran (02.04 A6 10, a6-01; R141): o pagina, cele mai noi intai, apoi totalul pe cautare (numar, MRN, furnizor), aplicata inaintea
    -- paginarii. @Search vine cu caracterele speciale ale lui LIKE marcate literal. Furnizorul e cel efectiv (SP-24): DVI-ul unui furnizor unit in altul se cauta si
    -- se arata la cel pastrat. Rapoartele citesc purch.usp_CustomsDeclaration_List.
    -- Doua seturi: randurile paginii si totalul, numarat separat, ca o pagina de dincolo de capat (goala) sa-l poarte tot pe cel real.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Key nvarchar(300) = UPPER(@Search);
    -- MRN-ul e varchar (numai litere ASCII si cifre): cheia lui are acelasi tip, ca Mrn sa nu fie convertit la nvarchar (SP-09). Baza e UTF-8, deci un caracter
    -- din afara ASCII trece neschimbat in cheie si nu se potriveste cu niciun MRN; lungimea acopera cele 300 de caractere la cel mult 4 octeti.
    DECLARE @MrnKey varchar(1200) = CONVERT(varchar(1200), @Key);

    SELECT d.Id, d.Number, d.Mrn, d.DeclarationDate, p.Id AS PartnerId, p.Name AS PartnerName, d.VatPaymentMode, d.CustomsValueRon, d.DutyRon, d.VatRon, d.[Status]
    FROM purch.ImportCustomsDeclaration AS d
    LEFT JOIN core.v_PartnerEffective AS e ON e.PartnerId = d.PartnerId
    JOIN core.Partner AS p ON p.Id = COALESCE(e.EffectivePartnerId, d.PartnerId)
    WHERE d.CompanyId = @CompanyId
      AND (@Search IS NULL OR d.NumberKey LIKE N'%' + @Key + N'%' OR d.Mrn LIKE '%' + @MrnKey + '%' OR p.NameSearch LIKE @Search + N'%')
    ORDER BY d.DeclarationDate DESC, d.Id DESC
    OFFSET @Skip ROWS FETCH NEXT @Take ROWS ONLY
    OPTION (RECOMPILE);

    SELECT COUNT(*) AS Total
    FROM purch.ImportCustomsDeclaration AS d
    LEFT JOIN core.v_PartnerEffective AS e ON e.PartnerId = d.PartnerId
    JOIN core.Partner AS p ON p.Id = COALESCE(e.EffectivePartnerId, d.PartnerId)
    WHERE d.CompanyId = @CompanyId
      AND (@Search IS NULL OR d.NumberKey LIKE N'%' + @Key + N'%' OR d.Mrn LIKE '%' + @MrnKey + '%' OR p.NameSearch LIKE @Search + N'%')
    OPTION (RECOMPILE);
END;
