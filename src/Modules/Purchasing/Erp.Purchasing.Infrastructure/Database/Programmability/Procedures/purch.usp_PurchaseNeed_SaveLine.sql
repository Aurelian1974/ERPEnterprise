CREATE OR ALTER PROCEDURE purch.usp_PurchaseNeed_SaveLine
    @CompanyId     int,
    @LineId        bigint,
    @ItemVariantId int = NULL,
    @QtyBase       decimal(19,6),
    @PartnerId     int = NULL,
    @UnitPrice     decimal(19,6) = NULL,
    @CurrencyCode  char(3) = NULL,
    @PurchaseUomId int = NULL,
    @UomFactor     decimal(19,6) = 1,
    @Action        tinyint,
    @Notes         nvarchar(500) = NULL
AS
BEGIN
    -- Linia revizuita de achizitor pe ciorna (02.04 A2 4.3 pasul 1): codificarea liniei necodificate, cantitatea, furnizorul si pretul, actiunea; linia devine
    -- „modificata” si se pastreaza la recalculare. Necesarul validat nu se mai modifica (53102).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM purch.PurchaseNeedLine AS l JOIN purch.PurchaseNeed AS n ON n.Id = l.NeedId
                   WHERE l.Id = @LineId AND n.CompanyId = @CompanyId AND n.[Status] = 1)
        THROW 53102, N'Linia nu există sau necesarul nu mai e în ciornă.', 1;

    UPDATE purch.PurchaseNeedLine
    SET ItemVariantId = ISNULL(@ItemVariantId, ItemVariantId), QtyBase = @QtyBase, PartnerId = @PartnerId, UnitPrice = @UnitPrice,
        CurrencyCode = ISNULL(@CurrencyCode, CurrencyCode), PurchaseUomId = ISNULL(@PurchaseUomId, PurchaseUomId), UomFactor = ISNULL(@UomFactor, UomFactor),
        [Action] = @Action, Notes = @Notes, IsModified = 1
    WHERE Id = @LineId;
END;
