CREATE OR ALTER FUNCTION fa.tvf_AssetCountSnapshot (@AssetCountId bigint)
RETURNS TABLE
AS
RETURN
    -- Instantaneul inventarului la data lui (02.15 M7 2, regula 1; pasul M7.1): ce ar trebui sa fie, unde si la cine, din jurnale. Folosit la pornire,
    -- la reimprospatarea liniilor nescanate si la avertismentul „evidenta s-a schimbat dupa instantaneu”.
    --  1 mijloacele fixe intrate pana la data si neiesite la ea (o iesire ulterioara datei le lasa in lista, M7 4.3), fara componente (sunt in fisa
    --    parintelui) si fara grupele de obiecte de inventar; locul si persoana din plasarea valabila la data; valoarea contabila neta BOOK din jurnal,
    --    cu amortizarea lunii inventarului numai cand data e ultima zi a lunii, altfel cea de la sfarsitul lunii anterioare (raspunsul 12 al
    --    contabilului, plan 5.1: valoarea se regaseste in balanta);
    --    necorporalele, terenurile si investitiile in curs se verifica documentar (regula 6); conservarea la data e marcata;
    --  2 pozitiile de obiecte de inventar cu cantitate in folosinta la data (fa.InUseMovement), cu valoarea lor;
    --  3 bunurile tertilor primite pana la data si nerestituite la ea (cele anulate nu).
    -- Perimetrul: locatiile (fara randuri = toate; o pozitie sau un bun fara locatie intra numai in perimetrul complet) si grupele (numai mijloacele fixe).
    SELECT CAST(1 AS tinyint) AS LineKind, a.Id AS AssetId, CAST(NULL AS bigint) AS InUseRecordId, CAST(NULL AS bigint) AS ThirdPartyAssetId,
           CAST(a.InventoryNumber AS nvarchar(40)) AS LabelCode, a.Name, p.LocationId AS ExpectedLocationId, p.ResponsibleEmployeeId AS ExpectedEmployeeId,
           CAST(1 AS decimal(19,6)) AS ExpectedQuantity, CAST(ISNULL(v.NetValue, 0) AS decimal(19,2)) AS BookValue,
           CAST(CASE WHEN g.Nature IN (2, 3, 4) THEN 2 ELSE 1 END AS tinyint) AS CheckMode,
           CAST(CASE WHEN cn.AssetId IS NULL THEN 0 ELSE 1 END AS bit) AS IsConserved
    FROM fa.AssetCount AS c
    JOIN fa.Asset AS a ON a.CompanyId = c.CompanyId
    JOIN fa.AssetGroup AS g ON g.Id = a.AssetGroupId
    OUTER APPLY (SELECT TOP (1) pl.LocationId, pl.ResponsibleEmployeeId
                 FROM fa.AssetPlacement AS pl
                 WHERE pl.AssetId = a.Id AND pl.ValidFrom <= c.CountDate AND (pl.ValidTo IS NULL OR pl.ValidTo > c.CountDate)
                 ORDER BY pl.ValidFrom DESC, pl.Id DESC) AS p
    OUTER APPLY (SELECT SUM(l.GrossDelta - l.DepreciationDelta - l.ImpairmentDelta) AS NetValue
                 FROM fa.AssetLedger AS l
                 WHERE l.AssetId = a.Id AND l.BookCode = 'BOOK' AND l.PeriodDate <= c.CountDate
                   AND (l.MovementType <> 'DEPRECIATION' OR l.PeriodDate < DATEFROMPARTS(YEAR(c.CountDate), MONTH(c.CountDate), 1)
                        OR c.CountDate = EOMONTH(c.CountDate))) AS v
    OUTER APPLY (SELECT TOP (1) cl.AssetId
                 FROM fa.AssetConservationLine AS cl
                 JOIN fa.AssetConservation AS s ON s.Id = cl.AssetConservationId
                 WHERE cl.AssetId = a.Id AND s.ConservationKind = 'START' AND s.Status = 3 AND s.DocumentDate <= c.CountDate
                   AND NOT EXISTS (SELECT 1 FROM fa.AssetConservation AS e
                                   WHERE e.SourceConservationId = s.Id AND e.ConservationKind = 'END' AND e.Status = 3 AND e.DocumentDate <= c.CountDate)) AS cn
    WHERE c.Id = @AssetCountId AND c.IncludeAssets = 1
      AND a.Status IN (1, 2, 3, 4, 8) AND a.ParentAssetId IS NULL AND g.Nature <> 5
      AND a.IntakeDate <= c.CountDate AND (a.DisposalDate IS NULL OR a.DisposalDate > c.CountDate)
      AND (NOT EXISTS (SELECT 1 FROM fa.AssetCountLocation AS x WHERE x.AssetCountId = c.Id)
           OR EXISTS (SELECT 1 FROM fa.AssetCountLocation AS x WHERE x.AssetCountId = c.Id AND x.LocationId = p.LocationId))
      AND (NOT EXISTS (SELECT 1 FROM fa.AssetCountGroup AS y WHERE y.AssetCountId = c.Id)
           OR EXISTS (SELECT 1 FROM fa.AssetCountGroup AS y WHERE y.AssetCountId = c.Id AND y.AssetGroupId = a.AssetGroupId))
    UNION ALL
    SELECT CAST(2 AS tinyint), NULL, r.Id, NULL, CAST(ISNULL(r.IndividualNumber, i.Code) AS nvarchar(40)), i.Name, r.LocationId, r.EmployeeId,
           q.Quantity, CAST(q.Value AS decimal(19,2)), CAST(1 AS tinyint), CAST(0 AS bit)
    FROM fa.AssetCount AS c
    JOIN fa.InUseRecord AS r ON r.CompanyId = c.CompanyId
    JOIN core.Item AS i ON i.Id = r.ItemId
    CROSS APPLY (SELECT SUM(m.QuantityDelta) AS Quantity, SUM(m.ValueDelta) AS Value
                 FROM fa.InUseMovement AS m
                 WHERE m.InUseRecordId = r.Id AND m.MovementDate <= c.CountDate) AS q
    WHERE c.Id = @AssetCountId AND c.IncludeInUse = 1 AND q.Quantity > 0
      AND (NOT EXISTS (SELECT 1 FROM fa.AssetCountLocation AS x WHERE x.AssetCountId = c.Id)
           OR EXISTS (SELECT 1 FROM fa.AssetCountLocation AS x WHERE x.AssetCountId = c.Id AND x.LocationId = r.LocationId))
    UNION ALL
    SELECT CAST(3 AS tinyint), NULL, NULL, t.Id, CAST(ISNULL(t.InventoryNumber, CONCAT(N'BT-', t.Id)) AS nvarchar(40)), t.Name, t.LocationId, t.EmployeeId,
           CAST(1 AS decimal(19,6)), t.DeclaredValue, CAST(1 AS tinyint), CAST(0 AS bit)
    FROM fa.AssetCount AS c
    JOIN fa.ThirdPartyAsset AS t ON t.CompanyId = c.CompanyId
    WHERE c.Id = @AssetCountId AND c.IncludeThirdParty = 1
      AND t.Status IN (1, 2) AND t.ReceivedOn <= c.CountDate AND (t.ReturnedOn IS NULL OR t.ReturnedOn > c.CountDate)
      AND (NOT EXISTS (SELECT 1 FROM fa.AssetCountLocation AS x WHERE x.AssetCountId = c.Id)
           OR EXISTS (SELECT 1 FROM fa.AssetCountLocation AS x WHERE x.AssetCountId = c.Id AND x.LocationId = t.LocationId));
