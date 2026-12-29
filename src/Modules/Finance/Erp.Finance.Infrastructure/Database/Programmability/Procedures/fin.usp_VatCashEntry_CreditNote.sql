CREATE OR ALTER PROCEDURE fin.usp_VatCashEntry_CreditNote
    @CompanyId     int,
    @CreditNoteId  bigint
AS
BEGIN
    -- Nota de credit a unei facturi cu TVA la incasare (F3 3.7; Codul fiscal art. 282 alin. (10), Normele pct. 32 alin. (5); R130), in tranzactia
    -- apelantului: TVA-ul notei scade intai TVA-ul neexigibil ramas al facturii (TVA-ul ei minus ce a devenit exigibil si minus notele de credit
    -- anterioare; TVA-ul trecut pe 4428, VatOnCollectionRon, R131); ce il depaseste devine exigibil cu semn opus la data contabila a notei. Asa si
    -- stornarea integrala a unei facturi incasate partial. Calculul e simetric (R131): la factura cu TVA la incasare negativ (avansul regularizat
    -- depaseste TVA-ul deductibil al liniilor) nota are TVA-ul pozitiv, iar partea in plus anuleaza TVA-ul exigibil negativ.
    -- Procedura numai calculeaza partea in plus, sub blocarea facturii (tinuta pana la sfarsitul tranzactiei): baza proportionala se rotunjeste in
    -- C# cu IPrecisionService (SP-13), iar randul il scrie fin.usp_VatCashEntry_CreditNoteWrite. Fara factura legata, fara TVA la incasare de scazut,
    -- cu TVA-ul notei de acelasi semn cu al facturii sau cu randul deja scris (idempotent): niciun rand. Intoarce Excess (TVA-ul in plus, cu semnul
    -- TVA-ului scazut de nota: pozitiv pe factura obisnuita) si TVA-ul scazut si baza notei (totalul minus TVA-ul, cu semn schimbat fata de sensul
    -- rolului, ca TVA-ul scazut: pozitiva la nota obisnuita; R165). TakesLastPending = 1: nota ia exact tot neexigibilul ramas al unei facturi care are deja
    -- TVA exigibil; nimic nu devine exigibil, dar nu mai e nimic de amanat, deci la furnizor partea exigibila din registru se socoteste din nou (C4 3.1, R209).
    -- Numai la notele fara randuri pe cote, ale facturilor proportionale (R207); celelalte trec prin CollectionVatLedger.
    -- Nota fara TVA (scutit) a unei facturi de client proportionale: baza ei se scade la incasarea care inchide factura, deci ce depaseste baza neexigibila ramasa
    -- (toata, cand factura e deja incasata) devine exigibil la data notei. Randul are atunci Excess si VatAmountRon 0, iar BaseAmountRon e numai baza in plus. La
    -- furnizor registrul se socoteste din starea lui (R209); facturile contate inainte de R209 raman cu limita scrisa in F3 3.7. La factura cu randuri pe cote
    -- randul fara TVA e exigibil de la inceput.
    -- Cifre (SP-29): fin.OpenItem.Kind 2 = nota de credit, iar facturile cu TVA la incasare sunt 1 = factura, 3 = factura de avans, 4 = nota de
    -- debit, 6 = sold initial; Role 1 = client, 2 = furnizor (partida furnizorului are sumele cu semn schimbat).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @InvoiceId bigint, @Vat decimal(19,2), @Base decimal(19,2);
    SELECT @InvoiceId = c.ReversalOfId, @Vat = -c.VatOnCollectionRon, @Base = (c.VatAmountRon - c.AmountRon) * CASE WHEN c.Role = 1 THEN 1 ELSE -1 END
    FROM fin.OpenItem AS c
    WHERE c.Id = @CreditNoteId AND c.CompanyId = @CompanyId AND c.Kind = 2 AND c.IsVatOnCollection = 1 AND c.ReversalOfId IS NOT NULL
      AND (c.VatOnCollectionRon <> 0 OR (c.Role = 1 AND c.VatAmountRon = 0))
      AND NOT EXISTS (SELECT 1 FROM fin.VatCashEntry AS e WHERE e.OpenItemId = c.Id AND e.AllocationId IS NULL);
    IF @InvoiceId IS NULL
    BEGIN
        SELECT CAST(0 AS decimal(19,2)) AS Excess, CAST(0 AS decimal(19,2)) AS VatAmountRon, CAST(0 AS decimal(19,2)) AS BaseAmountRon, CAST(0 AS bit) AS TakesLastPending WHERE 1 = 0;
        RETURN;
    END;

    -- Factura blocata, ca o incasare concurenta sa nu faca exigibil acelasi TVA (SP-16); notele de credit se citesc dupa blocare.
    DECLARE @InvoiceVat decimal(19,2), @PendingBase decimal(19,2), @HasRates bit;
    SELECT @InvoiceVat = CASE WHEN o.IsVatOnCollection = 1 AND o.Kind IN (1, 3, 4, 6) THEN o.VatOnCollectionRon ELSE 0 END, @PendingBase = o.AmountRon - o.VatAmountRon,
        @HasRates = CASE WHEN EXISTS (SELECT 1 FROM fin.OpenItemVat AS v WHERE v.OpenItemId = o.Id) THEN 1 ELSE 0 END
    FROM fin.OpenItem AS o WITH (UPDLOCK, ROWLOCK)
    WHERE o.Id = @InvoiceId AND o.CompanyId = @CompanyId;

    IF @Vat = 0
    BEGIN
        -- Baza neexigibila ramasa a facturii, fara nota aceasta; semnul e al bazei notei, ca la TVA mai jos.
        SELECT @PendingBase = @PendingBase - ISNULL((SELECT SUM(e.BaseAmountRon) FROM fin.VatCashEntry AS e WHERE e.OpenItemId = @InvoiceId), 0)
            - ISNULL((SELECT SUM(c.VatAmountRon - c.AmountRon + ISNULL(x.Base, 0))
                      FROM fin.OpenItem AS c
                      OUTER APPLY (SELECT SUM(e.BaseAmountRon) AS Base FROM fin.VatCashEntry AS e WHERE e.OpenItemId = c.Id) AS x
                      WHERE c.CompanyId = @CompanyId AND c.ReversalOfId = @InvoiceId AND c.Kind = 2 AND c.IsVatOnCollection = 1 AND c.Id <> @CreditNoteId), 0);
        SELECT CAST(0 AS decimal(19,2)) AS Excess, CAST(0 AS decimal(19,2)) AS VatAmountRon, CAST(b.ExcessBase AS decimal(19,2)) AS BaseAmountRon, CAST(0 AS bit) AS TakesLastPending
        FROM (SELECT CASE WHEN SIGN(@Base) * @PendingBase <= 0 THEN @Base WHEN ABS(@PendingBase) < ABS(@Base) THEN @Base - @PendingBase ELSE 0 END AS ExcessBase) AS b
        WHERE b.ExcessBase <> 0 AND @HasRates = 0 AND @InvoiceVat <> 0;
        RETURN;
    END;

    DECLARE @Exigible decimal(19,2) = ISNULL((SELECT SUM(e.VatAmountRon) FROM fin.VatCashEntry AS e WHERE e.OpenItemId = @InvoiceId), 0);
    DECLARE @Pending decimal(19,2) = ISNULL(@InvoiceVat, 0) - @Exigible
        - ISNULL((SELECT SUM(-c.VatOnCollectionRon + ISNULL(x.Vat, 0))
                  FROM fin.OpenItem AS c
                  OUTER APPLY (SELECT SUM(e.VatAmountRon) AS Vat FROM fin.VatCashEntry AS e WHERE e.OpenItemId = c.Id) AS x
                  WHERE c.CompanyId = @CompanyId AND c.ReversalOfId = @InvoiceId AND c.Kind = 2 AND c.IsVatOnCollection = 1 AND c.Id <> @CreditNoteId), 0);
    -- Nota scade TVA-ul in sensul facturii; cu TVA-ul de acelasi semn cu al facturii ea nu scade nimic (niciun rand). In sensul notei (@Sign),
    -- neexigibilul ramas se ia intre 0 si TVA-ul notei, iar restul e partea in plus.
    DECLARE @Sign int = SIGN(@Vat);
    IF @Sign * SIGN(ISNULL(@InvoiceVat, 0)) < 0
    BEGIN
        SELECT CAST(0 AS decimal(19,2)) AS Excess, CAST(0 AS decimal(19,2)) AS VatAmountRon, CAST(0 AS decimal(19,2)) AS BaseAmountRon, CAST(0 AS bit) AS TakesLastPending WHERE 1 = 0;
        RETURN;
    END;

    DECLARE @Excess decimal(19,2) = @Sign * (ABS(@Vat) - CASE WHEN @Sign * @Pending < 0 THEN 0 WHEN @Sign * @Pending < ABS(@Vat) THEN @Sign * @Pending
                                                             ELSE ABS(@Vat) END);

    SELECT @Excess AS Excess, @Vat AS VatAmountRon, @Base AS BaseAmountRon,
        CAST(CASE WHEN @Pending = @Vat AND @Exigible <> 0 THEN 1 ELSE 0 END AS bit) AS TakesLastPending;
END;
