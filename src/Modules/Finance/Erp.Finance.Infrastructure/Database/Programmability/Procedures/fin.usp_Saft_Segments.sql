CREATE OR ALTER PROCEDURE fin.usp_Saft_Segments
    @CompanyId     int,
    @From          date,
    @To            date,
    @SegmentLines  int
AS
BEGIN
    -- Impartirea D406 pe segmente (C4 3.5; C4.5b): notele validate ale perioadei, in ordinea jurnalelor (codul) si a notei, se impart dupa numarul
    -- de linii; o nota incepe in segmentul in care cade prima ei linie si nu se rupe. Intoarce, pe segment si jurnal, prima si ultima nota,
    -- numarul de note si de linii si rulajele (totalurile segmentului se scriu inaintea notelor).
    SET NOCOUNT ON;
    WITH e AS (
        SELECT e.Id AS EntryId, e.JournalId, j.Code AS JournalCode, e.TotalDebit, e.TotalCredit,
            (SELECT COUNT(*) FROM fin.JournalLine AS l WHERE l.EntryId = e.Id) AS Lines
        FROM fin.JournalEntry AS e JOIN fin.Journal AS j ON j.Id = e.JournalId
        WHERE e.CompanyId = @CompanyId AND e.Status >= 2 AND e.AccountingDate BETWEEN @From AND @To
    ), r AS (
        SELECT e.*, SUM(e.Lines) OVER (ORDER BY e.JournalCode, e.JournalId, e.EntryId ROWS UNBOUNDED PRECEDING) - e.Lines AS LinesBefore
        FROM e
    ), s AS (
        SELECT r.*, DENSE_RANK() OVER (ORDER BY r.LinesBefore / @SegmentLines) AS Segment
        FROM r
    )
    SELECT CAST(s.Segment AS int) AS Segment, s.JournalId, MIN(s.EntryId) AS FirstEntryId, MAX(s.EntryId) AS LastEntryId, COUNT(*) AS Entries, SUM(s.Lines) AS Lines,
        SUM(s.TotalDebit) AS TotalDebit, SUM(s.TotalCredit) AS TotalCredit
    FROM s
    GROUP BY s.Segment, s.JournalId, s.JournalCode
    ORDER BY s.Segment, s.JournalCode, s.JournalId;
END;
