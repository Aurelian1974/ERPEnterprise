CREATE OR ALTER PROCEDURE fin.usp_CashRegisterDay_PdfTarget
    @CompanyId         int,
    @TreasuryAccountId int,
    @Day               date
AS
BEGIN
    -- Ziua pentru PDF-ul registrului (F1 4.2 pasul 3): Id-ul, daca e inchisa si atasamentul deja legat; nimic daca ziua sau casa nu exista in firma.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT r.Id, CAST(CASE WHEN r.Status = 2 THEN 1 ELSE 0 END AS bit) AS IsClosed, r.RegisterAttachmentId
    FROM fin.CashRegisterDay AS r WITH (UPDLOCK, HOLDLOCK)
    JOIN fin.TreasuryAccount AS t ON t.Id = r.TreasuryAccountId
    WHERE r.TreasuryAccountId = @TreasuryAccountId AND r.[Day] = @Day AND t.CompanyId = @CompanyId;
END;
