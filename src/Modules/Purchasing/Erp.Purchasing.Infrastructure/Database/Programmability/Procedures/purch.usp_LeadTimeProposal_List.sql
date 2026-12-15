CREATE OR ALTER PROCEDURE purch.usp_LeadTimeProposal_List
    @CompanyId int,
    @Status    tinyint = 1
AS
BEGIN
    -- Propunerile de termen de livrare (02.04 A7 3.2, tabloul de bord), pe furnizor sau pe varianta (VariantLabel).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT x.Id, x.PartnerId, p.Name AS PartnerName, x.ItemVariantId, x.DeclaredDays, x.ActualDays, x.ProposedDays, x.[Status], x.CreatedAt,
           v.Code + N' · ' + v.Name AS VariantLabel
    FROM purch.LeadTimeProposal AS x JOIN core.Partner AS p ON p.Id = x.PartnerId
    LEFT JOIN core.ItemVariant AS v ON v.Id = x.ItemVariantId
    WHERE x.CompanyId = @CompanyId AND (@Status IS NULL OR x.[Status] = @Status)
    ORDER BY x.CreatedAt DESC;
END;
GO
