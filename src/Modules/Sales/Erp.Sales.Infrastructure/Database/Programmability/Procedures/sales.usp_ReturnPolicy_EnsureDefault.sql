CREATE OR ALTER PROCEDURE sales.usp_ReturnPolicy_EnsureDefault
    @CompanyId int,
    @UserId    int
AS
BEGIN
    -- Politica implicita de retur a firmei (02.03, V6 3.6), o singura data: „Standard”, 30 de zile, fara autorizare prealabila, fara taxa, nota pe retur,
    -- toate motivele de retur active in afara de „nevandut”. Firma o schimba din configurare; nu se recreeaza cat timp firma are o politica.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF EXISTS (SELECT 1 FROM sales.ReturnPolicy WITH (UPDLOCK, HOLDLOCK) WHERE CompanyId = @CompanyId)
        RETURN;

    INSERT INTO sales.ReturnPolicy (CompanyId, Code, Name, IsDefault, CreatedBy) VALUES (@CompanyId, N'STANDARD', N'Standard', 1, @UserId);
    DECLARE @Id int = SCOPE_IDENTITY();
    INSERT INTO sales.ReturnPolicyReason (PolicyId, ReasonId)
    SELECT @Id, r.Id FROM sales.ReasonCode AS r WHERE r.Kind = 3 AND r.IsActive = 1 AND r.CodeKey <> N'NEVANDUT';
END;
