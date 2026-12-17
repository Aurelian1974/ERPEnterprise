CREATE OR ALTER PROCEDURE purch.usp_CostSource_Declarations
    @CompanyId int,
    @Search    nvarchar(300) = NULL,
    @Skip      int,
    @Take      int
AS
BEGIN
    -- DVI-urile care se pot alege pe NIR-ul de import (a6-02, 02.04 A6 4.4): validate, fara cele de stornare; cautate dupa numar, MRN sau furnizor, cele mai noi
    -- intai, pe pagini. @Search vine cu caracterele speciale ale lui LIKE marcate literal.
    -- Furnizorul e cel efectiv (SP-24): documentul unui furnizor unit in altul se cauta si se arata la cel pastrat.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Key nvarchar(300) = UPPER(@Search);

    SELECT d.Id, d.Number, d.Mrn, p.Name AS PartnerName, d.DeclarationDate, COUNT(*) OVER () AS Total
    FROM purch.ImportCustomsDeclaration AS d
    LEFT JOIN core.v_PartnerEffective AS e ON e.PartnerId = d.PartnerId
    JOIN core.Partner AS p ON p.Id = COALESCE(e.EffectivePartnerId, d.PartnerId)
    WHERE d.CompanyId = @CompanyId AND d.[Status] = 3 AND d.ReversalOfId IS NULL
      AND (@Search IS NULL OR d.NumberKey LIKE N'%' + @Key + N'%' OR d.Mrn LIKE N'%' + @Key + N'%' OR p.NameSearch LIKE @Search + N'%')
    ORDER BY d.DeclarationDate DESC, d.Id DESC
    OFFSET @Skip ROWS FETCH NEXT @Take ROWS ONLY
    OPTION (RECOMPILE);
END;
