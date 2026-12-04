CREATE OR ALTER PROCEDURE sales.usp_ETransport_SaveResponse
    @RequestId     uniqueidentifier,
    @Uit           varchar(20) = NULL,
    @UitValidUntil date = NULL,
    @Errors        nvarchar(2000) = NULL
AS
BEGIN
    -- Raspunsul e-Transport (ETransportRaspuns, Integrari 02.14; V4 3.7, 5.2): codul UIT si valabilitatea (Obtinuta) sau erorile (Respinsa), pe declaratia
    -- cererii si pe aviz. Un raspuns repetat sau pentru o cerere necunoscuta nu schimba nimic (idempotent). Intoarce declaratia atinsa.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    BEGIN TRANSACTION;

    DECLARE @Id bigint, @NoteId bigint, @Status tinyint, @CompanyId int;
    SELECT @Id = Id, @NoteId = DeliveryNoteId, @Status = [Status], @CompanyId = CompanyId
    FROM sales.ETransportDeclaration WITH (UPDLOCK, HOLDLOCK) WHERE RequestId = @RequestId;

    IF @Id IS NOT NULL AND @Status = 2
    BEGIN
        DECLARE @New tinyint = CASE WHEN @Uit IS NOT NULL AND @UitValidUntil IS NOT NULL THEN 3 ELSE 4 END;
        UPDATE sales.ETransportDeclaration SET [Status] = @New, Uit = CASE WHEN @New = 3 THEN @Uit END,
            UitValidUntil = CASE WHEN @New = 3 THEN @UitValidUntil END, Errors = CASE WHEN @New = 4 THEN ISNULL(@Errors, N'Respinsă fără motiv.') END,
            RespondedAt = SYSUTCDATETIME()
        WHERE Id = @Id;
        UPDATE sales.SalesDeliveryNote SET ETransportStatus = @New, Uit = CASE WHEN @New = 3 THEN @Uit END,
            UitValidUntil = CASE WHEN @New = 3 THEN @UitValidUntil END
        WHERE Id = @NoteId;
    END;

    COMMIT;
    SELECT Id, CompanyId, DeliveryNoteId, [Status], Uit, UitValidUntil, Errors FROM sales.ETransportDeclaration WHERE Id = @Id;
END;
