CREATE OR ALTER PROCEDURE fin.usp_JournalEntry_IsReversed
    @CompanyId           int,
    @SourceDocumentType  varchar(50),
    @SourceDocumentId    bigint
AS
BEGIN
    -- Nota automata a documentului e stornata intreaga si nu are alta in loc (C2 4.2, R266): un document care scade numai o parte din ea (returul nefacturat,
    -- stornarea partiala a avizului) ar scadea partea a doua oara. Felul notei (JournalEntry.SourceKind): 1 automata, 3 reclasificare; starea ei
    -- (JournalEntry.Status): 2 validata, 3 stornata. TVA-ul la incasare devenit exigibil are acelasi document, dar e nota incasarii (R130).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT CAST(CASE WHEN SUM(CASE WHEN e.[Status] = 3 THEN 1 ELSE 0 END) > 0 AND SUM(CASE WHEN e.[Status] = 2 THEN 1 ELSE 0 END) = 0 THEN 1 ELSE 0 END AS bit) AS IsReversed
    FROM fin.JournalEntry AS e
    WHERE e.CompanyId = @CompanyId AND e.SourceKind IN (1, 3) AND e.SourceDocumentType = @SourceDocumentType AND e.SourceDocumentId = @SourceDocumentId
      AND NOT EXISTS (SELECT 1 FROM fin.JournalEntrySource AS s WHERE s.EntryId = e.Id AND s.EventType = 'TvaLaIncasareExigibil');
END;
