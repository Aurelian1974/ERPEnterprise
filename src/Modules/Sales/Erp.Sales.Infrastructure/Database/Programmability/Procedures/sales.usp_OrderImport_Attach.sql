CREATE OR ALTER PROCEDURE sales.usp_OrderImport_Attach
    @CompanyId    int,
    @MessageId    bigint,
    @SalesOrderId bigint = NULL,
    @Status       tinyint = NULL,
    @Lines        nvarchar(max) = NULL,
    @UserId       int
AS
BEGIN
    -- Leaga mesajul de comanda creata din el (V3 3.10): comanda primeste ImportMessageId, mesajul comanda si starea (1 creata · 2 confirmata automat),
    -- liniile de import linia comenzii cu numarul dat (@Lines: [{ ImportLineId, OrderLineNo, MatchStatus, ItemVariantId, UomId, PriceDiffPct }]; cele
    -- lipsa raman fara linie). MatchStatus/varianta/UM-ul scrise aici sunt rezolvarea liniei (ResolvedAt/By cand se schimba starea).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    BEGIN TRANSACTION;

    IF NOT EXISTS (SELECT 1 FROM sales.SalesOrderImportMessage AS m JOIN sales.SalesOrderImport AS i ON i.Id = m.ImportId
                   WHERE m.Id = @MessageId AND i.CompanyId = @CompanyId)
        THROW 52020, N'Mesajul de import nu există în firmă.', 1;

    IF @SalesOrderId IS NOT NULL
    BEGIN
        UPDATE sales.SalesOrder SET ImportMessageId = @MessageId WHERE Id = @SalesOrderId AND CompanyId = @CompanyId;
        UPDATE sales.SalesOrderImportMessage SET SalesOrderId = @SalesOrderId, [Status] = ISNULL(@Status, [Status]) WHERE Id = @MessageId;
    END
    ELSE IF @Status IS NOT NULL
        UPDATE sales.SalesOrderImportMessage SET [Status] = @Status WHERE Id = @MessageId;

    IF @Lines IS NOT NULL
        UPDATE il SET OrderLineId = ol.Id,
            ItemVariantId = ISNULL(x.ItemVariantId, il.ItemVariantId), UomId = ISNULL(x.UomId, il.UomId),
            PriceDiffPct = CASE WHEN x.OrderLineNo IS NULL THEN il.PriceDiffPct ELSE x.PriceDiffPct END,
            ResolvedAt = CASE WHEN x.MatchStatus IS NOT NULL AND x.MatchStatus <> il.MatchStatus THEN SYSUTCDATETIME() ELSE il.ResolvedAt END,
            ResolvedBy = CASE WHEN x.MatchStatus IS NOT NULL AND x.MatchStatus <> il.MatchStatus THEN @UserId ELSE il.ResolvedBy END,
            MatchStatus = ISNULL(x.MatchStatus, il.MatchStatus)
        FROM sales.SalesOrderImportLine AS il
        JOIN OPENJSON(@Lines) WITH (ImportLineId bigint, OrderLineNo smallint, MatchStatus tinyint, ItemVariantId int, UomId int, PriceDiffPct decimal(9,4)) AS x
            ON x.ImportLineId = il.Id
        LEFT JOIN sales.SalesOrderLine AS ol ON ol.SalesOrderId = (SELECT SalesOrderId FROM sales.SalesOrderImportMessage WHERE Id = @MessageId)
            AND ol.[LineNo] = x.OrderLineNo
        WHERE il.MessageId = @MessageId;
    COMMIT;
END;
