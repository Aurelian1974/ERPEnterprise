CREATE OR ALTER PROCEDURE fin.usp_OpenItem_FindBySource
    @SourceDocumentType varchar(50),
    @SourceDocumentId   bigint,
    @Role               tinyint
AS
BEGIN
    -- SP-25, exceptie: cautare dupa Id-ul documentului sursa, unic in instalare; apelantii lucreaza pe firma documentului.
    -- Partidele unei facturi dupa documentul sursa (F3 4.1 pasul 4: factura stornata): una singura, cu SourceLineKey gol; nota de credit pe mai multe facturi are
    -- cate una pe factura (R160). Intoarce: 1) partidele, cu sumele lor; 2) randurile lor de TVA la incasare, in sensul documentului. IsProportional: factura cu TVA la incasare fara
    -- randuri pe cote (de dinainte de R207, sau trimisa numai cu totaluri): TVA-ul ei, cu al notelor ei, ramane proportional pana la inchidere (F3 3.7).
    -- Cifre (SP-29): fin.OpenItem.Kind 1 = factura, 3 = factura de avans, 4 = nota de debit, 6 = sold initial (partidele cu TVA la incasare de incasat).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT o.Id, o.SourceLineKey,
        CAST(CASE WHEN o.IsVatOnCollection = 1 AND o.Kind IN (1, 3, 4, 6) AND o.VatOnCollectionRon <> 0
                   AND NOT EXISTS (SELECT 1 FROM fin.OpenItemVat AS v WHERE v.OpenItemId = o.Id) THEN 1 ELSE 0 END AS bit) AS IsProportional,
        o.Amount, o.AmountRon, o.VatAmount, o.VatAmountRon, o.VatOnCollectionAmountRon
    FROM fin.OpenItem AS o
    WHERE o.SourceDocumentType = @SourceDocumentType AND o.SourceDocumentId = @SourceDocumentId AND o.Role = @Role
    ORDER BY o.Id;

    SELECT v.OpenItemId, v.OperationTypeCode, v.VatRateCode, v.VatRatePercent, v.BaseRon, v.VatRon, v.VatOnCollectionRon
    FROM fin.OpenItem AS o JOIN fin.OpenItemVat AS v ON v.OpenItemId = o.Id
    WHERE o.SourceDocumentType = @SourceDocumentType AND o.SourceDocumentId = @SourceDocumentId AND o.Role = @Role
    ORDER BY v.OpenItemId, v.Id;
END;
