CREATE OR ALTER PROCEDURE purch.usp_PurchaseOrder_Send
    @CompanyId int,
    @Id        bigint,
    @ActorId   int
AS
BEGIN
    -- Marcheaza o comanda aprobata ca trimisa furnizorului (02.04, A3 4.3), in tranzactia in care handlerul scrie si emailul in outbox (SP-15).
    -- Fara confirmare ceruta, trimiterea tine loc de confirmare (A3 decizia 3): comanda trece direct in „Confirmata”, livrarile se confirma la datele
    -- cerute, cantitatile si pretul confirmate sunt cele comandate, deci comanda intra in disponibilul proiectat. Cu confirmare ceruta, ramane „Trimisa”
    -- pana la confirmare (A3.2). Comanda cu revizie in asteptarea aprobarii: 53213; comanda neaprobata: 53203; furnizor blocat: 53010; lipseste: 53017.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint, @PartnerId int, @ConfirmationRequired bit, @Pending tinyint;
    SELECT @Status = [Status], @PartnerId = PartnerId, @ConfirmationRequired = ConfirmationRequired, @Pending = PendingRevisionStatus
    FROM purch.PurchaseOrder WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @Status IS NULL
        THROW 53017, N'Comanda nu există.', 1;
    IF @Pending IS NOT NULL
        THROW 53213, N'Comanda are o revizie în așteptarea aprobării; se retrimite doar după aprobare.', 1;
    IF @Status <> 5
        THROW 53203, N'Doar o comandă aprobată se poate trimite furnizorului.', 1;
    IF EXISTS (SELECT 1 FROM purch.SupplierTerms WHERE CompanyId = @CompanyId AND PartnerId = @PartnerId AND IsBlocked = 1)
        THROW 53010, N'Furnizorul este blocat pentru comenzi noi.', 1;

    UPDATE purch.PurchaseOrder
    SET [Status] = 6, SentAt = SYSUTCDATETIME(), SentBy = @ActorId, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @ActorId
    WHERE Id = @Id;
    EXEC core.usp_DocumentStatusLog_Write @CompanyId = @CompanyId, @Module = 'purch', @DocumentType = 'Purchasing.PurchaseOrder', @DocumentId = @Id,
        @FromStatus = 5, @ToStatus = 6, @Reason = NULL, @UserId = @ActorId;

    IF @ConfirmationRequired = 0
    BEGIN
        UPDATE s
        SET ConfirmedDate = s.RequestedDate, ConfirmedQty = s.Qty, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @ActorId
        FROM purch.PurchaseOrderSchedule AS s JOIN purch.PurchaseOrderLine AS l ON l.Id = s.LineId WHERE l.OrderId = @Id;
        UPDATE purch.PurchaseOrderLine SET ConfirmedUnitPrice = UnitPrice, ConfirmationState = 1, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @ActorId WHERE OrderId = @Id;
        UPDATE purch.PurchaseOrder SET [Status] = 3, ConfirmedAt = SYSUTCDATETIME() WHERE Id = @Id;
        EXEC core.usp_DocumentStatusLog_Write @CompanyId = @CompanyId, @Module = 'purch', @DocumentType = 'Purchasing.PurchaseOrder', @DocumentId = @Id,
            @FromStatus = 6, @ToStatus = 3, @Reason = N'Trimiterea ține loc de confirmare', @UserId = @ActorId;
    END;

    SELECT Id, Number, [Status], Revision, PartnerId, CurrencyCode, NetAmount, NetAmountRon, DeliveryWarehouseId, RowVersion FROM purch.PurchaseOrder WHERE Id = @Id;
END;
