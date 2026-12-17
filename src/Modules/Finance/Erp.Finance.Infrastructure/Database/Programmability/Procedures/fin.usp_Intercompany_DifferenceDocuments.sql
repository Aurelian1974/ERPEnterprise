CREATE OR ALTER PROCEDURE fin.usp_Intercompany_DifferenceDocuments
    @ChartId          int,
    @Year             smallint,
    @Month            tinyint,
    @PairId           int,
    @FirstCompanyId   int,
    @SecondCompanyId  int
AS
BEGIN
    -- SP-25, exceptie: firma vine in parametru cu alt nume (operatie intre firme sau pe nomenclator comun cu randuri ale firmei).
    -- Documentele care explica o diferenta intra-grup (C5 3.7, C5.4b): notele de pe primul cont al perechii la prima firma, cu partenerul celei
    -- de-a doua (Side 1, suma debit - credit), si de pe al doilea cont la a doua firma, cu partenerul primei (Side 2, suma credit - debit), in
    -- fereastra anului financiar al fiecarei firme. Potrivirea pe numarul documentului se face in aplicatie.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    DECLARE @First int, @Second int;
    SELECT @First = FirstAccountId, @Second = SecondAccountId FROM fin.IntercompanyPair WHERE Id = @PairId AND ChartId = @ChartId;
    IF @First IS NULL
        THROW 51984, N'Perechea de eliminare nu există în planul ales.', 1;
    SELECT CAST(CASE WHEN m.CompanyId = @FirstCompanyId THEN 1 ELSE 2 END AS tinyint) AS Side, c.Code AS CompanyCode, e.Id AS EntryId, e.Number,
        e.AccountingDate, e.SourceDocumentNumber, e.Description,
        SUM(CASE WHEN m.CompanyId = @FirstCompanyId THEN CASE WHEN m.Side = 1 THEN m.AmountRon ELSE -m.AmountRon END
                 ELSE CASE WHEN m.Side = 2 THEN m.AmountRon ELSE -m.AmountRon END END) AS Amount
    FROM fin.JournalLineAltAccount AS m
    JOIN fin.ufn_GroupBalance_CompanyWindow(@ChartId, @Year, @Month) AS w ON w.CompanyId = m.CompanyId
    JOIN fin.JournalLine AS l ON l.Id = m.JournalLineId
    JOIN fin.JournalEntry AS e ON e.Id = l.EntryId AND e.Status >= 2
    JOIN core.Company AS c ON c.Id = m.CompanyId
    LEFT JOIN fin.v_PartnerGroupCompany AS p ON p.PartnerId = l.PartnerId
    OUTER APPLY (SELECT MAX(p2.GroupCompanyId) AS GroupCompanyId FROM fin.JournalLine AS l2 JOIN fin.v_PartnerGroupCompany AS p2 ON p2.PartnerId = l2.PartnerId
                 WHERE l2.EntryId = l.EntryId) AS eg
    WHERE m.ChartId = @ChartId AND m.PeriodYear BETWEEN w.FromYear AND @Year AND m.PeriodYear * 12 + m.PeriodMonth BETWEEN w.FromKey AND w.ToKey
      AND ((m.CompanyId = @FirstCompanyId AND m.TargetAccountId = @First AND COALESCE(p.GroupCompanyId, eg.GroupCompanyId) = @SecondCompanyId)
        OR (m.CompanyId = @SecondCompanyId AND m.TargetAccountId = @Second AND COALESCE(p.GroupCompanyId, eg.GroupCompanyId) = @FirstCompanyId))
    GROUP BY m.CompanyId, c.Code, e.Id, e.Number, e.AccountingDate, e.SourceDocumentNumber, e.Description
    ORDER BY e.AccountingDate, e.Id;
END;
