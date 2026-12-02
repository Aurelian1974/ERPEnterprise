CREATE OR ALTER PROCEDURE core.usp_DocumentStatusLog_Write
    @CompanyId     int,
    @Module        varchar(10),
    @DocumentType  varchar(40),
    @DocumentId    bigint,
    @FromStatus    tinyint = NULL,
    @ToStatus      tinyint,
    @Reason        nvarchar(500) = NULL,
    @UserId        int,
    @CorrelationId uniqueidentifier = NULL
AS
BEGIN
    -- Istoricul starilor (02.01, 3.6.3, regula 7): un rand la fiecare schimbare de stare, in tranzactia ei; doar adaugare (SP-21).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @FromStatus IS NOT NULL AND @FromStatus = @ToStatus
        THROW 50021, N'Starea nouă e aceeași cu cea veche.', 1;

    INSERT INTO core.DocumentStatusLog (CompanyId, Module, DocumentType, DocumentId, FromStatus, ToStatus, Reason, UserId, CorrelationId)
    VALUES (@CompanyId, @Module, @DocumentType, @DocumentId, @FromStatus, @ToStatus, NULLIF(LTRIM(RTRIM(@Reason)), N''), @UserId, @CorrelationId);
END;
