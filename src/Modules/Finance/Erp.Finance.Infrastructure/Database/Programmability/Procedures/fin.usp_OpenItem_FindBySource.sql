CREATE OR ALTER PROCEDURE fin.usp_OpenItem_FindBySource
    @SourceDocumentType varchar(50),
    @SourceDocumentId   bigint,
    @Role               tinyint
AS
BEGIN
    -- SP-25, exceptie: cautare dupa Id-ul documentului sursa, unic in instalare; apelantii lucreaza pe firma documentului.
    -- Partida unei facturi dupa documentul sursa (F3 4.1 pasul 4: factura stornata), fara parte de document. IsProportional: factura cu TVA la incasare fara
    -- randuri pe cote (de dinainte de R207, sau trimisa numai cu totaluri): TVA-ul ei, cu al notelor ei, ramane proportional pana la inchidere (F3 3.7).
    -- Cifre (SP-29): fin.OpenItem.Kind 1 = factura, 3 = factura de avans, 4 = nota de debit, 6 = sold initial (partidele cu TVA la incasare de incasat).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT o.Id,
        CAST(CASE WHEN o.IsVatOnCollection = 1 AND o.Kind IN (1, 3, 4, 6) AND o.VatOnCollectionRon <> 0
                   AND NOT EXISTS (SELECT 1 FROM fin.OpenItemVat AS v WHERE v.OpenItemId = o.Id) THEN 1 ELSE 0 END AS bit) AS IsProportional
    FROM fin.OpenItem AS o
    WHERE o.SourceDocumentType = @SourceDocumentType AND o.SourceDocumentId = @SourceDocumentId AND o.SourceLineKey = N'' AND o.Role = @Role;
END;
