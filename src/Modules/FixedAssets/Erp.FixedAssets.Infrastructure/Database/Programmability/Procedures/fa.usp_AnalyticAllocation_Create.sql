CREATE OR ALTER PROCEDURE fa.usp_AnalyticAllocation_Create
    @CompanyId  int,
    @UserId     int,
    @Date       date,
    @Notes      nvarchar(500) = NULL
AS
BEGIN
    -- Nota de repartizare pe analitice (02.15 M4 3.1, pasul M4.1c; decizia din 10.12.2026), in tranzactia aplicatiei (SP-03): la activarea
    -- analiticelor pe o firma cu solduri, soldurile BOOK de pe contul sintetic trec pe analiticul fiecarei fise la data repartizarii. Documentul se
    -- creeaza direct validat, cu liniile previzualizarii care au analitic. 65406 firma nu tine analitice sau nicio fisa nu are analitic;
    -- 65407 exista deja o repartizare nestornata (soldurile ar fi mutate de doua ori). Intoarce Id-ul si RowVersion.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM fa.FixedAssetSettings WHERE CompanyId = @CompanyId AND (PlacementAccountAnalytics > 0 OR CustodyAccountAnalytics = 1))
        THROW 65406, N'Firma nu ține analitice pe loc sau gestiune; activați-le întâi în setările mijloacelor fixe.', 1;
    IF EXISTS (SELECT 1 FROM fa.AnalyticAllocation WITH (UPDLOCK, HOLDLOCK) WHERE CompanyId = @CompanyId AND Status = 3)
        THROW 65407, N'Există deja o repartizare pe analitice nestornată; stornați-o înainte de una nouă.', 1;

    DECLARE @Lines TABLE (AssetId bigint NOT NULL PRIMARY KEY, InventoryNumber nvarchar(30) NULL, Name nvarchar(200) NOT NULL,
        AssetGroupId int NOT NULL, CostCenterId int NULL, AccountAnalytic nvarchar(100) NULL, GrossValue decimal(19,4) NOT NULL,
        AccumulatedDepreciation decimal(19,4) NOT NULL, Impairment decimal(19,4) NOT NULL);
    INSERT INTO @Lines
    EXEC fa.usp_AnalyticAllocation_Preview @CompanyId = @CompanyId, @Date = @Date;

    IF NOT EXISTS (SELECT 1 FROM @Lines WHERE AccountAnalytic IS NOT NULL)
        THROW 65406, N'Nicio fișă cu sold nu are analiticul complet (locul sau gestiunea lipsesc); nu există nimic de repartizat.', 1;

    INSERT INTO fa.AnalyticAllocation (CompanyId, AllocationDate, Status, Notes, CreatedBy)
    VALUES (@CompanyId, @Date, 3, @Notes, @UserId);
    DECLARE @Id bigint = SCOPE_IDENTITY();

    INSERT INTO fa.AnalyticAllocationLine (AnalyticAllocationId, LineNumber, AssetId, AccountAnalytic, GrossValue, AccumulatedDepreciation, Impairment)
    SELECT @Id, ROW_NUMBER() OVER (ORDER BY InventoryNumber), AssetId, AccountAnalytic, GrossValue, AccumulatedDepreciation, Impairment
    FROM @Lines
    WHERE AccountAnalytic IS NOT NULL;

    SELECT Id, RowVersion FROM fa.AnalyticAllocation WHERE Id = @Id;
END;
