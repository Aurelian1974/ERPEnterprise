CREATE OR ALTER PROCEDURE purch.usp_BuyerAssignment_List
    @CompanyId   int,
    @PartnerId   int = NULL,
    @ItemGroupId int = NULL
AS
BEGIN
    -- Achizitorii responsabili ai firmei (02.04, A1 3.8), cu numele utilizatorilor, furnizorului si grupei; filtrabili pe furnizor sau grupa.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT b.Id, b.UserId, u.DisplayName AS UserName, b.PartnerId, p.Name AS PartnerName, b.ItemGroupId, g.Name AS ItemGroupName,
           b.IsPrimary, b.SubstituteUserId, s.DisplayName AS SubstituteUserName, b.ValidFrom, b.ValidTo, b.RowVersion
    FROM purch.BuyerAssignment AS b
    JOIN core.[User] AS u ON u.Id = b.UserId
    LEFT JOIN core.[User] AS s ON s.Id = b.SubstituteUserId
    LEFT JOIN core.Partner AS p ON p.Id = b.PartnerId
    LEFT JOIN core.ItemGroup AS g ON g.Id = b.ItemGroupId
    WHERE b.CompanyId = @CompanyId
      AND (@PartnerId IS NULL OR b.PartnerId = @PartnerId)
      AND (@ItemGroupId IS NULL OR b.ItemGroupId = @ItemGroupId)
    ORDER BY CASE WHEN b.PartnerId IS NULL THEN 1 ELSE 0 END, COALESCE(p.Name, g.Name), b.IsPrimary DESC, b.Id;
END;
