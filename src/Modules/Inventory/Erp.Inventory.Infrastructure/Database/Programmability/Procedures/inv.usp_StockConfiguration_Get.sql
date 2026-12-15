CREATE OR ALTER PROCEDURE inv.usp_StockConfiguration_Get
    @CompanyId int
AS
BEGIN
    -- Regulile din Configurare › Stocuri (02.05, S7 3.8): tipurile de identificatori pe unitate, regulile lor pe model sau grupa (comune bazei),
    -- durata minima de valabilitate ceruta de client (S4) si durata si prioritatea rezervarilor pe client (S5) ale firmei.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT Code, Name, IsActive FROM inv.SerialIdentifierType ORDER BY Code;

    SELECT r.Id, r.ItemId, i.Name AS ItemName, r.ItemGroupId, g.Name AS ItemGroupName, t.Code AS TypeCode, r.SortOrder, r.RequiredAtReceipt, r.RequiredAtIssue,
        r.IsUnique, r.OnDocuments
    FROM inv.ItemSerialIdentifierRule AS r
    JOIN inv.SerialIdentifierType AS t ON t.Id = r.IdentifierTypeId
    LEFT JOIN core.Item AS i ON i.Id = r.ItemId
    LEFT JOIN core.ItemGroup AS g ON g.Id = r.ItemGroupId
    ORDER BY g.Name, i.Name, r.SortOrder, t.Code;

    SELECT r.Id, r.PartnerId, p.Name AS PartnerName, r.ItemId, i.Name AS ItemName, r.ItemGroupId, g.Name AS ItemGroupName, r.MinRemainingDays
    FROM inv.PartnerShelfLifeRule AS r
    JOIN core.Partner AS p ON p.Id = r.PartnerId
    LEFT JOIN core.Item AS i ON i.Id = r.ItemId
    LEFT JOIN core.ItemGroup AS g ON g.Id = r.ItemGroupId
    WHERE r.CompanyId = @CompanyId
    ORDER BY p.Name, i.Name, g.Name;

    SELECT r.Id, r.PartnerId, p.Name AS PartnerName, r.ExpiryDays, r.Priority
    FROM inv.PartnerReservationRule AS r
    JOIN core.Partner AS p ON p.Id = r.PartnerId
    WHERE r.CompanyId = @CompanyId
    ORDER BY p.Name, r.Id;
END;
