CREATE OR ALTER PROCEDURE core.usp_DocumentLine_Close
    @CompanyId          int,
    @UserId             int,
    @SourceModule       varchar(10),
    @SourceDocumentType varchar(40),
    @SourceDocumentId   bigint,
    @SourceLineId       bigint,
    @ConsumptionGroup   varchar(20),
    @SourceQty          decimal(19,6),
    @ClosedQty          decimal(19,6),
    @Reason             nvarchar(500)
AS
BEGIN
    -- Inchiderea manuala a restului unei linii sursa pe un grup de consum (02.01, 3.6.2 si regula 6): cantitatea inchisa nu mai apare
    -- ca disponibila (de exemplu „de primit” pe comanda). Cel mult restul liniei (50045); o linie deja inchisa se redeschide intai.
    -- Cifrele (SP-29): legatura (State) 1 ciorna, 2 activa.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @@TRANCOUNT = 0
        THROW 50028, N'core.usp_DocumentLine_Close se apelează doar în tranzacția documentului (3.6.2).', 1;
    IF @ClosedQty IS NULL OR @ClosedQty <= 0
        THROW 50021, N'Cantitatea închisă trebuie să fie mai mare decât zero.', 1;
    IF NULLIF(LTRIM(RTRIM(@Reason)), N'') IS NULL
        THROW 50021, N'Închiderea liniei cere un motiv.', 1;

    DECLARE @Sources core.SourceDocumentList;
    INSERT INTO @Sources VALUES (@SourceDocumentType, @SourceDocumentId);
    EXEC core.usp_DocumentLink_Lock @Sources = @Sources;

    IF EXISTS (SELECT 1 FROM core.DocumentLineClosure
               WHERE SourceDocumentType = @SourceDocumentType AND SourceLineId = @SourceLineId AND ConsumptionGroup = @ConsumptionGroup
                 AND ReopenedAt IS NULL)
        THROW 50021, N'Linia e deja închisă; redeschideți-o înainte de o nouă închidere.', 1;

    DECLARE @Remaining decimal(19,6) = @SourceQty - ISNULL((
        SELECT SUM(Qty) FROM core.DocumentLink
        WHERE SourceDocumentType = @SourceDocumentType AND SourceDocumentId = @SourceDocumentId AND SourceLineId = @SourceLineId
          AND ConsumptionGroup = @ConsumptionGroup AND State IN (1, 2)), 0);
    IF @ClosedQty > @Remaining
    BEGIN
        DECLARE @Message nvarchar(2048) = core.fn_ThrowMessage(CONCAT(N'Cantitatea închisă (', FORMAT(@ClosedQty, 'G29'), N') depășește restul liniei (',
            FORMAT(@Remaining, 'G29'), N').'));
        THROW 50045, @Message, 1;
    END;

    INSERT INTO core.DocumentLineClosure (CompanyId, SourceModule, SourceDocumentType, SourceDocumentId, SourceLineId, ConsumptionGroup,
        ClosedQty, Reason, ClosedBy)
    VALUES (@CompanyId, @SourceModule, @SourceDocumentType, @SourceDocumentId, @SourceLineId, @ConsumptionGroup, @ClosedQty,
        LTRIM(RTRIM(@Reason)), @UserId);

    SELECT CAST(SCOPE_IDENTITY() AS bigint) AS Id;
END;
