CREATE OR ALTER PROCEDURE purch.usp_SupplierQuotation_Extend
    @CompanyId  int,
    @Id         bigint,
    @ValidUntil date,
    @UserId     int
AS
BEGIN
    -- Prelungirea valabilitatii confirmata de furnizor (02.04 A2 3.5): doar oferta inregistrata, acceptata sau respinsa; data nu e inaintea ofertei.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    UPDATE purch.SupplierQuotation SET ValidUntil = @ValidUntil, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE Id = @Id AND CompanyId = @CompanyId AND [Status] IN (1, 3, 5, 6) AND QuoteDate <= @ValidUntil;
    IF @@ROWCOUNT = 0
        THROW 53102, N'Oferta nu există, nu mai e activă sau noua dată e înaintea ofertei.', 1;
END;
GO
