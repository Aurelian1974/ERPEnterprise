CREATE OR ALTER PROCEDURE sales.usp_Rebate_Turnover
    @CompanyId   int,
    @AgreementId int,
    @From        date,
    @To          date
AS
BEGIN
    -- Rulajul unui acord de rabat intr-o perioada (02.03, V2 3.11, V6 3.5): liniile facturilor validate ale clientului cu data in perioada, cu notele de
    -- credit care le-au micsorat (storno, retururi, diferente de pret, reduceri), fara facturile de avans, regularizarile lor si notele de rabat, pe
    -- articolele din conditiile acordului (9 varianta, 10 model, 13 grupa cu subgrupe; o excludere castiga; fara conditii = toate liniile).
    --   1. rulajul: valoarea neta in lei si cantitatea in UM de baza, plus rabaturile deja acordate in perioada (notele de rabat validate);
    --   2. baza pe cote de TVA (valoarea neta in lei), pentru repartizarea decontului.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @PartnerId int = (SELECT PartnerId FROM sales.RebateAgreement WHERE Id = @AgreementId AND CompanyId = @CompanyId);
    IF @PartnerId IS NULL
        THROW 52020, N'Acordul de rabat nu există în firmă.', 1;
    DECLARE @HasInclude bit = CASE WHEN EXISTS (SELECT 1 FROM sales.RebateAgreementTarget WHERE AgreementId = @AgreementId AND IsExcluded = 0) THEN 1 ELSE 0 END;

    DECLARE @L TABLE (VatRateId int NOT NULL, VatPercent decimal(9,4) NOT NULL, VatCategoryCode varchar(3) NOT NULL, VatExemptionReasonId int NULL,
        NetRon decimal(19,4) NOT NULL, QtyBase decimal(19,6) NOT NULL);
    INSERT INTO @L (VatRateId, VatPercent, VatCategoryCode, VatExemptionReasonId, NetRon, QtyBase)
    SELECT l.VatRateId, l.VatPercent, l.VatCategoryCode, l.VatExemptionReasonId, l.NetAmountRon, CASE WHEN l.ItemVariantId IS NULL THEN 0 ELSE l.QtyBase END
    FROM sales.SalesInvoice AS i
    JOIN sales.SalesInvoiceLine AS l ON l.InvoiceId = i.Id
    LEFT JOIN core.ItemVariant AS v ON v.Id = l.ItemVariantId
    LEFT JOIN core.Item AS it ON it.Id = v.ItemId
    LEFT JOIN core.ItemGroup AS g1 ON g1.Id = it.ItemGroupId
    LEFT JOIN core.ItemGroup AS g2 ON g2.Id = g1.ParentId
    LEFT JOIN core.ItemGroup AS g3 ON g3.Id = g2.ParentId
    LEFT JOIN core.ItemGroup AS g4 ON g4.Id = g3.ParentId
    LEFT JOIN core.ItemGroup AS g5 ON g5.Id = g4.ParentId
    WHERE i.CompanyId = @CompanyId AND i.PartnerId = @PartnerId AND i.[Status] IN (3, 4) AND i.DocDate BETWEEN @From AND @To
      AND i.InvoiceKind <> 2 AND l.SourceKind <> 6 AND ISNULL(i.CreditKind, 0) <> 5
      AND NOT EXISTS (SELECT 1 FROM sales.RebateAgreementTarget AS t
                      WHERE t.AgreementId = @AgreementId AND t.IsExcluded = 1
                        AND ((t.TargetKind = 9 AND t.TargetId = l.ItemVariantId) OR (t.TargetKind = 10 AND t.TargetId = v.ItemId)
                             OR (t.TargetKind = 13 AND t.TargetId IN (g1.Id, g2.Id, g3.Id, g4.Id, g5.Id))))
      AND (@HasInclude = 0
           OR EXISTS (SELECT 1 FROM sales.RebateAgreementTarget AS t
                      WHERE t.AgreementId = @AgreementId AND t.IsExcluded = 0
                        AND ((t.TargetKind = 9 AND t.TargetId = l.ItemVariantId) OR (t.TargetKind = 10 AND t.TargetId = v.ItemId)
                             OR (t.TargetKind = 13 AND t.TargetId IN (g1.Id, g2.Id, g3.Id, g4.Id, g5.Id)))));

    SELECT ISNULL((SELECT SUM(NetRon) FROM @L), 0) AS NetAmountRon, ISNULL((SELECT SUM(QtyBase) FROM @L), 0) AS QtyBase,
           ISNULL((SELECT -SUM(i.NetAmountRon) FROM sales.SalesInvoice AS i
                   WHERE i.CompanyId = @CompanyId AND i.PartnerId = @PartnerId AND i.[Status] IN (3, 4) AND i.CreditKind = 5
                     AND i.CreditPeriodFrom >= @From AND i.CreditPeriodTo <= @To), 0) AS AlreadyGranted;

    SELECT VatRateId, VatPercent, VatCategoryCode, MAX(VatExemptionReasonId) AS VatExemptionReasonId, CAST(SUM(NetRon) AS decimal(19,2)) AS NetAmount
    FROM @L
    GROUP BY VatRateId, VatPercent, VatCategoryCode
    HAVING SUM(NetRon) > 0
    ORDER BY VatPercent, VatCategoryCode;
END;
