CREATE OR ALTER PROCEDURE fin.usp_ProfitAppropriation_List
    @CompanyId  int,
    @Year       smallint
AS
BEGIN
    -- Repartizarile profitului unui an (Fin 1.27), cu nota (numar, stare) si fisierul hotararii.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT p.Id, p.DecisionDate, p.DecisionNumber, p.AmountRon, p.EntryId, e.Number AS EntryNumber, e.Status AS EntryStatus, p.AttachmentId,
        f.FileName AS AttachmentName, p.CreatedAt
    FROM fin.ProfitAppropriation AS p
    JOIN fin.FiscalYear AS y ON y.Id = p.FiscalYearId
    JOIN fin.JournalEntry AS e ON e.Id = p.EntryId
    LEFT JOIN core.Attachment AS f ON f.Id = p.AttachmentId
    WHERE p.CompanyId = @CompanyId AND y.[Year] = @Year
    ORDER BY p.DecisionDate, p.Id;
END;
