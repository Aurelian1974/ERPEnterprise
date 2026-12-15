CREATE OR ALTER PROCEDURE intg.usp_AnafRequest_Claim
    @Phase      tinyint,
    @KindFrom   tinyint,
    @KindTo     tinyint,
    @Now        datetime2(3),
    @LeaseUntil datetime2(3),
    @Take       int
AS
BEGIN
    -- SP-25, exceptie: lucrator de sistem sau operatie a instalarii: prelucreaza randurile tuturor firmelor.
    -- Cererile scadente ale unui job (02.14, 4.3): @Phase 1 = de incarcat (In coada, Eroare de transmitere), 2 = de verificat starea (Incarcata). Numai
    -- firmele cu serviciul pornit si conexiunea activa sau „Expira curand”; restul raman in coada. Randurile blocate de alt job se sar (READPAST), iar cele
    -- luate primesc scadenta @LeaseUntil, ca o a doua instanta sa nu le ia in timpul apelului ANAF (fara tranzactie deschisa pe durata HTTP).
    -- UPDATE TOP fara ORDER BY: o sortare ar citi (si ar tine blocate pana la commit) toate randurile scadente, iar a doua instanta nu ar mai gasi nimic.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Claimed TABLE (Id bigint NOT NULL PRIMARY KEY);

    UPDATE TOP (@Take) r
    SET NextAttemptAt = @LeaseUntil, FirstUploadAt = CASE WHEN @Phase = 1 THEN ISNULL(r.FirstUploadAt, @Now) ELSE r.FirstUploadAt END,
        ModifiedAt = sysutcdatetime()
    OUTPUT inserted.Id INTO @Claimed
    FROM intg.AnafRequest AS r WITH (ROWLOCK, READPAST)
    JOIN intg.AnafCompany AS ac ON ac.CompanyId = r.CompanyId
    JOIN intg.AnafConnection AS c ON c.Id = ac.ConnectionId
    WHERE ((@Phase = 1 AND r.Status IN (1, 5)) OR (@Phase = 2 AND r.Status = 2))
      AND r.Kind BETWEEN @KindFrom AND @KindTo
      AND (r.NextAttemptAt IS NULL OR r.NextAttemptAt <= @Now)
      AND c.Status IN (2, 3)
      AND CASE WHEN r.Kind <= 2 THEN ac.EInvoiceSendEnabled ELSE ac.ETransportEnabled END = 1;

    SELECT r.Id, r.RequestId, r.CompanyId, r.Kind, r.SourceModule, r.SourceDocumentType, r.SourceDocumentId, r.SourceAttempt, r.Endpoint,
           r.PayloadAttachmentId, r.UploadIndex, r.BuyerCif, r.FirstUploadAt, r.UploadOutcomeUnknown, r.Attempts, ac.ConnectionId, ac.Cif
    FROM @Claimed AS k
    JOIN intg.AnafRequest AS r ON r.Id = k.Id
    JOIN intg.AnafCompany AS ac ON ac.CompanyId = r.CompanyId
    ORDER BY r.Id;
END;
