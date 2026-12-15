CREATE OR ALTER PROCEDURE fin.usp_JournalRegister_Get
    @CompanyId  int,
    @From       date,
    @To         date,
    @JournalId  int = NULL,
    @MaxLines   int = 1000000
AS
BEGIN
    -- Registrul-jurnal (C2 4.5, macheta c2-01; OMFP 2634/2015): liniile notelor validate (si stornate: storno-ul are nota lui) din interval, in
    -- ordinea cronologica a notelor (data contabila, jurnal, numar) si a liniilor, cu documentul, explicatia, contul si suma pe debit sau credit.
    -- Peste @MaxLines linii (limita foii Excel) se refuza cu 51859, ca registrul sa nu iasa trunchiat.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF (SELECT COUNT_BIG(*) FROM fin.JournalLine AS l JOIN fin.JournalEntry AS e ON e.Id = l.EntryId
        WHERE e.CompanyId = @CompanyId AND e.Status >= 2 AND e.AccountingDate BETWEEN @From AND @To AND (@JournalId IS NULL OR e.JournalId = @JournalId)) > @MaxLines
        THROW 51859, N'Registrul-jurnal are prea multe linii pentru un singur fișier; alegeți un interval mai scurt sau un jurnal.', 1;

    SELECT e.AccountingDate, j.Code AS JournalCode, e.Number, e.SourceDocumentType, e.SourceDocumentNumber, ISNULL(l.Description, e.Description) AS Description,
        a.Code AS AccountCode, a.Name AS AccountName, l.Side, l.AmountRon
    FROM fin.JournalEntry AS e
    JOIN fin.Journal AS j ON j.Id = e.JournalId
    JOIN fin.JournalLine AS l ON l.EntryId = e.Id
    JOIN fin.GlAccount AS a ON a.Id = l.AccountId
    WHERE e.CompanyId = @CompanyId AND e.Status >= 2 AND e.AccountingDate BETWEEN @From AND @To AND (@JournalId IS NULL OR e.JournalId = @JournalId)
    ORDER BY e.AccountingDate, j.Code, e.Number, l.LineNumber;
END;
