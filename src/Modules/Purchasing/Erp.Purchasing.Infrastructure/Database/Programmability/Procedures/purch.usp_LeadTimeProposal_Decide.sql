CREATE OR ALTER PROCEDURE purch.usp_LeadTimeProposal_Decide
    @CompanyId int,
    @Id        bigint,
    @Accept    bit,
    @UserId    int
AS
BEGIN
    -- Acceptarea schimba termenul declarat (02.04 A7 3.2): pe furnizor in conditiile lui (A1 3.3), pe varianta in catalogul furnizorului, pe randurile active
    -- ale aceluiasi nivel ca termenul comparat (al firmei, daca exista, altfel cele de grup). Respingerea nu schimba nimic.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    BEGIN TRANSACTION;
    DECLARE @Partner int, @Variant int, @Days smallint;
    SELECT @Partner = PartnerId, @Variant = ItemVariantId, @Days = ProposedDays FROM purch.LeadTimeProposal WITH (UPDLOCK, HOLDLOCK)
    WHERE Id = @Id AND CompanyId = @CompanyId AND [Status] = 1;
    IF @Partner IS NULL
        THROW 53017, N'Propunerea nu există sau a fost deja decisă.', 1;
    UPDATE purch.LeadTimeProposal SET [Status] = CASE WHEN @Accept = 1 THEN 2 ELSE 3 END, DecidedBy = @UserId, DecidedAt = SYSUTCDATETIME() WHERE Id = @Id;
    IF @Accept = 1 AND @Variant IS NULL
        UPDATE purch.SupplierTerms SET LeadTimeDays = @Days, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId WHERE CompanyId = @CompanyId AND PartnerId = @Partner;
    IF @Accept = 1 AND @Variant IS NOT NULL
    BEGIN
        DECLARE @Key int = (SELECT TOP (1) CompanyKey FROM purch.SupplierItem
                            WHERE PartnerId = @Partner AND ItemVariantId = @Variant AND CompanyKey IN (0, @CompanyId) AND IsActive = 1 AND LeadTimeDays IS NOT NULL
                            ORDER BY CompanyKey DESC);
        UPDATE purch.SupplierItem SET LeadTimeDays = @Days, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        WHERE PartnerId = @Partner AND ItemVariantId = @Variant AND CompanyKey = @Key AND IsActive = 1;
    END;
    COMMIT;

    SELECT @Partner;
END;
GO
