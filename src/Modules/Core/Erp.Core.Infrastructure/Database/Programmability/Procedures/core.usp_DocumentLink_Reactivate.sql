CREATE OR ALTER PROCEDURE core.usp_DocumentLink_Reactivate
    @CompanyId                 int,
    @DeactivatedByDocumentType varchar(40),
    @DeactivatedByDocumentId   bigint,
    @CheckOnly                 bit = 0,
    @NoToleranceTypes          core.IdList READONLY,
    @Lines                     core.DocumentLinkLineList READONLY
AS
BEGIN
    -- Reactivarea legaturilor dezactivate de un document (02.01, 3.6.2; R210, livrarea 2), in tranzactia stornarii lui (SP-03): numai legaturile cu
    -- DeactivatedByDocumentType / DeactivatedByDocumentId date, ori toate, ori niciuna. @Lines = liniile sursa ale acestor legaturi, cu cantitatea sau valoarea
    -- lor (SourceQty / SourceAmount / SourceAmountRon, citite de serviciu de la modulul sursei) si grupul de consum; sursele se blocheaza aici, cu aceeasi
    -- blocare si in aceeasi ordine ca la consum (core.usp_DocumentLink_Lock). Disponibilul se verifica la fel ca la consum: legaturile in ciorna si active
    -- ale altor documente si inchiderile manuale scad din linie; toleranta tranzactiei legaturii se aplica numai cu LimitsConsumption = 1 si daca tipul ei
    -- nu e in @NoToleranceTypes (TransactionTypeId cu comportament care interzice toleranta).
    -- @CheckOnly = 1: nu scrie si nu arunca; intoarce liniile sursa fara disponibil (Requested, Available), ca apelantul sa spuna utilizatorului ce document
    -- a luat intre timp sursa. @CheckOnly = 0: fara disponibil arunca 50045; altfel legaturile trec in starea 2 (activa) si li se golesc DeactivatedAt,
    -- DeactivatedBy si documentul care le-a dezactivat. Intoarce numarul legaturilor reactivate.
    -- Starile legaturii (State): 0 inactiva, 1 ciorna (rezerva disponibilul), 2 activa. Masura (Measure): 1 cantitate, 2 valoare in moneda documentului,
    -- 3 valoare in lei, cea a sursei in tranzactia legaturii (core.TransactionTypeSource.Measure), ca la consum.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @@TRANCOUNT = 0
        THROW 50028, N'core.usp_DocumentLink_Reactivate se apelează doar în tranzacția documentului (3.6.2).', 1;

    DECLARE @Sources core.SourceDocumentList;
    INSERT INTO @Sources (SourceDocumentType, SourceDocumentId)
    SELECT DISTINCT d.SourceDocumentType, d.SourceDocumentId
    FROM core.DocumentLink AS d
    WHERE d.CompanyId = @CompanyId AND d.DeactivatedByDocumentType = @DeactivatedByDocumentType AND d.DeactivatedByDocumentId = @DeactivatedByDocumentId
      AND d.State = 0;
    IF EXISTS (SELECT 1 FROM @Sources)
        EXEC core.usp_DocumentLink_Lock @Sources = @Sources;

    -- Cererea pe linia sursa si grupul de consum, in masura liniei; toleranta e cea mai mica dintre ale tranzactiilor legaturilor ei.
    DECLARE @Request TABLE (
        SourceDocumentType varchar(40)   NOT NULL,
        SourceDocumentId   bigint        NOT NULL,
        SourceLineId       bigint        NULL,
        ConsumptionGroup   varchar(20)   NOT NULL,
        Measure            tinyint       NOT NULL,
        Total              decimal(19,6) NULL,
        Requested          decimal(19,6) NULL,
        TolerancePct       decimal(9,4)  NOT NULL,
        Limits             bit           NOT NULL
    );
    INSERT INTO @Request (SourceDocumentType, SourceDocumentId, SourceLineId, ConsumptionGroup, Measure, Total, Requested, TolerancePct, Limits)
    SELECT d.SourceDocumentType, d.SourceDocumentId, d.SourceLineId, d.ConsumptionGroup,
           s.Measure,
           MAX(CASE s.Measure WHEN 1 THEN l.SourceQty WHEN 2 THEN l.SourceAmount ELSE l.SourceAmountRon END),
           SUM(CASE s.Measure WHEN 1 THEN d.Qty WHEN 2 THEN d.Amount ELSE d.AmountRon END),
           MIN(CASE WHEN n.TransactionTypeId IS NOT NULL THEN 0 ELSE t.OverTolerancePct END),
           MAX(CAST(t.LimitsConsumption AS tinyint))
    FROM core.DocumentLink AS d
    JOIN core.TransactionType AS t ON t.Id = d.TransactionTypeId
    JOIN core.TransactionTypeSource AS s ON s.TransactionTypeId = d.TransactionTypeId AND s.SourceDocumentType = d.SourceDocumentType
    LEFT JOIN (SELECT DISTINCT x.Id AS TransactionTypeId FROM @NoToleranceTypes AS x) AS n ON n.TransactionTypeId = d.TransactionTypeId
    LEFT JOIN @Lines AS l ON l.SourceDocumentType = d.SourceDocumentType AND l.SourceDocumentId = d.SourceDocumentId
                         AND l.SourceLineId IS NOT DISTINCT FROM d.SourceLineId AND l.ConsumptionGroup = d.ConsumptionGroup
    WHERE d.CompanyId = @CompanyId AND d.DeactivatedByDocumentType = @DeactivatedByDocumentType AND d.DeactivatedByDocumentId = @DeactivatedByDocumentId
      AND d.State = 0
    GROUP BY d.SourceDocumentType, d.SourceDocumentId, d.SourceLineId, d.ConsumptionGroup, s.Measure;

    IF EXISTS (SELECT 1 FROM @Request WHERE Limits = 1 AND Total IS NULL)
        THROW 50021, N'Lipsește cantitatea sau valoarea liniei sursă.', 1;

    DECLARE @Over TABLE (SourceDocumentType varchar(40), SourceDocumentId bigint, SourceLineId bigint NULL, ConsumptionGroup varchar(20), Requested decimal(19,6),
        Available decimal(19,6));
    INSERT INTO @Over (SourceDocumentType, SourceDocumentId, SourceLineId, ConsumptionGroup, Requested, Available)
    SELECT r.SourceDocumentType, r.SourceDocumentId, r.SourceLineId, r.ConsumptionGroup, r.Requested, r.Total - ISNULL(c.Consumed, 0) - ISNULL(z.ClosedQty, 0)
    FROM @Request AS r
    OUTER APPLY (
        SELECT SUM(d.Qty) AS Qty, SUM(d.Amount) AS Amount, SUM(d.AmountRon) AS AmountRon
        FROM core.DocumentLink AS d
        WHERE d.SourceDocumentType = r.SourceDocumentType AND d.SourceDocumentId = r.SourceDocumentId
          AND d.SourceLineId IS NOT DISTINCT FROM r.SourceLineId AND d.ConsumptionGroup = r.ConsumptionGroup AND d.State IN (1, 2)) AS s
    CROSS APPLY (SELECT CASE r.Measure WHEN 1 THEN s.Qty WHEN 2 THEN s.Amount ELSE s.AmountRon END AS Consumed) AS c
    OUTER APPLY (
        SELECT z.ClosedQty
        FROM core.DocumentLineClosure AS z
        WHERE r.Measure = 1 AND z.SourceDocumentType = r.SourceDocumentType AND z.SourceLineId = r.SourceLineId
          AND z.ConsumptionGroup = r.ConsumptionGroup AND z.ReopenedAt IS NULL) AS z
    WHERE r.Limits = 1 AND r.Requested > r.Total - ISNULL(c.Consumed, 0) - ISNULL(z.ClosedQty, 0) + r.Total * r.TolerancePct / 100;

    IF @CheckOnly = 1
    BEGIN
        SELECT o.SourceDocumentType, o.SourceDocumentId, o.SourceLineId, o.ConsumptionGroup, o.Requested, o.Available
        FROM @Over AS o
        ORDER BY o.SourceDocumentType, o.SourceDocumentId, o.SourceLineId;
        RETURN;
    END;

    IF EXISTS (SELECT 1 FROM @Over)
    BEGIN
        DECLARE @OverMessage nvarchar(2048);
        SELECT TOP (1) @OverMessage = core.fn_ThrowMessage(CONCAT(N'Legătura nu se mai poate reactiva: cantitatea ei (', FORMAT(o.Requested, 'G29'), N') depășește disponibilul (',
            FORMAT(o.Available, 'G29'), N') pe linia ', ISNULL(CAST(o.SourceLineId AS nvarchar(20)), N'antet'), N' a documentului ', o.SourceDocumentType, N' ',
            o.SourceDocumentId, N'.'))
        FROM @Over AS o
        ORDER BY o.SourceDocumentType, o.SourceDocumentId, o.SourceLineId;
        THROW 50045, @OverMessage, 1;
    END;

    UPDATE core.DocumentLink
    SET State = 2, DeactivatedAt = NULL, DeactivatedBy = NULL, DeactivatedByDocumentType = NULL, DeactivatedByDocumentId = NULL
    WHERE CompanyId = @CompanyId AND DeactivatedByDocumentType = @DeactivatedByDocumentType AND DeactivatedByDocumentId = @DeactivatedByDocumentId AND State = 0;

    SELECT @@ROWCOUNT AS LinkCount;
END;
