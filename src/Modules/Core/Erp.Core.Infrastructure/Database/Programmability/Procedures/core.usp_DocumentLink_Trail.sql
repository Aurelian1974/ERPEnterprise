CREATE OR ALTER PROCEDURE core.usp_DocumentLink_Trail
    @DocumentType    varchar(40),
    @DocumentId      bigint,
    @IncludeInactive bit = 0,
    @CompanyId       int = NULL
AS
BEGIN
    -- Drumul unui document in ambele sensuri (02.01, 3.6.5 GetTrailAsync): sursele lui, sursele surselor... (Direction = -1) si
    -- documentele generate din el, din acestea... (Direction = 1), cel mult 10 niveluri. Parcurgerea e pe documente, nu pe linii:
    -- fiecare pereche de documente apare o data, cu cantitatea si valoarea insumate pe grupul de consum si tranzactie.
    -- Numerele si datele documentelor le adauga modulele care le detin. @CompanyId (cand e dat) limiteaza drumul la legaturile firmei.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Edge TABLE (
        Direction          smallint    NOT NULL,
        Depth              tinyint     NOT NULL,
        SourceModule       varchar(10) NOT NULL,
        SourceDocumentType varchar(40) NOT NULL,
        SourceDocumentId   bigint      NOT NULL,
        DestModule         varchar(10) NOT NULL,
        DestDocumentType   varchar(40) NOT NULL,
        DestDocumentId     bigint      NOT NULL,
        PRIMARY KEY (Direction, SourceDocumentType, SourceDocumentId, DestDocumentType, DestDocumentId)
    );
    DECLARE @Frontier TABLE (Direction smallint NOT NULL, DocumentType varchar(40) NOT NULL, DocumentId bigint NOT NULL,
        PRIMARY KEY (Direction, DocumentType, DocumentId));
    DECLARE @Visited TABLE (Direction smallint NOT NULL, DocumentType varchar(40) NOT NULL, DocumentId bigint NOT NULL,
        PRIMARY KEY (Direction, DocumentType, DocumentId));
    DECLARE @Next TABLE (Direction smallint NOT NULL, DocumentType varchar(40) NOT NULL, DocumentId bigint NOT NULL,
        PRIMARY KEY (Direction, DocumentType, DocumentId));

    INSERT INTO @Frontier VALUES (-1, @DocumentType, @DocumentId), (1, @DocumentType, @DocumentId);
    INSERT INTO @Visited SELECT Direction, DocumentType, DocumentId FROM @Frontier;

    DECLARE @Depth tinyint = 1;
    WHILE @Depth <= 10 AND EXISTS (SELECT 1 FROM @Frontier)
    BEGIN
        INSERT INTO @Edge (Direction, Depth, SourceModule, SourceDocumentType, SourceDocumentId, DestModule, DestDocumentType, DestDocumentId)
        SELECT DISTINCT f.Direction, @Depth, l.SourceModule, l.SourceDocumentType, l.SourceDocumentId, l.DestModule, l.DestDocumentType, l.DestDocumentId
        FROM @Frontier AS f
        JOIN core.DocumentLink AS l
          ON (f.Direction = 1 AND l.SourceDocumentType = f.DocumentType AND l.SourceDocumentId = f.DocumentId)
          OR (f.Direction = -1 AND l.DestDocumentType = f.DocumentType AND l.DestDocumentId = f.DocumentId)
        WHERE (@IncludeInactive = 1 OR l.State IN (1, 2))
          AND (@CompanyId IS NULL OR l.CompanyId = @CompanyId)
          AND NOT EXISTS (SELECT 1 FROM @Edge AS e
                          WHERE e.Direction = f.Direction AND e.SourceDocumentType = l.SourceDocumentType AND e.SourceDocumentId = l.SourceDocumentId
                            AND e.DestDocumentType = l.DestDocumentType AND e.DestDocumentId = l.DestDocumentId);

        DELETE FROM @Next;
        INSERT INTO @Next (Direction, DocumentType, DocumentId)
        SELECT DISTINCT e.Direction,
               CASE WHEN e.Direction = 1 THEN e.DestDocumentType ELSE e.SourceDocumentType END,
               CASE WHEN e.Direction = 1 THEN e.DestDocumentId ELSE e.SourceDocumentId END
        FROM @Edge AS e
        WHERE e.Depth = @Depth;

        DELETE n FROM @Next AS n
        WHERE EXISTS (SELECT 1 FROM @Visited AS v WHERE v.Direction = n.Direction AND v.DocumentType = n.DocumentType AND v.DocumentId = n.DocumentId);

        INSERT INTO @Visited SELECT Direction, DocumentType, DocumentId FROM @Next;
        DELETE FROM @Frontier;
        INSERT INTO @Frontier SELECT Direction, DocumentType, DocumentId FROM @Next;
        SET @Depth += 1;
    END;

    SELECT e.Direction, e.Depth, e.SourceModule, e.SourceDocumentType, e.SourceDocumentId, e.DestModule, e.DestDocumentType, e.DestDocumentId,
           l.ConsumptionGroup, l.TransactionTypeId, t.Code AS TransactionCode, t.Name AS TransactionName, MAX(l.State) AS State,
           SUM(l.Qty) AS Qty, SUM(l.Amount) AS Amount, SUM(l.AmountRon) AS AmountRon
    FROM @Edge AS e
    JOIN core.DocumentLink AS l
      ON l.SourceDocumentType = e.SourceDocumentType AND l.SourceDocumentId = e.SourceDocumentId
     AND l.DestDocumentType = e.DestDocumentType AND l.DestDocumentId = e.DestDocumentId
     AND (@IncludeInactive = 1 OR l.State IN (1, 2))
     AND (@CompanyId IS NULL OR l.CompanyId = @CompanyId)
    JOIN core.TransactionType AS t ON t.Id = l.TransactionTypeId
    GROUP BY e.Direction, e.Depth, e.SourceModule, e.SourceDocumentType, e.SourceDocumentId, e.DestModule, e.DestDocumentType, e.DestDocumentId,
             l.ConsumptionGroup, l.TransactionTypeId, t.Code, t.Name
    ORDER BY e.Direction, e.Depth, e.SourceDocumentType, e.SourceDocumentId, e.DestDocumentType, e.DestDocumentId;
END;
