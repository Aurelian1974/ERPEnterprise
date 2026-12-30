CREATE OR ALTER PROCEDURE fin.usp_PostingQueue_PendingFor
    @CompanyId           int,
    @SourceDocumentType  varchar(50),
    @SourceDocumentId    bigint
AS
BEGIN
    -- Motivul pentru care documentul original al unei stornari asteapta contarea (C2 4.2); fara rand daca nu asteapta. La linia de extras, la reevaluare si la
    -- efect desfacerea are acelasi document cu originalul: randurile desfacerilor lui nu se numara, altfel o desfacere s-ar astepta pe ea insasi sau pe alta
    -- desfacere a aceluiasi document, la nesfarsit.
    -- Declaratia vamala (R211) si returul la furnizor (R216) se asteapta si cat sunt inca in outbox (contarea lor a picat trecator si se reia): stornarea lor nu are
    -- sume proprii de contat, deci, trecuta inaintea originalului, s-ar inchide fara efect, iar originalul ar ramane contat.
    -- Cifre (SP-29): PostingQueue.Status 1 = in asteptare; Reason 7 = neasteptat, pe care reincercarea automata il reia.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT TOP (1) w.Reason
    FROM (SELECT q.Id, q.Reason
          FROM fin.PostingQueue AS q
          WHERE q.CompanyId = @CompanyId AND q.Status = 1 AND q.SourceDocumentType = @SourceDocumentType AND q.SourceDocumentId = @SourceDocumentId
            AND NOT (ISNULL(JSON_VALUE(q.Payload, '$.isReversal'), N'false') = N'true'
                     AND ISNULL(JSON_VALUE(q.Payload, '$.reversedDocumentId'), N'') = CAST(@SourceDocumentId AS nvarchar(20)))
          UNION ALL
          SELECT t.Id, CAST(7 AS tinyint)
          FROM fin.fn_PostingInTransit(@CompanyId) AS t
          WHERE (@SourceDocumentType = 'Purchasing.ImportCustomsDeclaration' AND t.EventType = 'DVIValidat'
                 AND JSON_VALUE(t.Payload, '$.declarationId') = CAST(@SourceDocumentId AS nvarchar(20)))
             OR (@SourceDocumentType = 'Purchasing.SupplierReturn' AND t.EventType = 'ReturFurnizorValidat'
                 AND JSON_VALUE(t.Payload, '$.returnId') = CAST(@SourceDocumentId AS nvarchar(20)))) AS w
    ORDER BY w.Id;
END;
