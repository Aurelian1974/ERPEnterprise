CREATE OR ALTER PROCEDURE inv.usp_Availability_Projected
    @CompanyId     int,
    @WarehouseId   int,
    @DepotId       int = NULL,
    @ItemVariantId int,
    @From          date,
    @Days          int = 30,
    @External      inv.tt_ProjectedFlow READONLY
AS
BEGIN
    -- Disponibilul proiectat pe zile (02.05, S5 3.4; IStockLedger.GetProjectedAvailabilityAsync, macheta s5-04), calculat la cerere, fara blocare:
    --   Proiectat(z) = Disponibil azi + Σ intrari asteptate cu data ≤ z − Σ cereri in asteptare cu data ceruta ≤ z − Σ rezervari provizorii ≤ z.
    -- Intrarile interne: transferurile in tranzit spre gestiune (data asteptata sau, lipsa, data expedierii). Iesirile interne: cantitatea in
    -- asteptare a rezervarilor ferme si rezervarile provizorii deschise (rezervarile ferme acoperite sunt deja scazute din disponibilul de azi).
    -- Fluxurile externe (@External: comenzile la furnizor, comenzile de vanzare nerezervate, ordinele de productie) le aduce apelantul.
    -- Fluxurile cu data inaintea primei zile intra in prima zi. Intoarce zilele, apoi fluxurile, apoi disponibilul de azi.
    -- Cifrele (SP-29): transferul (TransitShipment.Status) 1 trimis, 2 primit partial; documentul de primire (rd.Status) 2 validat; diferenta (DifferenceResolution)
    -- 2 retur, 3 lipsa imputabila, 4 lipsa neimputabila, 5 plus (1 = ramane in tranzit, nu intra); rezervarea (Kind) 1 ferma, 2 provizorie, (Status) 1 activa,
    -- 2 in asteptare, 3 partial livrata, 7 neacoperita; fluxul (#Flows.Kind) 1 transfer, 2 cerere in asteptare, 3 rezervare provizorie, 4 comanda la furnizor,
    -- 5 comanda de vanzare, 6 ordin de productie, 7 alta sursa.
    -- Soldul se cauta cu firma in filtru, pe IX_Stock_ItemVariantId (CompanyId, ItemVariantId) (SQL-16c, R151).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @To date = DATEADD(DAY, @Days - 1, @From);

    -- Disponibilul de azi: cheia gestiunii (cu depozitul dat) sau suma depozitelor ei.
    DECLARE @Available decimal(19,6) = ISNULL((
        SELECT SUM(a.Available)
        FROM (SELECT DISTINCT DepotKey FROM inv.Stock WHERE CompanyId = @CompanyId AND WarehouseId = @WarehouseId AND ItemVariantId = @ItemVariantId
              UNION SELECT DepotKey FROM inv.ReservationBalance WHERE WarehouseId = @WarehouseId AND ItemVariantId = @ItemVariantId) AS k
        CROSS APPLY inv.ufn_StockKeyAvailability(@WarehouseId, k.DepotKey, @ItemVariantId, NULL) AS a
        WHERE @DepotId IS NULL OR k.DepotKey = @DepotId), 0);
    IF NOT EXISTS (SELECT 1 FROM inv.Warehouse WHERE Id = @WarehouseId AND CompanyId = @CompanyId)
        SET @Available = 0;

    CREATE TABLE #Flows (FlowDate date NOT NULL, Incoming decimal(19,6) NOT NULL, Outgoing decimal(19,6) NOT NULL, Kind tinyint NOT NULL,
        Reference nvarchar(100) COLLATE DATABASE_DEFAULT NULL, IsFlagged bit NOT NULL);

    INSERT INTO #Flows
    SELECT COALESCE(s.ExpectedDate, s.ShippedDate), np.QtyBase - ISNULL(x.Consumed, 0), 0, 1, CONCAT(N'NP ', d.Number), 0
    FROM inv.TransitShipment AS s
    JOIN inv.StockDocument AS d ON d.Id = s.NpDocumentId
    JOIN inv.StockDocumentLine AS np ON np.DocumentId = s.NpDocumentId AND np.ItemVariantId = @ItemVariantId
    OUTER APPLY (SELECT SUM(nr.ReceivedQtyBase + CASE WHEN nr.DifferenceResolution IN (2, 3, 4, 5) THEN nr.DifferenceQtyBase ELSE 0 END) AS Consumed
                 FROM inv.StockDocumentLine AS nr JOIN inv.StockDocument AS rd ON rd.Id = nr.DocumentId
                 WHERE nr.ShipmentLineId = np.Id AND rd.Status = 2 AND rd.IsReversal = 0) AS x
    WHERE s.CompanyId = @CompanyId AND s.ToWarehouseId = @WarehouseId AND s.Status IN (1, 2) AND (@DepotId IS NULL OR ISNULL(s.ToDepotId, 0) = @DepotId)
      AND np.QtyBase - ISNULL(x.Consumed, 0) > 0;

    INSERT INTO #Flows
    SELECT r.RequiredDate, 0, CASE WHEN r.Kind = 1 THEN r.QtyWaiting ELSE r.QtyReserved - r.QtyConsumed - r.QtyReleased END, CASE WHEN r.Kind = 1 THEN 2 ELSE 3 END,
        CONCAT(r.SourceDocumentType, N' ', r.SourceDocumentId), 0
    FROM inv.Reservation AS r
    WHERE r.CompanyId = @CompanyId AND r.WarehouseId = @WarehouseId AND r.ItemVariantId = @ItemVariantId AND r.Status IN (1, 2, 3, 7)
      AND (@DepotId IS NULL OR r.DepotKey = @DepotId)
      AND ((r.Kind = 1 AND r.QtyWaiting > 0) OR (r.Kind = 2 AND r.QtyReserved - r.QtyConsumed - r.QtyReleased > 0));

    INSERT INTO #Flows SELECT FlowDate, Incoming, Outgoing, Kind, Reference, IsFlagged FROM @External;

    UPDATE #Flows SET FlowDate = @From WHERE FlowDate < @From;
    DELETE FROM #Flows WHERE FlowDate > @To;

    WITH Days AS (
        SELECT TOP (@Days) DATEADD(DAY, ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) - 1, @From) AS [Day]
        FROM sys.all_objects
    ),
    Totals AS (
        SELECT d.[Day], ISNULL(SUM(f.Incoming), 0) AS Incoming, ISNULL(SUM(f.Outgoing), 0) AS Outgoing
        FROM Days AS d LEFT JOIN #Flows AS f ON f.FlowDate = d.[Day]
        GROUP BY d.[Day]
    )
    SELECT [Day], CAST(Incoming AS decimal(19,6)) AS Incoming, CAST(Outgoing AS decimal(19,6)) AS Outgoing,
        CAST(@Available + SUM(Incoming - Outgoing) OVER (ORDER BY [Day] ROWS UNBOUNDED PRECEDING) AS decimal(19,6)) AS Projected
    FROM Totals
    ORDER BY [Day];

    SELECT FlowDate, Kind, Reference, Incoming, Outgoing, IsFlagged FROM #Flows ORDER BY FlowDate, Kind, Reference;

    SELECT @Available AS Available;
END;
