CREATE OR ALTER PROCEDURE fin.usp_VatRegister_EInvoiceKeys
    @CompanyId int,
    @From      date,
    @To        date
AS
BEGIN
    -- Facturile din registrul de TVA pentru potrivirea cu facturile e-Factura din SPV (C4 3.4, decizia 5; 02.14 4.6, I5).
    -- 1) Achizitiile (furnizorul si numarul) cu data documentului de la un an inainte pana la un an dupa perioada: o factura primita in SPV
    --    se poate inregistra in alta luna. 2) Facturile emise ale perioadei catre parteneri din Romania (sau fara tara), neanulate (nota lor nu e
    --    stornata si nu e ea insasi storno), cu baza si TVA in lei; randurile exigibile ale TVA la incasare (cu parinte) nu se numara.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT DISTINCT v.PartnerFiscalCode, v.DocumentNumber
    FROM fin.VatEntry AS v
    WHERE v.CompanyId = @CompanyId AND v.Direction = 2 AND v.ParentVatEntryId IS NULL
      AND v.DocumentDate BETWEEN DATEADD(YEAR, -1, @From) AND DATEADD(YEAR, 1, @To);

    WITH s AS (
        SELECT v.SourceDocumentId, v.EntryId, MIN(v.DocumentNumber) AS DocumentNumber, MIN(v.DocumentDate) AS DocumentDate,
            MIN(v.PartnerFiscalCode) AS PartnerFiscalCode, MIN(v.PartnerName) AS PartnerName, SUM(v.BaseRon) AS BaseRon, SUM(v.VatRon) AS VatRon
        FROM fin.VatEntry AS v
        WHERE v.CompanyId = @CompanyId AND v.Direction = 1 AND v.SourceDocumentType = 'Sales.Invoice' AND v.ParentVatEntryId IS NULL
          AND v.DocumentDate BETWEEN @From AND @To AND (v.PartnerCountryCode IS NULL OR v.PartnerCountryCode = 'RO')
        GROUP BY v.SourceDocumentId, v.EntryId
    )
    SELECT s.SourceDocumentId, s.DocumentNumber, s.DocumentDate, s.PartnerFiscalCode, s.PartnerName, s.BaseRon, s.VatRon
    FROM s
    WHERE NOT EXISTS (SELECT 1 FROM fin.JournalEntry AS r WHERE r.ReversalOfId = s.EntryId)
      AND NOT EXISTS (SELECT 1 FROM fin.JournalEntry AS e WHERE e.Id = s.EntryId AND e.ReversalOfId IS NOT NULL)
    ORDER BY s.DocumentDate, s.DocumentNumber;
END;
