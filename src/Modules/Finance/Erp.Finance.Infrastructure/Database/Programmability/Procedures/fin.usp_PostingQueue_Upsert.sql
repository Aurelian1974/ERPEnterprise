CREATE OR ALTER PROCEDURE fin.usp_PostingQueue_Upsert
    @EventId               uniqueidentifier,
    @EventType             varchar(80),
    @CompanyId             int,
    @SourceDocumentType    varchar(50) = NULL,
    @SourceDocumentId      bigint = NULL,
    @SourceDocumentNumber  nvarchar(50) = NULL,
    @AccountingDate        date,
    @Reason                tinyint,
    @Details               nvarchar(2000) = NULL,
    @Payload               nvarchar(max),
    @MissingRole           varchar(50) = NULL
AS
BEGIN
    -- Pune un eveniment necontat in coada „De contat” (C2 3.7) sau ii actualizeaza motivul la o noua incercare; evenimentul nu se pierde si
    -- nu blocheaza inbox-ul; MissingRole e rolul de cont lipsa, setabil din ecran (macheta c2-04). Un rand ignorat sau rezolvat nu se redeschide. Intoarce IsNew: 1 la primul esec (evenimentul ContareEsuata).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    DECLARE @IsNew bit = 0;

    UPDATE fin.PostingQueue
    SET Reason = @Reason, Details = @Details, MissingRole = @MissingRole, Payload = @Payload, Attempts = Attempts + 1, LastAttemptAt = SYSUTCDATETIME(), ModifiedAt = SYSUTCDATETIME()
    WHERE EventId = @EventId AND Status = 1;

    IF @@ROWCOUNT = 0 AND NOT EXISTS (SELECT 1 FROM fin.PostingQueue WHERE EventId = @EventId)
    BEGIN
        SET @IsNew = 1;
        INSERT INTO fin.PostingQueue (EventId, EventType, CompanyId, SourceDocumentType, SourceDocumentId, SourceDocumentNumber, AccountingDate, Reason, Details,
            Payload, MissingRole)
        VALUES (@EventId, @EventType, @CompanyId, @SourceDocumentType, @SourceDocumentId, @SourceDocumentNumber, @AccountingDate, @Reason, @Details, @Payload, @MissingRole);
    END;

    SELECT @IsNew AS IsNew;
END;
