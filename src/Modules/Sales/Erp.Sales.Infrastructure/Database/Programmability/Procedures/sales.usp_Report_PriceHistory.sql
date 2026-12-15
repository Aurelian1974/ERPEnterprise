CREATE OR ALTER PROCEDURE sales.usp_Report_PriceHistory
    @CompanyId     int,
    @PartnerId     int,
    @From          date,
    @To            date,
    @ItemVariantId int = NULL,
    @PriceListId   int = NULL,
    @Today         date,
    @AgentId       int = NULL,
    @Team          bit = 0
AS
BEGIN
    -- Istoricul preturilor pe client (02.03, V7 10): liniile de articol ale facturilor validate (fara stornari si avansuri) dintre @From si @To, cu pretul
    -- facturat in moneda facturii si pretul net in lei pe UM de baza, fata de pretul de baza curent din lista clientului (@PriceListId, varianta inaintea
    -- modelului, linia temporara inaintea celei permanente). @AgentId restrange la facturile agentului, cu @Team si la ale echipei lui.
    -- Pe partenerul si varianta efective (N5.7): si facturile celor unite in @PartnerId, si liniile variantei implicite a articolelor unite in @ItemVariantId.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT i.DocDate, i.Id AS InvoiceId, i.Number, l.ItemVariantId, v.Code AS VariantCode, v.Name AS VariantName, l.QtyBase, i.CurrencyCode, l.UnitPrice,
           CAST(ROUND(l.NetAmountRon / l.QtyBase, 4) AS decimal(19,6)) AS NetPriceRon, lp.Price AS ListPriceNow
    FROM sales.SalesInvoice AS i
    JOIN sales.SalesInvoiceLine AS l ON l.InvoiceId = i.Id
    JOIN core.ItemVariant AS v ON v.Id = l.ItemVariantId
    OUTER APPLY (
        SELECT TOP (1) pl.Price
        FROM sales.PriceListLine AS pl
        WHERE pl.PriceListId = @PriceListId AND (pl.ItemVariantId = l.ItemVariantId OR (pl.ItemVariantId IS NULL AND pl.ItemId = v.ItemId)) AND pl.MinQty <= 1
          AND pl.ValidFrom <= @Today AND (pl.ValidTo IS NULL OR pl.ValidTo >= @Today)
        ORDER BY CASE WHEN pl.ItemVariantId IS NULL THEN 1 ELSE 0 END, pl.IsTemporary DESC, pl.ValidFrom DESC, pl.MinQty DESC
    ) AS lp
    WHERE i.CompanyId = @CompanyId AND i.PartnerId IN (SELECT PartnerId FROM core.fn_PartnerMembers(@PartnerId)) AND i.[Status] IN (3, 4, 8) AND i.IsReversal = 0 AND i.InvoiceKind <> 2
      AND i.DocDate BETWEEN @From AND @To AND l.QtyBase > 0 AND (@ItemVariantId IS NULL OR l.ItemVariantId = @ItemVariantId
           OR l.ItemVariantId IN (SELECT ItemVariantId FROM core.v_ItemVariantEffective WHERE EffectiveItemVariantId = @ItemVariantId)) AND (@AgentId IS NULL OR i.SalesAgentId = @AgentId OR (@Team = 1 AND i.SalesAgentId IN (SELECT ta.Id FROM sales.SalesAgent AS ta WHERE ta.ManagerAgentId = @AgentId)))
    ORDER BY v.Code, i.DocDate, i.Id, l.Id;
END;
