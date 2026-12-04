CREATE OR ALTER PROCEDURE sales.usp_DeliveryPlan_Save
    @CompanyId        int,
    @Id               bigint = NULL,
    @Number           nvarchar(30) = NULL,
    @PlanDate         date,
    @WarehouseId      int,
    @VehicleId        int = NULL,
    @DriverUserId     int = NULL,
    @DriverName       nvarchar(100) = NULL,
    @CarrierPartnerId int = NULL,
    @TrailerNo        nvarchar(15) = NULL,
    @Note             nvarchar(500) = NULL,
    @NoteIds          nvarchar(max),
    @DeliveryOrderIds nvarchar(max) = NULL,
    @RowVersion       binary(8) = NULL,
    @UserId           int
AS
BEGIN
    -- Planul de livrare (02.03, V4 3.4): ziua, gestiunea, vehiculul sau transportatorul, soferul si avizele in ordinea opririlor (@NoteIds, JSON); opririle
    -- se refac din avize: avizele consecutive ale aceluiasi client si punct de livrare sunt o oprire. Dispozitiile (@DeliveryOrderIds) primesc planul.
    -- Doar planul Planificat sau Incarcat se modifica (52351); avizele sunt validate, nestornate, din gestiunea planului si din niciun alt plan deschis
    -- (52360). Acelasi vehicul pe doua planuri neincheiate in aceeasi zi: 52365. Masa si valoarea se recalculeaza. Lipsa (52020); versiune (52017).
    -- Intoarce Id si RowVersion.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    BEGIN TRANSACTION;

    IF @Id IS NOT NULL
    BEGIN
        DECLARE @Status tinyint, @Current binary(8);
        SELECT @Status = [Status], @Current = RowVersion FROM sales.DeliveryPlan WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
        IF @Status IS NULL
            THROW 52020, N'Planul de livrare nu există în firmă.', 1;
        IF @RowVersion IS NULL OR @Current <> @RowVersion
            THROW 52017, N'Planul a fost schimbat de alt utilizator; reîncărcați datele.', 1;
        IF @Status NOT IN (1, 3)
            THROW 52351, N'Planul plecat sau încheiat nu se mai modifică.', 1;
    END;

    IF @VehicleId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sales.Vehicle WHERE Id = @VehicleId AND CompanyId = @CompanyId AND IsActive = 1)
        THROW 52018, N'Vehiculul nu există sau nu este activ.', 1;
    IF @VehicleId IS NOT NULL AND EXISTS (SELECT 1 FROM sales.DeliveryPlan WITH (UPDLOCK, HOLDLOCK)
                                          WHERE CompanyId = @CompanyId AND VehicleId = @VehicleId AND PlanDate = @PlanDate AND [Status] <> 4
                                            AND Id <> ISNULL(@Id, 0))
        THROW 52365, N'Vehiculul are deja un plan neîncheiat în aceeași zi.', 1;

    DECLARE @N TABLE (Seq int IDENTITY(1,1) PRIMARY KEY, NoteId bigint);
    INSERT INTO @N (NoteId) SELECT TRY_CAST([value] AS bigint) FROM OPENJSON(@NoteIds) ORDER BY CAST([key] AS int);
    IF EXISTS (SELECT 1 FROM @N AS n LEFT JOIN sales.SalesDeliveryNote AS d WITH (UPDLOCK) ON d.Id = n.NoteId AND d.CompanyId = @CompanyId
               WHERE d.Id IS NULL OR d.IsReversal = 1 OR d.[Status] NOT IN (3, 6) OR d.WarehouseId <> @WarehouseId
                  OR (d.DeliveryPlanId IS NOT NULL AND d.DeliveryPlanId <> ISNULL(@Id, 0)
                      AND EXISTS (SELECT 1 FROM sales.DeliveryPlan AS p WHERE p.Id = d.DeliveryPlanId AND p.[Status] <> 4)))
        THROW 52360, N'Planul ia avize validate, nestornate, din gestiunea planului, care nu sunt în alt plan deschis.', 1;

    IF @Id IS NULL
    BEGIN
        INSERT INTO sales.DeliveryPlan (CompanyId, Number, PlanDate, WarehouseId, VehicleId, DriverUserId, DriverName, CarrierPartnerId, TrailerNo, Note,
            CreatedBy)
        VALUES (@CompanyId, @Number, @PlanDate, @WarehouseId, @VehicleId, @DriverUserId, @DriverName, @CarrierPartnerId, @TrailerNo, @Note, @UserId);
        SET @Id = SCOPE_IDENTITY();
    END
    ELSE
        UPDATE sales.DeliveryPlan SET PlanDate = @PlanDate, VehicleId = @VehicleId, DriverUserId = @DriverUserId, DriverName = @DriverName,
            CarrierPartnerId = @CarrierPartnerId, TrailerNo = @TrailerNo, Note = @Note, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        WHERE Id = @Id;

    -- Avizele si opririle: cele scoase ies din plan; opririle se refac.
    UPDATE sales.SalesDeliveryNote SET DeliveryPlanId = NULL, DeliveryPlanStopId = NULL
    WHERE DeliveryPlanId = @Id AND Id NOT IN (SELECT NoteId FROM @N);
    UPDATE sales.SalesDeliveryNote SET DeliveryPlanStopId = NULL WHERE DeliveryPlanId = @Id;
    DELETE FROM sales.DeliveryPlanStop WHERE PlanId = @Id;

    WITH Ordered AS (
        SELECT n.Seq, n.NoteId, d.PartnerId, d.DeliveryPointId,
               CASE WHEN LAG(d.PartnerId) OVER (ORDER BY n.Seq) = d.PartnerId
                         AND ISNULL(LAG(d.DeliveryPointId) OVER (ORDER BY n.Seq), -1) = ISNULL(d.DeliveryPointId, -1) THEN 0 ELSE 1 END AS IsNewStop
        FROM @N AS n JOIN sales.SalesDeliveryNote AS d ON d.Id = n.NoteId
    ), Stops AS (
        SELECT NoteId, PartnerId, DeliveryPointId, SUM(IsNewStop) OVER (ORDER BY Seq ROWS UNBOUNDED PRECEDING) AS StopSeq FROM Ordered
    )
    SELECT * INTO #Stops FROM Stops;

    INSERT INTO sales.DeliveryPlanStop (PlanId, Seq, PartnerId, DeliveryPointId)
    SELECT @Id, StopSeq, MIN(PartnerId), MIN(DeliveryPointId) FROM #Stops GROUP BY StopSeq;

    UPDATE d SET DeliveryPlanId = @Id, DeliveryPlanStopId = st.Id
    FROM sales.SalesDeliveryNote AS d
    JOIN #Stops AS s ON s.NoteId = d.Id
    JOIN sales.DeliveryPlanStop AS st ON st.PlanId = @Id AND st.Seq = s.StopSeq;

    UPDATE sales.DeliveryOrder SET DeliveryPlanId = NULL WHERE DeliveryPlanId = @Id
        AND Id NOT IN (SELECT TRY_CAST([value] AS bigint) FROM OPENJSON(ISNULL(@DeliveryOrderIds, N'[]')));
    UPDATE sales.DeliveryOrder SET DeliveryPlanId = @Id
    WHERE CompanyId = @CompanyId AND WarehouseId = @WarehouseId AND [Status] NOT IN (4, 9)
      AND Id IN (SELECT TRY_CAST([value] AS bigint) FROM OPENJSON(ISNULL(@DeliveryOrderIds, N'[]')));

    UPDATE p SET TotalGrossWeightKg = ISNULL(x.Kg, 0), TotalValueRon = ISNULL(x.Value, 0)
    FROM sales.DeliveryPlan AS p
    OUTER APPLY (SELECT SUM(d.GrossWeightKg) AS Kg, SUM(d.TotalAmountRon) AS Value FROM sales.SalesDeliveryNote AS d WHERE d.DeliveryPlanId = p.Id) AS x
    WHERE p.Id = @Id;

    COMMIT;
    SELECT Id, RowVersion FROM sales.DeliveryPlan WHERE Id = @Id;
END;
