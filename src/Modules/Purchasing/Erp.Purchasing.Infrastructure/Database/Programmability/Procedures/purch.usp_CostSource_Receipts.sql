CREATE OR ALTER PROCEDURE purch.usp_CostSource_Receipts
    @CompanyId    int,
    @WarehouseIds core.IdList READONLY,
    @Search       nvarchar(300) = NULL,
    @Skip         int,
    @Take         int
AS
BEGIN
    -- NIR-urile pe care se poate repartiza un cost (a6-03, 02.04 A6 4.5), cu aceleasi conditii ca purch.usp_LandedCost_Targets: validate, nestornate, nici ele de
    -- stornare, cu cel putin o linie stocabila receptionata. Numai din gestiunile utilizatorului (@WarehouseIds, A4 8); cautate dupa numar, documentul furnizorului
    -- sau furnizor, cele mai noi intai, pe pagini. @Search vine cu caracterele speciale ale lui LIKE marcate literal.
    -- Furnizorul e cel efectiv (SP-24): documentul unui furnizor unit in altul se cauta si se arata la cel pastrat.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Key nvarchar(300) = UPPER(@Search);
    DECLARE @DocKey nvarchar(300) = NULLIF(REPLACE(REPLACE(REPLACE(REPLACE(@Key, N' ', N''), N'-', N''), N'/', N''), N'.', N''), N'');

    SELECT r.Id, r.Number, p.Name AS PartnerName, r.ReceiptDate, r.SupplierDocNo, r.NetAmountRon, COUNT(*) OVER () AS Total
    FROM purch.GoodsReceipt AS r
    LEFT JOIN core.v_PartnerEffective AS e ON e.PartnerId = r.PartnerId
    JOIN core.Partner AS p ON p.Id = COALESCE(e.EffectivePartnerId, r.PartnerId)
    WHERE r.CompanyId = @CompanyId AND r.[Status] = 3 AND r.ReversalOfId IS NULL
      AND r.WarehouseId IN (SELECT w.Id FROM @WarehouseIds AS w)
      AND NOT EXISTS (SELECT 1 FROM purch.GoodsReceipt AS x WHERE x.CompanyId = r.CompanyId AND x.ReversalOfId = r.Id AND x.[Status] = 3)
      AND EXISTS (SELECT 1 FROM purch.GoodsReceiptLine AS l JOIN core.ItemVariant AS v ON v.Id = l.ItemVariantId JOIN core.Item AS it ON it.Id = v.ItemId
                  WHERE l.ReceiptId = r.Id AND l.AcceptedQtyBase > 0 AND it.IsStockable = 1)
      AND (@Search IS NULL OR r.NumberKey LIKE N'%' + @Key + N'%' OR r.SupplierDocKey LIKE N'%' + @DocKey + N'%' OR p.NameSearch LIKE @Search + N'%')
    ORDER BY r.ReceiptDate DESC, r.Id DESC
    OFFSET @Skip ROWS FETCH NEXT @Take ROWS ONLY
    OPTION (RECOMPILE);
END;
