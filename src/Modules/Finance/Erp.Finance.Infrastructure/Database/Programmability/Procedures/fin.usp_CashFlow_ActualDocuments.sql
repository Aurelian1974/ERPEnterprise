CREATE OR ALTER PROCEDURE fin.usp_CashFlow_ActualDocuments
    @CompanyId          int,
    @From               date,
    @To                 date,
    @CategoryId         int = NULL,
    @TreasuryAccountId  int = NULL,
    @CurrencyCode       char(3) = NULL
AS
BEGIN
    -- Documentele din spatele unei celule „realizat” a raportului prognoza-realizat (F5 4.5 pasul 3): aceleasi surse si aceleasi filtre ca
    -- fin.usp_CashFlow_Actuals (documente de casa validate sau stornate, linii de extras validate, pe parti), dar pe document si cu partenerul.
    -- @CategoryId NULL = necategorizat (tipul de operatiune nu are categorie). Source: 1 document de casa (DocumentId = CashDocument.Id),
    -- 2 linie de extras (DocumentId = BankStatementLine.Id, ParentId = BankStatement.Id). Banca are suma in moneda contului (AmountRon NULL). Partenerul e cel efectiv (N5.6, SP-24).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT CAST(1 AS tinyint) AS Source, CAST(d.Id AS bigint) AS DocumentId, CAST(NULL AS int) AS ParentId, d.Number AS Reference, d.DocumentDate AS [Date],
           p.Id AS PartnerId, COALESCE(p.Name, d.PersonName) AS PartnerName, a.Id AS AccountId, a.Code AS AccountCode, a.CurrencyCode,
           CASE WHEN d.Kind = 3 THEN -l.Amount ELSE l.Amount END AS Amount,
           CAST(CASE WHEN d.Kind = 3 THEN -l.AmountRon ELSE l.AmountRon END AS decimal(19,2)) AS AmountRon
    FROM fin.CashDocument AS d
    JOIN fin.CashDocumentLine AS l ON l.CashDocumentId = d.Id
    JOIN fin.TreasuryOperationType AS t ON t.Id = l.TreasuryOperationTypeId
    JOIN fin.TreasuryAccount AS a ON a.Id = d.TreasuryAccountId
    LEFT JOIN core.v_PartnerEffective AS pe ON pe.PartnerId = d.PartnerId
    LEFT JOIN core.Partner AS p ON p.Id = COALESCE(pe.EffectivePartnerId, d.PartnerId)
    WHERE d.CompanyId = @CompanyId AND d.Status IN (2, 3) AND d.Kind IN (1, 2, 3) AND d.DocumentDate BETWEEN @From AND @To
      AND a.IncludeInForecast = 1 AND (@TreasuryAccountId IS NULL OR a.Id = @TreasuryAccountId) AND (@CurrencyCode IS NULL OR a.CurrencyCode = @CurrencyCode)
      AND ((@CategoryId IS NULL AND t.CashFlowCategoryId IS NULL) OR t.CashFlowCategoryId = @CategoryId)

    UNION ALL

    SELECT CAST(2 AS tinyint), l.Id, l.BankStatementId, l.BankReference, l.BookingDate,
           p.Id, COALESCE(p.Name, l.CounterpartyName), a.Id, a.Code, a.CurrencyCode, pt.Amount, CAST(NULL AS decimal(19,2))
    FROM fin.BankStatementLine AS l
    JOIN fin.BankStatementLinePart AS pt ON pt.BankStatementLineId = l.Id
    JOIN fin.TreasuryOperationType AS t ON t.Id = pt.TreasuryOperationTypeId
    JOIN fin.TreasuryAccount AS a ON a.Id = l.TreasuryAccountId
    LEFT JOIN core.v_PartnerEffective AS pe ON pe.PartnerId = COALESCE(pt.PartnerId, l.PartnerId)
    LEFT JOIN core.Partner AS p ON p.Id = COALESCE(pe.EffectivePartnerId, pt.PartnerId, l.PartnerId)
    WHERE a.CompanyId = @CompanyId AND l.MatchStatus = 4 AND l.BookingDate BETWEEN @From AND @To
      AND a.IncludeInForecast = 1 AND (@TreasuryAccountId IS NULL OR a.Id = @TreasuryAccountId) AND (@CurrencyCode IS NULL OR a.CurrencyCode = @CurrencyCode)
      AND ((@CategoryId IS NULL AND t.CashFlowCategoryId IS NULL) OR t.CashFlowCategoryId = @CategoryId)
    ORDER BY [Date], Reference;
END;
