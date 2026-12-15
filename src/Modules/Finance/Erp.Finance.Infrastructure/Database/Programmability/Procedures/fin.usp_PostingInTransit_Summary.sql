CREATE OR ALTER PROCEDURE fin.usp_PostingInTransit_Summary
    @CompanyId  int
AS
BEGIN
    -- Documentele validate ale firmei care asteapta contarea (C2 4.1): evenimentele cu model activ inca netratate in outbox, fara nota si
    -- fara rand in coada „De contat”. Cate sunt si de cand asteapta cel mai vechi (ecranul De contat, butonul „Contează acum”).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT COUNT(*) AS [Count], MIN(o.OccurredAt) AS OldestAt
    FROM core.Outbox AS o
    JOIN fin.PostingModel AS m ON m.IsActive = 1 AND o.EventType LIKE N'%.' + m.EventType
    WHERE o.CompanyId = @CompanyId AND o.ProcessedAt IS NULL
      AND NOT EXISTS (SELECT 1 FROM fin.JournalEntry AS e WHERE e.SourceEventId = o.EventId)
      AND NOT EXISTS (SELECT 1 FROM fin.PostingQueue AS q WHERE q.EventId = o.EventId);
END;
