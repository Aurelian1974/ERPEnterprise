CREATE OR ALTER PROCEDURE purch.usp_MrpDemand_Upsert
    @CompanyId int,
    @MrpRunId  uniqueidentifier,
    @RunAt     datetime2(3),
    @Rows      nvarchar(max)
AS
BEGIN
    -- O rulare MRP (02.04 A2 3.3, evenimentul NecesarCalculat): idempotenta pe MrpRunId; o rulare mai veche decat ultima primita se ignora; randurile active ale
    -- rularilor anterioare trec in „Inlocuita”. Intoarce numarul randurilor scrise.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    BEGIN TRANSACTION;
    IF EXISTS (SELECT 1 FROM purch.MrpDemand WITH (UPDLOCK, HOLDLOCK) WHERE CompanyId = @CompanyId AND (MrpRunId = @MrpRunId OR RunAt > @RunAt))
    BEGIN
        COMMIT;
        SELECT 0;
        RETURN;
    END;

    UPDATE purch.MrpDemand SET [State] = 2 WHERE CompanyId = @CompanyId AND [State] = 1;
    INSERT INTO purch.MrpDemand (CompanyId, MrpRunId, RunAt, ItemVariantId, WarehouseId, QtyBase, NeededBy, PlannedOrderRef)
    SELECT @CompanyId, @MrpRunId, @RunAt, ItemVariantId, WarehouseId, QtyBase, NeededBy, ISNULL(PlannedOrderRef, N'')
    FROM OPENJSON(@Rows) WITH (ItemVariantId int, WarehouseId int, QtyBase decimal(19,6), NeededBy date, PlannedOrderRef nvarchar(50));
    DECLARE @Count int = @@ROWCOUNT;
    COMMIT;

    SELECT @Count;
END;
