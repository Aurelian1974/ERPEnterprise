CREATE OR ALTER PROCEDURE purch.usp_LeadTimeProposal_Decide
    @CompanyId int,
    @Id        bigint,
    @Accept    bit,
    @UserId    int
AS
BEGIN
    -- Acceptarea schimba termenul de livrare din conditiile furnizorului (A1 3.3); respingerea nu schimba nimic (02.04 A7 3.2).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    BEGIN TRANSACTION;
    DECLARE @Partner int, @Days smallint;
    SELECT @Partner = PartnerId, @Days = ProposedDays FROM purch.LeadTimeProposal WITH (UPDLOCK, HOLDLOCK)
    WHERE Id = @Id AND CompanyId = @CompanyId AND [Status] = 1;
    IF @Partner IS NULL
        THROW 53017, N'Propunerea nu există sau a fost deja decisă.', 1;
    UPDATE purch.LeadTimeProposal SET [Status] = CASE WHEN @Accept = 1 THEN 2 ELSE 3 END, DecidedBy = @UserId, DecidedAt = SYSUTCDATETIME() WHERE Id = @Id;
    IF @Accept = 1
        UPDATE purch.SupplierTerms SET LeadTimeDays = @Days, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId WHERE CompanyId = @CompanyId AND PartnerId = @Partner;
    COMMIT;

    SELECT @Partner;
END;
GO
