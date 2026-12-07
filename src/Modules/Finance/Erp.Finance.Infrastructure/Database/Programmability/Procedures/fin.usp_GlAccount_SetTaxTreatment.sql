CREATE OR ALTER PROCEDURE fin.usp_GlAccount_SetTaxTreatment
    @CompanyId     int,
    @Id            int,
    @TaxTreatment  tinyint,
    @RowVersion    binary(8),
    @UserId        int
AS
BEGIN
    -- Tratamentul fiscal al unui cont al planului statutar (macheta c4-05, C4.7b), din lista conturilor cu tratament special; conturile
    -- livrate se pot schimba (seed-ul nu le mai suprascrie, se aplica doar celor ramase pe tratamentul implicit). Intoarce RowVersion-ul nou.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    BEGIN TRANSACTION;
    DECLARE @Current binary(8);
    SELECT @Current = a.RowVersion FROM fin.GlAccount AS a WITH (UPDLOCK, HOLDLOCK)
    JOIN fin.ChartOfAccounts AS c ON c.Id = a.ChartId AND c.Kind = 1
    WHERE a.Id = @Id AND (a.CompanyId IS NULL OR a.CompanyId = @CompanyId);
    IF @Current IS NULL
        THROW 51801, N'Contul nu există.', 1;
    IF @Current <> @RowVersion
        THROW 51802, N'Contul a fost modificat de altcineva între timp.', 1;
    UPDATE fin.GlAccount SET TaxTreatment = @TaxTreatment, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId WHERE Id = @Id;
    COMMIT;
    SELECT RowVersion FROM fin.GlAccount WHERE Id = @Id;
END;
