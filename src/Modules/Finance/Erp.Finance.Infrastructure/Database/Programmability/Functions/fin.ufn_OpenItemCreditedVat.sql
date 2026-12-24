CREATE OR ALTER FUNCTION fin.ufn_OpenItemCreditedVat (@CompanyId int, @OpenItemId bigint, @AsOf date)
RETURNS TABLE
AS
RETURN
    -- TVA-ul neexigibil al unei facturi cu TVA la incasare scazut de notele ei de credit pana la data (Codul fiscal art. 282 alin. (10); R130): TVA-ul
    -- fiecarei note legate (ReversalOfId), minus partea care a depasit TVA-ul neexigibil si a devenit exigibila negativ (randul ei din
    -- fin.VatCashEntry, cu semn minus); TVA-ul notei e cel trecut pe 4428 (VatOnCollectionRon, R131). Baza la fel.
    -- Pentru inchiderea facturii la incasare, soldul partenerului si concordanta pe 4428.
    SELECT ISNULL(SUM(-c.VatOnCollectionRon + ISNULL(x.Vat, 0)), 0) AS VatRon,
        ISNULL(SUM(ABS(c.AmountRon) - ABS(c.VatAmountRon) + ISNULL(x.Base, 0)), 0) AS BaseRon
    FROM fin.OpenItem AS c
    OUTER APPLY (SELECT SUM(e.VatAmountRon) AS Vat, SUM(e.BaseAmountRon) AS Base FROM fin.VatCashEntry AS e
                 WHERE e.OpenItemId = c.Id AND e.ExigibilityDate <= @AsOf) AS x
    WHERE c.CompanyId = @CompanyId AND c.ReversalOfId = @OpenItemId AND c.Kind = 2 AND c.IsVatOnCollection = 1 AND c.DocumentDate <= @AsOf;
