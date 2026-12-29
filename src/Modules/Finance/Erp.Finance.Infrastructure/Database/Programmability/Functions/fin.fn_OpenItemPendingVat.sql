CREATE OR ALTER FUNCTION fin.fn_OpenItemPendingVat (@CompanyId int, @AsOf date)
RETURNS TABLE
AS
RETURN
    -- TVA-ul la incasare neexigibil la data al partidelor firmei (02.02, F3 3.7, C3 3.4; R162), pe partida, ca soldul lui 4428: TVA-ul documentului de la data
    -- lui contabila, minus TVA-ul devenit exigibil pana atunci. Notele de credit intra cu TVA-ul lor negativ, minus partea devenita exigibila negativ (R130),
    -- deci scad neexigibilul de la data lor contabila, nu de la data documentului. O plata cu data dinaintea datei contabile a facturii scade neexigibilul de la
    -- data ei, ca nota exigibilului. VatRon e in sensul documentului (pozitiv pe factura, client sau furnizor). Pentru soldurile partenerilor si concordanta
    -- pe 4428 (SP-12).
    -- Partida cu TVA net 0 pe cote de semn opus intra si ea, daca are TVA exigibil (R207): cotele devin exigibile separat, iar nota de credit ia numai una.
    -- Cifrele (SP-29): OpenItem.Kind 1 = factura, 2 = nota de credit, 3 = factura de avans, 4 = nota de debit, 6 = sold initial.
    SELECT o.PartnerId, o.Role, CASE WHEN o.AccountingDate <= @AsOf THEN o.VatOnCollectionRon ELSE 0 END - ISNULL(x.Exigible, 0) AS VatRon
    FROM fin.OpenItem AS o
    OUTER APPLY (SELECT SUM(e.VatAmountRon) AS Exigible FROM fin.VatCashEntry AS e WHERE e.OpenItemId = o.Id AND e.ExigibilityDate <= @AsOf) AS x
    WHERE o.CompanyId = @CompanyId AND o.IsVatOnCollection = 1 AND o.Kind IN (1, 2, 3, 4, 6) AND (o.VatOnCollectionRon <> 0 OR x.Exigible <> 0)
      AND (o.AccountingDate <= @AsOf OR x.Exigible IS NOT NULL);
