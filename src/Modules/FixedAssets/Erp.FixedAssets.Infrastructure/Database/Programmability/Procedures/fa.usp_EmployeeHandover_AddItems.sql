CREATE OR ALTER PROCEDURE fa.usp_EmployeeHandover_AddItems
    @CompanyId   int,
    @Id          bigint,
    @EmployeeId  int,
    @Added       int = 0 OUTPUT
AS
BEGIN
    -- Pozitiile predarii la plecare (02.15 M6 3.5; pasii M6.6 si 5.1): ce are persoana acum si nu e inca pe predare. Folosita la deschidere si la
    -- adaugarea bunurilor primite dupa deschidere (o dare ulterioara se adauga, fara anularea si redeschiderea predarii). O pozitie e in curs cat timp
    -- nu are document sau documentul ei nu e validat; dupa validare bunul a plecat de la persoana. Mijlocul fix: in raspunderea persoanei, fara pozitie
    -- in curs. Obiectul de inventar: cantitatea din folosinta minus pozitiile in curs (valoarea, la fel). Bunul tertilor: in grija persoanei, fara
    -- pozitie. Fara set de rezultate; @Added = pozitiile adaugate.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Pending TABLE (AssetId bigint NULL, InUseRecordId bigint NULL, Quantity decimal(19,6) NOT NULL, Value decimal(19,2) NOT NULL);
    INSERT INTO @Pending (AssetId, InUseRecordId, Quantity, Value)
    SELECT i.AssetId, i.InUseRecordId, i.Quantity, i.Value
    FROM fa.EmployeeHandoverItem AS i
    LEFT JOIN fa.AssetTransfer AS t ON i.ResolutionDocumentType = 'FixedAssets.AssetTransfer' AND t.Id = i.ResolutionDocumentId
    LEFT JOIN fa.AssetDisposal AS d ON i.ResolutionDocumentType = 'FixedAssets.AssetDisposal' AND d.Id = i.ResolutionDocumentId
    LEFT JOIN fa.InUseOperation AS o ON i.ResolutionDocumentType IN ('FixedAssets.InUseTransfer', 'FixedAssets.InUseReturn', 'FixedAssets.InUseWriteOff')
                                       AND o.Id = i.ResolutionDocumentId
    WHERE i.EmployeeHandoverId = @Id AND i.ThirdPartyAssetId IS NULL AND COALESCE(t.Status, d.Status, o.Status, 0) <> 3;

    SET @Added = 0;

    INSERT INTO fa.EmployeeHandoverItem (EmployeeHandoverId, AssetId, Quantity, Value)
    SELECT @Id, a.Id, 1, ISNULL(v.GrossValue, 0)
    FROM fa.AssetPlacement AS p
    JOIN fa.Asset AS a ON a.Id = p.AssetId AND a.CompanyId = @CompanyId
    LEFT JOIN fa.vw_AssetBookBalance AS v WITH (NOEXPAND) ON v.AssetId = a.Id AND v.BookCode = 'BOOK'
    WHERE p.ResponsibleEmployeeId = @EmployeeId AND p.ValidTo IS NULL AND a.Status IN (1, 2, 3, 4)
      AND NOT EXISTS (SELECT 1 FROM @Pending AS x WHERE x.AssetId = a.Id);
    SET @Added += @@ROWCOUNT;

    INSERT INTO fa.EmployeeHandoverItem (EmployeeHandoverId, InUseRecordId, Quantity, Value)
    SELECT @Id, c.Id, c.Quantity - ISNULL(x.Quantity, 0), c.Value - ISNULL(x.Value, 0)
    FROM (SELECT r.Id, SUM(m.QuantityDelta) AS Quantity, SUM(m.ValueDelta) AS Value
          FROM fa.InUseRecord AS r
          JOIN fa.InUseMovement AS m ON m.InUseRecordId = r.Id
          WHERE r.CompanyId = @CompanyId AND r.EmployeeId = @EmployeeId
          GROUP BY r.Id
          HAVING SUM(m.QuantityDelta) <> 0) AS c
    LEFT JOIN (SELECT InUseRecordId, SUM(Quantity) AS Quantity, SUM(Value) AS Value
               FROM @Pending WHERE InUseRecordId IS NOT NULL GROUP BY InUseRecordId) AS x ON x.InUseRecordId = c.Id
    WHERE c.Quantity - ISNULL(x.Quantity, 0) > 0;
    SET @Added += @@ROWCOUNT;

    INSERT INTO fa.EmployeeHandoverItem (EmployeeHandoverId, ThirdPartyAssetId, Quantity, Value)
    SELECT @Id, b.Id, 1, b.DeclaredValue
    FROM fa.ThirdPartyAsset AS b
    WHERE b.CompanyId = @CompanyId AND b.EmployeeId = @EmployeeId AND b.Status = 1
      AND NOT EXISTS (SELECT 1 FROM fa.EmployeeHandoverItem AS i WHERE i.EmployeeHandoverId = @Id AND i.ThirdPartyAssetId = b.Id);
    SET @Added += @@ROWCOUNT;
END;
