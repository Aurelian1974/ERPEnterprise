CREATE OR ALTER FUNCTION fin.fn_VatOnCollectionDocuments (@CompanyId int, @SourceDocumentType varchar(50), @SourceDocumentId bigint)
RETURNS TABLE
AS
RETURN
    -- Documentele care impart acelasi TVA la incasare (C4 3.1, R209): factura si notele ei de credit, oricare dintre ele ar fi documentul dat. Legatura o da
    -- partida, deci documentul care are partida si asteapta contarea e aici, iar nota de credit contata inaintea partidei ei („Contează acum”, partida reluata)
    -- lipseste pana cand o are; atunci se socoteste din nou partea exigibila (TakesLastPending, ProportionalCreditVat). Stornarea unei note de credit e singura
    -- (nu tine de factura), ca in F3 3.7.
    -- Cifre (SP-29): fin.OpenItem.Kind 2 = nota de credit, iar facturile cu TVA la incasare sunt 1 = factura, 3 = factura de avans, 4 = nota de debit,
    -- 6 = sold initial.
    WITH Invoice AS (
        SELECT DISTINCT ISNULL(i.Id, o.Id) AS Id
        FROM fin.OpenItem AS o
        LEFT JOIN fin.OpenItem AS i ON i.Id = o.ReversalOfId AND i.CompanyId = o.CompanyId AND o.Kind = 2 AND i.Kind IN (1, 3, 4, 6)
        WHERE o.CompanyId = @CompanyId AND o.SourceDocumentType = @SourceDocumentType AND o.SourceDocumentId = @SourceDocumentId),
    Item AS (
        SELECT o.SourceDocumentType, o.SourceDocumentId, o.DocumentNo, 1 AS IsInvoice
        FROM Invoice AS v JOIN fin.OpenItem AS o ON o.Id = v.Id
        UNION ALL
        SELECT c.SourceDocumentType, c.SourceDocumentId, c.DocumentNo, 0
        FROM Invoice AS v JOIN fin.OpenItem AS c ON c.CompanyId = @CompanyId AND c.ReversalOfId = v.Id AND c.Kind = 2)
    SELECT i.SourceDocumentType, i.SourceDocumentId, MAX(i.DocumentNo) AS DocumentNo, CAST(MAX(i.IsInvoice) AS bit) AS IsInvoice,
        CAST(CASE WHEN i.SourceDocumentType = @SourceDocumentType AND i.SourceDocumentId = @SourceDocumentId THEN 1 ELSE 0 END AS bit) AS IsOwn
    FROM Item AS i
    GROUP BY i.SourceDocumentType, i.SourceDocumentId;
