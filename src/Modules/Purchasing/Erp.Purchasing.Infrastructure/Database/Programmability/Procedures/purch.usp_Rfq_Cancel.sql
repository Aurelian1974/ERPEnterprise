CREATE OR ALTER PROCEDURE purch.usp_Rfq_Cancel
    @CompanyId int,
    @Id        bigint,
    @Reason    nvarchar(500),
    @UserId    int
AS
BEGIN
    -- Anularea cererii (02.04 A2 3.4): din ciorna sau trimisa; ofertele ei active se anuleaza. Cererea atribuita nu se anuleaza (atribuirea se reface).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    BEGIN TRANSACTION;
    UPDATE purch.Rfq SET [Status] = 9, CancelReason = @Reason, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE Id = @Id AND CompanyId = @CompanyId AND [Status] IN (1, 3);
    IF @@ROWCOUNT = 0
        THROW 53102, N'Cererea nu există sau nu mai poate fi anulată.', 1;
    UPDATE purch.SupplierQuotation SET [Status] = 9, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId WHERE RfqId = @Id AND [Status] IN (1, 3);
    COMMIT;
END;
GO
