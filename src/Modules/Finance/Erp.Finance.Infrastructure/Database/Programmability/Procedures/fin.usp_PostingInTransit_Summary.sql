CREATE OR ALTER PROCEDURE fin.usp_PostingInTransit_Summary
    @CompanyId  int
AS
BEGIN
    -- Documentele validate ale firmei care asteapta contarea (C2 4.1, fin.fn_PostingInTransit): cate sunt si de cand asteapta cel mai vechi (ecranul
    -- De contat, butonul „Contează acum”).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT COUNT(*) AS [Count], MIN(t.OccurredAt) AS OldestAt
    FROM fin.fn_PostingInTransit(@CompanyId) AS t;
END;
