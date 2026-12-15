CREATE OR ALTER PROCEDURE core.usp_DocumentLink_Available
    @Lines core.DocumentLinkLineList READONLY
AS
BEGIN
    -- SP-25, exceptie: procedura interna: apelantul a filtrat documentul pe firma, in aceeasi tranzactie.
    -- Disponibilul pe un set de linii sursa (02.01, 3.6.2), pe grupul de consum al fiecarei linii:
    -- Disponibil = cantitatea liniei − legaturile in ciorna si active − cantitatea inchisa manual.
    -- Masura e cea completata pe linie: cantitatea (SourceQty), altfel valoarea in moneda documentului, altfel valoarea in lei.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF EXISTS (SELECT 1 FROM @Lines WHERE ConsumptionGroup IS NULL)
        THROW 50021, N'Lipsește grupul de consum al liniei sursă.', 1;

    WITH Request AS (
        SELECT l.SourceModule, l.SourceDocumentType, l.SourceDocumentId, l.SourceLineId, l.ConsumptionGroup,
               CASE WHEN l.SourceQty IS NOT NULL THEN 1 WHEN l.SourceAmount IS NOT NULL THEN 2 ELSE 3 END AS Measure,
               COALESCE(l.SourceQty, l.SourceAmount, l.SourceAmountRon) AS Total
        FROM @Lines AS l
    )
    SELECT r.SourceModule, r.SourceDocumentType, r.SourceDocumentId, r.SourceLineId, r.ConsumptionGroup,
           ISNULL(r.Total, 0) AS Total,
           ISNULL(c.InDraft, 0) AS InDraft,
           ISNULL(c.Consumed, 0) AS Consumed,
           ISNULL(z.ClosedQty, 0) AS Closed,
           ISNULL(r.Total, 0) - ISNULL(c.InDraft, 0) - ISNULL(c.Consumed, 0) - ISNULL(z.ClosedQty, 0) AS Available
    FROM Request AS r
    OUTER APPLY (
        SELECT SUM(CASE WHEN x.State = 1 THEN x.Measured END) AS InDraft,
               SUM(CASE WHEN x.State = 2 THEN x.Measured END) AS Consumed
        FROM (
            SELECT d.State, CASE r.Measure WHEN 1 THEN d.Qty WHEN 2 THEN d.Amount ELSE d.AmountRon END AS Measured
            FROM core.DocumentLink AS d
            WHERE d.SourceDocumentType = r.SourceDocumentType AND d.SourceDocumentId = r.SourceDocumentId
              AND d.SourceLineId IS NOT DISTINCT FROM r.SourceLineId AND d.ConsumptionGroup = r.ConsumptionGroup AND d.State IN (1, 2)) AS x) AS c
    OUTER APPLY (
        SELECT z.ClosedQty
        FROM core.DocumentLineClosure AS z
        WHERE r.Measure = 1 AND z.SourceDocumentType = r.SourceDocumentType AND z.SourceLineId = r.SourceLineId
          AND z.ConsumptionGroup = r.ConsumptionGroup AND z.ReopenedAt IS NULL) AS z
    ORDER BY r.SourceDocumentType, r.SourceDocumentId, r.SourceLineId, r.ConsumptionGroup;
END;
