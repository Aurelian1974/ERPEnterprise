CREATE OR ALTER PROCEDURE purch.usp_PurchaseNeed_Validate
    @CompanyId int,
    @Id        bigint,
    @Number    nvarchar(30),
    @UserId    int
AS
BEGIN
    -- Validarea necesarului (02.04 A2 4.3 pasul 2): liniile „Amanata” se elimina (handlerul refacuse deja legaturile NEED fara ele); o linie „Comanda” fara varianta
    -- (53107) sau fara furnizor (53108) opreste validarea; numarul din seria NC.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint = (SELECT [Status] FROM purch.PurchaseNeed WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId);
    IF @Status IS NULL
        THROW 53017, N'Necesarul nu există.', 1;
    IF @Status <> 1
        THROW 53102, N'Doar un necesar în ciornă se validează.', 1;
    IF EXISTS (SELECT 1 FROM purch.PurchaseNeedLine WHERE NeedId = @Id AND [Action] = 1 AND ItemVariantId IS NULL)
        THROW 53107, N'O linie de comandat nu are variantă; codificați-o înainte de validare.', 1;
    IF EXISTS (SELECT 1 FROM purch.PurchaseNeedLine WHERE NeedId = @Id AND [Action] = 1 AND PartnerId IS NULL)
        THROW 53108, N'O linie de comandat nu are furnizor.', 1;

    DELETE FROM purch.PurchaseNeedLine WHERE NeedId = @Id AND [Action] = 3;
    UPDATE purch.PurchaseNeed SET [Status] = 3, Number = @Number, ValidatedAt = SYSUTCDATETIME(), ValidatedBy = @UserId WHERE Id = @Id;
    EXEC core.usp_DocumentStatusLog_Write @CompanyId = @CompanyId, @Module = 'purch', @DocumentType = 'Purchasing.PurchaseNeed', @DocumentId = @Id,
        @FromStatus = 1, @ToStatus = 3, @Reason = NULL, @UserId = @UserId;
    UPDATE m SET [State] = 3 FROM purch.MrpDemand AS m JOIN purch.PurchaseNeedLine AS l ON l.MrpDemandId = m.Id WHERE l.NeedId = @Id;

    SELECT Number, RowVersion FROM purch.PurchaseNeed WHERE Id = @Id;
END;
