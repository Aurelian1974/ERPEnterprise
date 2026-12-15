CREATE OR ALTER PROCEDURE purch.usp_PurchaseRequest_RequestersOf
    @CompanyId    int,
    @DocumentType varchar(40),
    @DocumentId   bigint
AS
BEGIN
    -- Referatele de pe drumul unei comenzi sau al unui NIR (02.04 A2 5.2, ComandaFurnizorEmisa si ReceptieNIRValidata): se urca pe legaturile active si in ciorna ale
    -- Nucleului, document cu document (NIR <- comanda <- oferta <- cerere <- necesar <- referat), pana la referate; distinct pe fiecare nivel, ca sa nu se inmulteasca.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    CREATE TABLE #Doc (DocumentType varchar(40) COLLATE DATABASE_DEFAULT NOT NULL, DocumentId bigint NOT NULL, Depth tinyint NOT NULL,
                       PRIMARY KEY (DocumentType, DocumentId));
    INSERT INTO #Doc (DocumentType, DocumentId, Depth) VALUES (@DocumentType, @DocumentId, 0);

    DECLARE @Depth tinyint = 0;
    WHILE @Depth < 8
    BEGIN
        INSERT INTO #Doc (DocumentType, DocumentId, Depth)
        SELECT DISTINCT d.SourceDocumentType, d.SourceDocumentId, @Depth + 1
        FROM #Doc AS c
        JOIN core.DocumentLink AS d ON d.DestDocumentType = c.DocumentType AND d.DestDocumentId = c.DocumentId
        WHERE c.Depth = @Depth AND d.CompanyId = @CompanyId AND d.State IN (1, 2) AND d.SourceModule = 'purch'
          AND NOT EXISTS (SELECT 1 FROM #Doc AS x WHERE x.DocumentType = d.SourceDocumentType AND x.DocumentId = d.SourceDocumentId);
        IF @@ROWCOUNT = 0 BREAK;
        SET @Depth += 1;
    END;

    SELECT r.Id AS RequestId, r.Number, r.RequesterUserId
    FROM #Doc AS c
    JOIN purch.PurchaseRequest AS r ON r.Id = c.DocumentId AND r.CompanyId = @CompanyId
    JOIN core.[User] AS u ON u.Id = r.RequesterUserId AND u.IsActive = 1
    WHERE c.DocumentType = 'Purchasing.PurchaseRequest'
    ORDER BY r.Id;
END;
