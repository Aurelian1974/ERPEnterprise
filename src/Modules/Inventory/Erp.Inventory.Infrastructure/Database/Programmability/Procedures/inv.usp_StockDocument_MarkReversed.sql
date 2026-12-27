CREATE OR ALTER PROCEDURE inv.usp_StockDocument_MarkReversed
    @CompanyId  int,
    @Id         int,
    @ReversalId int,
    @Number     nvarchar(40),
    @UserId     int
AS
BEGIN
    -- Sfarsitul stornarii (02.05, S2 4.6): stornarea validata, cu costul miscarilor ei, iar originalul Stornat. Expeditia notei de predare se inchide,
    -- iar nota de primire inceputa si nevalidata (cel mult una) se anuleaza: nu mai are ce primi (R240).
    -- Intoarce doua seturi: documentul de stornare (inv.usp_StockDocument_MarkValidated), apoi Id-ul notei anulate, daca exista, pentru audit.
    -- StockDocument.Status: 1 ciorna, 3 stornat, 4 anulat. TransitShipment.Status: 5 inchis.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    EXEC inv.usp_StockDocument_MarkValidated @CompanyId = @CompanyId, @Id = @ReversalId, @Number = @Number, @UserId = @UserId;

    UPDATE inv.StockDocument
    SET Status = 3, ReversedByDocumentId = @ReversalId, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE Id = @Id AND CompanyId = @CompanyId;

    UPDATE inv.TransitShipment SET Status = 5, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId WHERE NpDocumentId = @Id;

    -- Ciorna se cauta fara blocare, apoi se scrie dupa Id: cautarea din UPDATE ar bloca si ciornele altor expeditii, dupa ce stornarea a blocat
    -- soldul, adica invers decat validarea lor (SP-16). Expeditia e blocata din inv.usp_StockDocument_CreateReversal, deci nu i se incepe alta nota.
    DECLARE @ReceiptId int;
    SELECT @ReceiptId = nr.Id
    FROM inv.StockDocument AS nr
    JOIN inv.TransitShipment AS s ON s.Id = nr.TransitShipmentId
    WHERE s.NpDocumentId = @Id AND nr.CompanyId = @CompanyId AND nr.Status = 1 AND nr.DocumentType = 'NR';

    UPDATE inv.StockDocument SET Status = 4, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId WHERE Id = @ReceiptId AND Status = 1;

    SELECT @ReceiptId AS Id WHERE @@ROWCOUNT = 1;
END;
