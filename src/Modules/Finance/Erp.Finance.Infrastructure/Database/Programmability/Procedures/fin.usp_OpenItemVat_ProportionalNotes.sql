CREATE OR ALTER PROCEDURE fin.usp_OpenItemVat_ProportionalNotes
    @CompanyId   int,
    @OpenItemIds core.BigIdList READONLY
AS
BEGIN
    -- Notele de credit cu TVA la incasare fara randuri pe cote (de dinainte de R207) ale facturilor date, pentru ProportionalCreditVat (F3 3.7; Codul fiscal
    -- art. 282 alin. (10), Normele pct. 32 alin. (5); R130, R161), in tranzactia apelantului: fara ea blocarea nu ar tine pana la scriere, deci apelul e refuzat
    -- (51424, SP-03). Facturile se blocheaza in ordinea Id-urilor (SP-16), fiecare cautata dupa cheie, ca o incasare concurenta sa nu faca exigibil acelasi TVA;
    -- notele si ce s-a scris se citesc dupa blocare. Partida fara asemenea note lipseste din rezultat.
    -- Intoarce 1) cate un rand pe nota, in ordinea inregistrarii: InvoiceVatRon = TVA-ul facturii trecut pe 4428 (VatOnCollectionRon, R131; 0 la factura fara TVA la
    -- incasare); ExigibleVatRon = cat a devenit exigibil din ea; PendingVatRon si PendingBaseRon = ce a ramas neexigibil inaintea acestor note (fara ce au
    -- scazut notele cu randuri pe cote); VatRon si BaseRon = ce scade nota, cu semn schimbat fata de document (pozitive la nota obisnuita; baza e totalul minus
    -- TVA-ul, R165); NoteVatRon si NoteBaseRon = ce a scris deja exigibil nota, cu semnul documentului; LastExigibilityDate = ultima data la care nota a
    -- facut exigibil ceva (fara randurile desfacerilor, IsReversal = 1, ca in fin.usp_OpenItemVat_State: o desfacere mai veche nu muta ziua notei);
    -- 2) ce a scris exigibil pe cote partea unei note pe mai multe facturi (R160), ca desfacerea sa se intoarca pe aceleasi cote.
    -- Nota fara TVA (scutit) conteaza numai la factura de client fara randuri pe cote (R207): la furnizor registrul se socoteste din starea lui (R209), iar la
    -- factura cu randuri pe cote randul fara TVA e exigibil de la inceput. Limita facturilor de furnizor contate inainte de R209: F3 3.7.
    -- Cifre (SP-29): fin.OpenItem.Kind 2 = nota de credit, iar facturile cu TVA la incasare sunt 1 = factura, 3 = factura de avans, 4 = nota de
    -- debit, 6 = sold initial; Role 1 = client, 2 = furnizor (partida furnizorului are sumele cu semn schimbat).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @@TRANCOUNT = 0
        THROW 51424, N'fin.usp_OpenItemVat_ProportionalNotes se apelează doar în tranzacția documentului.', 1;

    DECLARE @Invoices TABLE (Id bigint PRIMARY KEY, VatRon decimal(19,2), BaseRon decimal(19,2), HasRates bit);
    INSERT INTO @Invoices (Id, VatRon, BaseRon, HasRates)
    SELECT o.Id, CASE WHEN o.IsVatOnCollection = 1 AND o.Kind IN (1, 3, 4, 6) THEN o.VatOnCollectionRon ELSE 0 END,
        (o.AmountRon - o.VatAmountRon) * CASE WHEN o.Role = 1 THEN 1 ELSE -1 END, CASE WHEN EXISTS (SELECT 1 FROM fin.OpenItemVat AS v WHERE v.OpenItemId = o.Id) THEN 1 ELSE 0 END
    FROM @OpenItemIds AS x
    JOIN fin.OpenItem AS o WITH (UPDLOCK, ROWLOCK, FORCESEEK (PK_OpenItem (Id))) ON o.Id = x.Id
    WHERE o.CompanyId = @CompanyId
    ORDER BY o.Id;

    DECLARE @Notes TABLE (Id bigint PRIMARY KEY, InvoiceId bigint, HasRates bit, VatRon decimal(19,2), BaseRon decimal(19,2), NoteVatRon decimal(19,2), NoteBaseRon decimal(19,2),
        LastExigibilityDate date);
    INSERT INTO @Notes (Id, InvoiceId, HasRates, VatRon, BaseRon, NoteVatRon, NoteBaseRon, LastExigibilityDate)
    SELECT c.Id, i.Id, CASE WHEN EXISTS (SELECT 1 FROM fin.OpenItemVat AS v WHERE v.OpenItemId = c.Id) THEN 1 ELSE 0 END, -c.VatOnCollectionRon,
        (c.VatAmountRon - c.AmountRon) * CASE WHEN c.Role = 1 THEN 1 ELSE -1 END, ISNULL(e.VatRon, 0), ISNULL(e.BaseRon, 0), e.LastDate
    FROM @Invoices AS i
    JOIN fin.OpenItem AS c ON c.CompanyId = @CompanyId AND c.ReversalOfId = i.Id
    OUTER APPLY (SELECT SUM(v.VatAmountRon) AS VatRon, SUM(v.BaseAmountRon) AS BaseRon,
                        MAX(CASE WHEN v.IsReversal = 0 THEN v.ExigibilityDate END) AS LastDate
                 FROM fin.VatCashEntry AS v WHERE v.OpenItemId = c.Id) AS e
    WHERE c.Kind = 2 AND c.IsVatOnCollection = 1;

    SELECT i.Id AS InvoiceId, i.VatRon AS InvoiceVatRon, p.VatRon AS ExigibleVatRon, i.VatRon - p.VatRon - r.VatRon AS PendingVatRon, i.BaseRon - p.BaseRon - r.BaseRon AS PendingBaseRon,
        n.Id, o.Role, o.PartnerId, o.SourceDocumentType, o.SourceDocumentId, o.AccountingDate, n.VatRon, n.BaseRon, n.NoteVatRon, n.NoteBaseRon, n.LastExigibilityDate
    FROM @Invoices AS i
    JOIN @Notes AS n ON n.InvoiceId = i.Id AND n.HasRates = 0
    JOIN fin.OpenItem AS o ON o.Id = n.Id
    CROSS APPLY (SELECT ISNULL(SUM(e.VatAmountRon), 0) AS VatRon, ISNULL(SUM(e.BaseAmountRon), 0) AS BaseRon FROM fin.VatCashEntry AS e WHERE e.OpenItemId = i.Id) AS p
    CROSS APPLY (SELECT ISNULL(SUM(x.VatRon + x.NoteVatRon), 0) AS VatRon, ISNULL(SUM(x.BaseRon + x.NoteBaseRon), 0) AS BaseRon FROM @Notes AS x
                 WHERE x.InvoiceId = i.Id AND x.HasRates = 1) AS r
    WHERE n.VatRon <> 0 OR (o.Role = 1 AND o.VatAmountRon = 0 AND i.HasRates = 0 AND i.VatRon <> 0)
    ORDER BY i.Id, n.Id;

    SELECT e.OpenItemId, e.OperationTypeCode, e.VatRateCode, e.VatRatePercent, SUM(e.BaseAmountRon) AS BaseRon, SUM(e.VatAmountRon) AS VatRon
    FROM @Notes AS n
    JOIN fin.VatCashEntry AS e ON e.OpenItemId = n.Id
    WHERE n.HasRates = 0 AND e.VatRateCode IS NOT NULL
    GROUP BY e.OpenItemId, e.OperationTypeCode, e.VatRateCode, e.VatRatePercent
    HAVING SUM(e.BaseAmountRon) <> 0 OR SUM(e.VatAmountRon) <> 0;
END;
