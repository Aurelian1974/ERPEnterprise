CREATE OR ALTER PROCEDURE fin.usp_SubledgerLedger_Causes
    @CompanyId  int,
    @AsOf       date,
    @Roles      nvarchar(400),
    @EventTypes nvarchar(400)
AS
BEGIN
    -- Cauzele diferentelor de concordanta vazute din contabilitate (C3 3.4; Stocuri S7 3.3, ISubledgerLedgerQuery):
    --   1 notele validate din anul financiar al datei care nu vin din evenimente (manuale, reclasificari, deschideri), pe conturile rolurilor si
    --     cu gestiune pe linie, pe gestiune, cont si nota (cele mai mari 50 pe gestiune);
    --   2 evenimentele tipurilor date ramase in coada „De contat” (neconturate), cu data contabila pana la @AsOf, pe gestiunile din liniile lor.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @YearStart date = ISNULL((SELECT StartDate FROM fin.FiscalYear WHERE CompanyId = @CompanyId AND StartDate <= @AsOf AND EndDate >= @AsOf),
        DATEFROMPARTS(YEAR(@AsOf), 1, 1));
    DECLARE @Statutory int = (SELECT Id FROM fin.ChartOfAccounts WHERE Kind = 1);

    DECLARE @Codes TABLE (Code nvarchar(20) PRIMARY KEY);
    INSERT INTO @Codes
    SELECT DISTINCT a.Code
    FROM fin.GlAccountRoleAssignment AS r JOIN fin.GlAccount AS a ON a.Id = r.AccountId
    WHERE r.Role IN (SELECT LTRIM(RTRIM(value)) FROM STRING_SPLIT(@Roles, ',')) AND (r.CompanyId IS NULL OR r.CompanyId = @CompanyId)
      AND r.ValidFrom <= @AsOf AND (r.ValidTo IS NULL OR r.ValidTo >= @AsOf);

    WITH notes AS (
        SELECT l.WarehouseId AS KeyId, CAST(1 AS tinyint) AS Kind, a.Code AS AccountCode,
            CONCAT(j.Code, N' ', ISNULL(CONVERT(nvarchar(20), e.Number), N'ciornă'), CASE WHEN e.Description IS NULL THEN N'' ELSE N' · ' + e.Description END)
                AS DocumentRef,
            e.AccountingDate, SUM(l.DebitRon - l.CreditRon) AS Amount
        FROM fin.JournalLine AS l
        JOIN fin.JournalEntry AS e ON e.Id = l.EntryId
        JOIN fin.Journal AS j ON j.Id = e.JournalId
        JOIN fin.GlAccount AS a ON a.Id = l.AccountId AND a.ChartId = @Statutory
        WHERE e.CompanyId = @CompanyId AND e.Status >= 2 AND e.SourceKind IN (2, 3, 5) AND e.AccountingDate BETWEEN @YearStart AND @AsOf
          AND l.WarehouseId IS NOT NULL
          AND EXISTS (SELECT 1 FROM @Codes AS c WHERE a.Code = c.Code OR a.Code LIKE c.Code + N'.%' OR a.Code LIKE c.Code + N'[0-9]%')
        GROUP BY l.WarehouseId, a.Code, j.Code, e.Id, e.Number, e.Description, e.AccountingDate
    ),
    ranked AS (
        SELECT *, ROW_NUMBER() OVER (PARTITION BY KeyId ORDER BY ABS(Amount) DESC, AccountingDate DESC) AS N FROM notes
    )
    SELECT KeyId, Kind, AccountCode, DocumentRef, AccountingDate, Amount FROM ranked WHERE N <= 50 AND Amount <> 0
    UNION ALL
    SELECT ISNULL(w.WarehouseId, 0), CAST(2 AS tinyint), NULL, CONCAT(q.EventType, N' · ', ISNULL(q.SourceDocumentNumber, CONVERT(nvarchar(30), q.SourceDocumentId))),
        q.AccountingDate, ISNULL(w.Amount, 0)
    FROM fin.PostingQueue AS q
    OUTER APPLY (
        SELECT x.warehouseId AS WarehouseId, SUM(ISNULL(x.amountRon, 0)) AS Amount
        FROM OPENJSON(q.Payload, '$.components') WITH (component nvarchar(80) '$.component', warehouseId int '$.warehouseId', amountRon decimal(19,2) '$.amountRon')
            AS x
        WHERE x.component = N'Stock'
        GROUP BY x.warehouseId
    ) AS w
    WHERE q.CompanyId = @CompanyId AND q.Status = 1 AND q.AccountingDate <= @AsOf
      AND q.EventType IN (SELECT LTRIM(RTRIM(value)) FROM STRING_SPLIT(@EventTypes, ','));
END;
