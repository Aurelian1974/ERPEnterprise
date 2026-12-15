CREATE OR ALTER PROCEDURE purch.usp_Rfq_SetSupplierStatus
    @CompanyId int,
    @Id        bigint,
    @PartnerId int,
    @Status    tinyint,
    @Reason    nvarchar(500) = NULL
AS
BEGIN
    -- Refuzul furnizorului (02.04 A2 4.4 pasul 3): doar pentru un furnizor invitat la o cerere trimisa, care nu are oferta inregistrata (53111 daca nu e invitat).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM purch.Rfq WHERE Id = @Id AND CompanyId = @CompanyId AND [Status] = 3)
        THROW 53102, N'Refuzul se înregistrează pe o cerere trimisă și neatribuită.', 1;
    UPDATE purch.RfqSupplier SET [Status] = @Status, DeclineReason = @Reason, RespondedAt = SYSUTCDATETIME()
    WHERE RfqId = @Id AND PartnerId = @PartnerId AND [Status] IN (1, 2, 5);
    IF @@ROWCOUNT = 0
        THROW 53111, N'Furnizorul nu e invitat la cerere sau a trimis deja o ofertă.', 1;
END;
GO
