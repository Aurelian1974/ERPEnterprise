CREATE OR ALTER PROCEDURE sales.usp_DocumentPricing_Write
    @CompanyId     int,
    @DocumentType  tinyint,
    @DocumentId    bigint,
    @Discounts     sales.AppliedDiscountList READONLY,
    @Exceptions    sales.PriceExceptionList READONLY,
    @Lines         sales.PricedLineList READONLY,
    @RequiredLevel tinyint
AS
BEGIN
    -- Discounturile aplicate si exceptiile de pret ale unei comenzi (02.03, V2 3.7–3.9), rescrise la fiecare salvare, in tranzactia documentului.
    -- Liniile se gasesc dupa LineNo. Pe antet: exceptiile curente pe dimensiuni (cel mai mare discount manual si total, cea mai mica marja a liniilor cu
    -- exceptie de marja, pret sub cost), blocarea (4 sub cost, 3 marja, 5 pret lipsa) si nivelul de aprobare cerut, gol cand exceptiile sunt in limita
    -- celor deja aprobate (o modificare in favoarea firmei nu cere din nou aprobare, V2 3.9). Doar comanda (DocumentType 2) are exceptii in V2.2.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @DocumentType <> 2
        THROW 52019, N'Discounturile și excepțiile de preț se scriu pe comandă.', 1;
    IF NOT EXISTS (SELECT 1 FROM sales.SalesOrder WITH (UPDLOCK, HOLDLOCK) WHERE Id = @DocumentId AND CompanyId = @CompanyId)
        THROW 52020, N'Comanda nu există în firmă.', 1;

    DELETE FROM sales.DocumentLineDiscount WHERE DocumentType = @DocumentType AND DocumentId = @DocumentId;
    DELETE FROM sales.DocumentPriceException WHERE DocumentType = @DocumentType AND DocumentId = @DocumentId;

    INSERT INTO sales.DocumentLineDiscount (CompanyId, DocumentType, DocumentId, LineId, DiscountRuleId, Code, IsManual, [Level], Calc, [Sequence], Pct,
        AmountPerUnit, Amount, IsPromotion, BonusQtyBase, BonusVariantId)
    SELECT @CompanyId, @DocumentType, @DocumentId, l.Id, d.DiscountRuleId, d.Code, d.IsManual, d.[Level], d.Calc, d.[Sequence], d.Pct, d.AmountPerUnit, d.Amount,
           d.IsPromotion, d.BonusQtyBase, d.BonusVariantId
    FROM @Discounts AS d
    LEFT JOIN sales.SalesOrderLine AS l ON l.SalesOrderId = @DocumentId AND l.[LineNo] = d.[LineNo];

    INSERT INTO sales.DocumentPriceException (CompanyId, DocumentType, DocumentId, LineId, Kind, [Value], Limit, RequiredLevel)
    SELECT @CompanyId, @DocumentType, @DocumentId, l.Id, e.Kind, e.[Value], e.Limit, e.RequiredLevel
    FROM @Exceptions AS e
    LEFT JOIN sales.SalesOrderLine AS l ON l.SalesOrderId = @DocumentId AND l.[LineNo] = e.[LineNo];

    UPDATE l SET RuleDiscountPct = ISNULL(p.RuleDiscountPct, 0), UnitCostRon = p.UnitCostRon, MarginPct = p.MarginPct
    FROM sales.SalesOrderLine AS l
    LEFT JOIN @Lines AS p ON p.[LineNo] = l.[LineNo]
    WHERE l.SalesOrderId = @DocumentId;

    DECLARE @Manual decimal(9,4) = (SELECT MAX([Value]) FROM @Exceptions WHERE Kind = 1 AND RequiredLevel BETWEEN 1 AND 3);
    DECLARE @Total decimal(9,4) = (SELECT MAX([Value]) FROM @Exceptions WHERE Kind = 2 AND RequiredLevel BETWEEN 1 AND 3);
    DECLARE @Margin decimal(9,4) = (SELECT MIN(ISNULL(p.MarginPct, -100)) FROM @Exceptions AS e LEFT JOIN @Lines AS p ON p.[LineNo] = e.[LineNo]
                                    WHERE e.Kind = 3 AND e.RequiredLevel BETWEEN 1 AND 3);
    DECLARE @BelowCost bit = CASE WHEN EXISTS (SELECT 1 FROM @Exceptions WHERE Kind = 4 AND RequiredLevel BETWEEN 1 AND 3) THEN 1 ELSE 0 END;
    DECLARE @Block tinyint = CASE WHEN EXISTS (SELECT 1 FROM @Exceptions WHERE Kind = 4 AND RequiredLevel = 255) THEN 4
                                  WHEN EXISTS (SELECT 1 FROM @Exceptions WHERE Kind = 3 AND RequiredLevel = 255) THEN 3
                                  WHEN EXISTS (SELECT 1 FROM @Exceptions WHERE Kind = 5) THEN 5 END;

    UPDATE sales.SalesOrder
    SET PxManualPct = @Manual, PxTotalPct = @Total, PxMinMarginPct = @Margin, PxBelowCost = @BelowCost, PriceBlockKind = @Block,
        PriceApprovalLevel = CASE WHEN ISNULL(@RequiredLevel, 0) = 0 THEN NULL
                                  WHEN (@Manual IS NULL OR @Manual <= ApprovedManualPct) AND (@Total IS NULL OR @Total <= ApprovedTotalPct)
                                       AND (@Margin IS NULL OR @Margin >= ApprovedMarginPct) AND (@BelowCost = 0 OR ApprovedBelowCost = 1) THEN NULL
                                  ELSE @RequiredLevel END
    WHERE Id = @DocumentId;

    -- Versiunea noua a comenzii, pentru apelant.
    SELECT RowVersion FROM sales.SalesOrder WHERE Id = @DocumentId;
END;
