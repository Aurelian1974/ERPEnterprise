CREATE OR ALTER PROCEDURE intg.usp_AnafRequest_Enqueue
    @RequestId          uniqueidentifier,
    @CompanyId          int,
    @Kind               tinyint,
    @SourceModule       varchar(30),
    @SourceDocumentType varchar(60),
    @SourceDocumentId   bigint,
    @SourceAttempt      smallint,
    @Endpoint           varchar(200),
    @BuyerCif           varchar(20) = NULL,
    @UserId             int,
    @Uit                varchar(16) = NULL,
    @UitValidUntil      date = NULL
AS
BEGIN
    -- O cerere noua catre ANAF (02.14, 3.3), in tranzactia modulului sursa: „In coada”, scadenta imediat. O cerere mai veche a aceluiasi document care sigur
    -- nu a ajuns la ANAF (in coada sau eroare de transmitere fara incarcare intrerupta) e inlocuita (Abandonata); una incarcata sau cu rezultatul
    -- incarcarii necunoscut blocheaza noua cerere (55101), ca documentul sa nu ajunga de doua ori in SPV. Regula priveste cererile de acelasi tip: corectia,
    -- stergerea sau confirmarea unei declaratii e-Transport nu inlocuiesc notificarea ei (I6). 55108 date invalide. Intoarce Id-ul.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @Kind NOT BETWEEN 1 AND 7 OR @SourceAttempt < 1 OR LEN(@Endpoint) = 0
        THROW 55108, N'Cererea către ANAF este invalidă.', 1;

    IF EXISTS (SELECT 1 FROM intg.AnafRequest AS r WITH (UPDLOCK, HOLDLOCK)
               WHERE r.SourceModule = @SourceModule AND r.SourceDocumentType = @SourceDocumentType AND r.SourceDocumentId = @SourceDocumentId
                 AND r.CompanyId = @CompanyId AND r.Kind = @Kind AND (r.Status = 2 OR (r.Status IN (1, 5) AND r.UploadOutcomeUnknown = 1)))
        THROW 55101, N'Documentul are deja o trimitere ANAF în curs; așteptați răspunsul înainte de retrimitere.', 1;

    UPDATE intg.AnafRequest
    SET Status = 6, LastError = CONCAT(N'Înlocuită de încercarea ', @SourceAttempt, N'.'), NextAttemptAt = NULL, ModifiedAt = sysutcdatetime()
    WHERE SourceModule = @SourceModule AND SourceDocumentType = @SourceDocumentType AND SourceDocumentId = @SourceDocumentId AND CompanyId = @CompanyId
      AND Kind = @Kind AND Status IN (1, 5);

    -- NextAttemptAt NULL = scadenta imediat (fara a compara ceasul serverului SQL cu al jobului).
    INSERT INTO intg.AnafRequest (RequestId, CompanyId, Kind, SourceModule, SourceDocumentType, SourceDocumentId, SourceAttempt, Endpoint, BuyerCif, Status,
                                  CreatedBy, Uit, UitValidUntil)
    VALUES (@RequestId, @CompanyId, @Kind, @SourceModule, @SourceDocumentType, @SourceDocumentId, @SourceAttempt, @Endpoint, @BuyerCif, 1, @UserId,
            @Uit, @UitValidUntil);

    SELECT CAST(SCOPE_IDENTITY() AS bigint) AS Id;
END;
