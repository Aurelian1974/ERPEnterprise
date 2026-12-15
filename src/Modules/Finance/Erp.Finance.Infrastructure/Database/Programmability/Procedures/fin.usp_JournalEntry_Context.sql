CREATE OR ALTER PROCEDURE fin.usp_JournalEntry_Context
    @CompanyId  int,
    @EntryId    bigint
AS
BEGIN
    -- Tab-urile fisei notei (macheta c2-01): evenimentul sursa pastrat (nota automata), notele legate (acelasi document sursa, nota stornata si
    -- stornarea ei) si maparea liniilor in planurile alternative (C1 3.6).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Type varchar(50), @DocId bigint, @ReversalOf bigint;
    SELECT @Type = SourceDocumentType, @DocId = SourceDocumentId, @ReversalOf = ReversalOfId
    FROM fin.JournalEntry WHERE Id = @EntryId AND CompanyId = @CompanyId;
    IF @@ROWCOUNT = 0
        THROW 51841, N'Nota contabilă nu există.', 1;

    SELECT s.EventType, s.Payload FROM fin.JournalEntrySource AS s WHERE s.EntryId = @EntryId;

    SELECT e.Id, j.Code AS JournalCode, e.Number, e.AccountingDate, e.SourceKind, e.Status, e.SourceDocumentType, e.SourceDocumentNumber, e.Description,
        e.TotalDebit AS TotalRon,
        CASE WHEN e.Id = @ReversalOf THEN 2 WHEN e.ReversalOfId = @EntryId THEN 3 ELSE 1 END AS Relation
    FROM fin.JournalEntry AS e
    JOIN fin.Journal AS j ON j.Id = e.JournalId
    WHERE e.CompanyId = @CompanyId AND e.Id <> @EntryId
      AND ((@DocId IS NOT NULL AND e.SourceDocumentType = @Type AND e.SourceDocumentId = @DocId) OR e.Id = @ReversalOf OR e.ReversalOfId = @EntryId)
    ORDER BY e.AccountingDate, e.Id;

    SELECT c.Code AS ChartCode, c.Name AS ChartName, l.LineNumber, a.Code AS SourceCode, m.Side, t.Code AS TargetCode, t.Name AS TargetName, m.PercentShare,
        m.AmountRon
    FROM fin.JournalLineAltAccount AS m
    JOIN fin.JournalLine AS l ON l.Id = m.JournalLineId
    JOIN fin.GlAccount AS a ON a.Id = l.AccountId
    JOIN fin.ChartOfAccounts AS c ON c.Id = m.ChartId
    LEFT JOIN fin.GlAccount AS t ON t.Id = m.TargetAccountId
    WHERE l.EntryId = @EntryId
    ORDER BY c.Code, l.LineNumber, t.Code;
END;
