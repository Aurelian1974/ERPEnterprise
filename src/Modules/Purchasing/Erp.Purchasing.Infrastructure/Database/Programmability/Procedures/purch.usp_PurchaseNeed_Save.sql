CREATE OR ALTER PROCEDURE purch.usp_PurchaseNeed_Save
    @CompanyId         int,
    @TransactionTypeId int,
    @DocDate           date,
    @HorizonDate       date,
    @ParamsJson        nvarchar(max),
    @Lines             nvarchar(max),
    @UserId            int
AS
BEGIN
    -- Necesarul calculat (02.04 A2 4.2 pasul 8): ciorna noua cu liniile si sursele din referate; ciorna anterioara a aceluiasi utilizator se anuleaza (legaturile ei
    -- in ciorna le elibereaza handlerul). Calculele simultane ale firmei se serializeaza pe PN:{CompanyId} (53109 la depasirea asteptarii).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    BEGIN TRANSACTION;
    DECLARE @Resource nvarchar(255) = CONCAT(N'PN:', @CompanyId), @Lock int;
    EXEC @Lock = sp_getapplock @Resource = @Resource, @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 15000;
    IF @Lock < 0
        THROW 53109, N'Un alt calcul de necesar al firmei e în curs; reîncercați.', 1;

    INSERT INTO purch.PurchaseNeed (CompanyId, DocDate, TransactionTypeId, HorizonDate, ParamsJson, CalculatedBy)
    VALUES (@CompanyId, @DocDate, @TransactionTypeId, @HorizonDate, @ParamsJson, @UserId);
    DECLARE @Id bigint = SCOPE_IDENTITY();

    INSERT INTO purch.PurchaseNeedLine (NeedId, LineNumber, ItemVariantId, Description, WarehouseId, NeededBy, Origin, QtyBase, PurchaseUomId, UomFactor,
        ProjectedMinQty, ProjectedAtHorizonQty, MinQty, MaxQty, ReorderQty, OnOrderQty, PartnerId, UnitPrice, CurrencyCode, DiscountPct, PriceSource, BuyerUserId,
        [Action], MrpDemandId, Notes)
    SELECT @Id, LineNumber, ItemVariantId, Description, WarehouseId, NeededBy, Origin, QtyBase, PurchaseUomId, ISNULL(UomFactor, 1), ProjectedMinQty,
           ProjectedAtHorizonQty, MinQty, MaxQty, ReorderQty, OnOrderQty, PartnerId, UnitPrice, CurrencyCode, ISNULL(DiscountPct, 0), PriceSource, BuyerUserId,
           [Action], MrpDemandId, Notes
    FROM OPENJSON(@Lines) WITH (LineNumber smallint, ItemVariantId int, Description nvarchar(300), WarehouseId int, NeededBy date, Origin tinyint,
        QtyBase decimal(19,6), PurchaseUomId int, UomFactor decimal(19,6), ProjectedMinQty decimal(19,6), ProjectedAtHorizonQty decimal(19,6), MinQty decimal(19,6),
        MaxQty decimal(19,6), ReorderQty decimal(19,6), OnOrderQty decimal(19,6), PartnerId int, UnitPrice decimal(19,6), CurrencyCode char(3), DiscountPct decimal(9,4),
        PriceSource tinyint, BuyerUserId int, [Action] tinyint '$.Action', MrpDemandId bigint, Notes nvarchar(500));

    INSERT INTO purch.PurchaseNeedLineSource (NeedLineId, RequestId, RequestLineId, QtyBase)
    SELECT nl.Id, s.RequestId, s.RequestLineId, s.QtyBase
    FROM OPENJSON(@Lines) WITH (LineNumber smallint, Sources nvarchar(max) AS JSON) AS j
    CROSS APPLY OPENJSON(j.Sources) WITH (RequestId bigint, RequestLineId bigint, QtyBase decimal(19,6)) AS s
    JOIN purch.PurchaseNeedLine AS nl ON nl.NeedId = @Id AND nl.LineNumber = j.LineNumber;
    COMMIT;

    SELECT @Id;
END;
