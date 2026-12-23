CREATE OR ALTER FUNCTION fin.ufn_OpenItemCreditedVat (@CompanyId int, @OpenItemId bigint, @AsOf date)
RETURNS TABLE
AS
RETURN
    -- TVA-ul neexigibil al unei facturi cu TVA la incasare scazut de notele ei de credit pana la data (Codul fiscal art. 282 alin. (10); R130): TVA-ul
    -- fiecarei note legate (ReversalOfId), minus partea care a depasit TVA-ul neexigibil si a devenit exigibila negativ (randul ei din
    -- fin.VatCashEntry, cu semn minus); TVA-ul notei e cel trecut pe 4428 (VatOnCollectionRon, R131). Baza la fel.
    -- Baza notei e totalul ei minus TVA-ul, cu semn schimbat fata de sensul rolului (pozitiva la nota obisnuita), nu diferenta marimilor (R165).
    -- Pentru inchiderea facturii la incasare, soldul partenerului si concordanta pe 4428.
    -- Cifre (SP-29): fin.OpenItem.Kind 2 = nota de credit; Role 1 = client, 2 = furnizor (partida furnizorului are sumele cu semn schimbat).
    SELECT ISNULL(SUM(-c.VatOnCollectionRon + ISNULL(x.Vat, 0)), 0) AS VatRon,
        ISNULL(SUM((c.VatAmountRon - c.AmountRon) * CASE WHEN c.Role = 1 THEN 1 ELSE -1 END + ISNULL(x.Base, 0)), 0) AS BaseRon
    FROM fin.OpenItem AS c
    OUTER APPLY (SELECT SUM(e.VatAmountRon) AS Vat, SUM(e.BaseAmountRon) AS Base FROM fin.VatCashEntry AS e
                 WHERE e.OpenItemId = c.Id AND e.ExigibilityDate <= @AsOf) AS x
    WHERE c.CompanyId = @CompanyId AND c.ReversalOfId = @OpenItemId AND c.Kind = 2 AND c.IsVatOnCollection = 1 AND c.DocumentDate <= @AsOf;
