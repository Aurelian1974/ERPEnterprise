CREATE OR ALTER PROCEDURE fin.usp_PostingQueue_PendingInvoice
    @CompanyId           int,
    @SourceDocumentType  varchar(50),
    @SourceDocumentId    bigint
AS
BEGIN
    -- Factura cu TVA la incasare, sau o nota de credit a ei, care are partida, dar inca nu e contata (C2 4.1, C4 3.1; R209): TVA-ul devenit exigibil la plata
    -- asteapta dupa ea, altfel nu are randurile din registru din care sa se faca exigibil. Fara rand daca toate sunt contate (sau ignorate in coada).
    -- Doua locuri de asteptare: coada „De contat” si outbox-ul (contarea a picat trecator si se reia). Stornarea integrala a altui document nu se asteapta:
    -- ea insasi asteapta originalul (fin.usp_PostingQueue_PendingFor), deci s-ar astepta una pe alta.
    -- Cifre (SP-29): PostingQueue.Status 1 = in asteptare. Reason e motivul documentului asteptat, ca reincercarea pe motiv sa le
    -- ia pe amandoua, in afara de 4 (luna inchisa), intors ca 7 (neasteptat): reincercarea automata sare peste 4, iar redeschiderea ia numai randurile
    -- lunii redeschise, care poate fi alta decat luna platii.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT TOP (1) d.DocumentNo, w.Reason
    FROM fin.fn_VatOnCollectionDocuments(@CompanyId, @SourceDocumentType, @SourceDocumentId) AS d
    CROSS APPLY (SELECT CAST(CASE WHEN q.Reason = 4 THEN 7 ELSE q.Reason END AS tinyint) AS Reason
                 FROM fin.PostingQueue AS q
                 WHERE q.CompanyId = @CompanyId AND q.Status = 1 AND q.EventType IN ('FacturaEmisa', 'FacturaFurnizorValidata')
                   AND q.SourceDocumentType = d.SourceDocumentType AND q.SourceDocumentId = d.SourceDocumentId
                   AND (d.IsOwn = 1 OR JSON_VALUE(q.Payload, '$.reversedDocumentId') IS NULL)
                 UNION ALL
                 SELECT CAST(7 AS tinyint)
                 FROM fin.fn_PostingInTransit(@CompanyId) AS t
                 JOIN core.Outbox AS x ON x.EventId = t.EventId
                 WHERE t.EventType = CASE d.SourceDocumentType WHEN 'Sales.Invoice' THEN 'FacturaEmisa' WHEN 'Purchasing.SupplierInvoice' THEN 'FacturaFurnizorValidata' END
                   AND JSON_VALUE(x.Payload, '$.invoiceId') = CAST(d.SourceDocumentId AS nvarchar(20))
                   AND (d.IsOwn = 1 OR JSON_VALUE(x.Payload, '$.accounting.reversedDocumentId') IS NULL)) AS w
    ORDER BY d.IsInvoice DESC, d.SourceDocumentId;
END;
