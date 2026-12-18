CREATE OR ALTER PROCEDURE fin.usp_VatCashEntry_CreditNote
    @CompanyId     int,
    @CreditNoteId  bigint
AS
BEGIN
    -- Nota de credit a unei facturi cu TVA la incasare (F3 3.7; Codul fiscal art. 282 alin. (10), Normele pct. 32 alin. (5); R130), in tranzactia
    -- apelantului: TVA-ul notei scade intai TVA-ul neexigibil ramas al facturii (TVA-ul ei minus ce a devenit exigibil si minus notele de credit
    -- anterioare); ce il depaseste devine exigibil negativ la data contabila a notei. Asa si stornarea integrala a unei facturi incasate partial.
    -- Procedura numai calculeaza partea in plus, sub blocarea facturii (tinuta pana la sfarsitul tranzactiei): baza proportionala se rotunjeste in
    -- C# cu IPrecisionService (SP-13), iar randul il scrie fin.usp_VatCashEntry_CreditNoteWrite. Fara factura legata, fara TVA la incasare sau cu
    -- randul deja scris (idempotent): niciun rand. Intoarce Excess (TVA-ul care devine exigibil negativ, pozitiv) si TVA-ul si baza notei.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @InvoiceId bigint, @Vat decimal(19,2), @Base decimal(19,2);
    SELECT @InvoiceId = c.ReversalOfId, @Vat = ABS(c.VatAmountRon), @Base = ABS(c.AmountRon) - ABS(c.VatAmountRon)
    FROM fin.OpenItem AS c
    WHERE c.Id = @CreditNoteId AND c.CompanyId = @CompanyId AND c.Kind = 2 AND c.IsVatOnCollection = 1 AND c.VatAmountRon <> 0 AND c.ReversalOfId IS NOT NULL
      AND NOT EXISTS (SELECT 1 FROM fin.VatCashEntry AS e WHERE e.OpenItemId = c.Id AND e.AllocationId IS NULL);
    IF @InvoiceId IS NULL
    BEGIN
        SELECT CAST(0 AS decimal(19,2)) AS Excess, CAST(0 AS decimal(19,2)) AS VatAmountRon, CAST(0 AS decimal(19,2)) AS BaseAmountRon WHERE 1 = 0;
        RETURN;
    END;

    -- Factura blocata, ca o incasare concurenta sa nu faca exigibil acelasi TVA (SP-16); notele de credit se citesc dupa blocare.
    DECLARE @InvoiceVat decimal(19,2);
    SELECT @InvoiceVat = CASE WHEN o.IsVatOnCollection = 1 AND o.Kind IN (1, 3, 4, 6) THEN ABS(o.VatAmountRon) ELSE 0 END
    FROM fin.OpenItem AS o WITH (UPDLOCK, ROWLOCK)
    WHERE o.Id = @InvoiceId AND o.CompanyId = @CompanyId;

    DECLARE @Pending decimal(19,2) = ISNULL(@InvoiceVat, 0)
        - ISNULL((SELECT SUM(e.VatAmountRon) FROM fin.VatCashEntry AS e WHERE e.OpenItemId = @InvoiceId), 0)
        - ISNULL((SELECT SUM(ABS(c.VatAmountRon) + ISNULL(x.Vat, 0))
                  FROM fin.OpenItem AS c
                  OUTER APPLY (SELECT SUM(e.VatAmountRon) AS Vat FROM fin.VatCashEntry AS e WHERE e.OpenItemId = c.Id) AS x
                  WHERE c.CompanyId = @CompanyId AND c.ReversalOfId = @InvoiceId AND c.Kind = 2 AND c.IsVatOnCollection = 1 AND c.Id <> @CreditNoteId), 0);
    DECLARE @Excess decimal(19,2) = @Vat - CASE WHEN @Pending < 0 THEN 0 WHEN @Pending < @Vat THEN @Pending ELSE @Vat END;

    SELECT @Excess AS Excess, @Vat AS VatAmountRon, @Base AS BaseAmountRon;
END;
