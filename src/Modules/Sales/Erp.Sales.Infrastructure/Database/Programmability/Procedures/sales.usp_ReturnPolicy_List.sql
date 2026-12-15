CREATE OR ALTER PROCEDURE sales.usp_ReturnPolicy_List
    @CompanyId int,
    @PartnerId int = NULL
AS
BEGIN
    -- Politicile de retur ale firmei cu motivele acceptate (02.03, V6 3.6). Cu @PartnerId: doar politica efectiva a clientului, in ordinea conditiile
    -- clientului, grupa comerciala, politica implicita a firmei.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Effective int = NULL;
    IF @PartnerId IS NOT NULL
        SET @Effective = COALESCE(
            (SELECT p.Id FROM sales.CustomerTerms AS t JOIN sales.ReturnPolicy AS p ON p.Id = t.ReturnPolicyId AND p.IsActive = 1
             WHERE t.CompanyId = @CompanyId AND t.PartnerId = @PartnerId),
            (SELECT p.Id FROM sales.CustomerTerms AS t JOIN sales.CustomerGroup AS g ON g.Id = t.CustomerGroupId
             JOIN sales.ReturnPolicy AS p ON p.Id = g.ReturnPolicyId AND p.IsActive = 1 AND p.CompanyId = @CompanyId
             WHERE t.CompanyId = @CompanyId AND t.PartnerId = @PartnerId),
            (SELECT p.Id FROM sales.ReturnPolicy AS p WHERE p.CompanyId = @CompanyId AND p.IsDefault = 1 AND p.IsActive = 1),
            0);

    SELECT p.Id, p.Code, p.Name, p.MaxDays, p.RequiresApproval, p.ApprovalValidDays, p.RestockingFeePct, p.CreditMode, p.IsDefault, p.IsActive, p.RowVersion
    FROM sales.ReturnPolicy AS p
    WHERE p.CompanyId = @CompanyId AND (@Effective IS NULL OR p.Id = @Effective)
    ORDER BY p.IsDefault DESC, p.CodeKey;

    SELECT r.PolicyId, r.ReasonId
    FROM sales.ReturnPolicyReason AS r JOIN sales.ReturnPolicy AS p ON p.Id = r.PolicyId
    WHERE p.CompanyId = @CompanyId AND (@Effective IS NULL OR p.Id = @Effective);
END;
