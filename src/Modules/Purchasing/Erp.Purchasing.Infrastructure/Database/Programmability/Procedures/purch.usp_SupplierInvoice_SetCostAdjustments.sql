CREATE OR ALTER PROCEDURE purch.usp_SupplierInvoice_SetCostAdjustments
    @CompanyId int,
    @Id        bigint,
    @Lines     nvarchar(max)
AS
BEGIN
    -- Corectia pusa pe liniile unei note de credit la validarea ei (02.04, A5 4.11), in lei: costul marfii, la nota de reducere de pret (R212), sau restul de rotunjire scos
    -- de pe 231 de nota care inchide o linie de imobilizare (R214). @Lines = JSON {LineId, AmountRon}, calculat de handler.
    -- Se scrie numai pe nota de credit validata a firmei, primita de la furnizor; altfel, pentru o linie care nu e a ei sau pentru una fara corectie: 53403. Fara
    -- tranzactie: 50028.
    -- Cifrele: [Status] 3 = validata; DocKind 3 = nota de credit; IsInternalReversal 0 = nu e stornarea interna; CreditReason 3 = reducere de pret;
    -- NonStockAssetKind 0 = linie obisnuita, 1 = mijloc fix, 2 = investitie in curs.
    -- SP-07, exceptie: @Lines e JSON, ca la celelalte proceduri ale facturii (purch.usp_SupplierInvoice_Save); forma listelor structurate se hotaraste la R201.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @@TRANCOUNT = 0
        THROW 50028, N'Procedura de scriere se apelează într-o tranzacție deschisă.', 1;

    DECLARE @Reason tinyint;
    SELECT @Reason = ISNULL(CreditReason, 0)
    FROM purch.SupplierInvoice WITH (UPDLOCK, HOLDLOCK)
    WHERE Id = @Id AND CompanyId = @CompanyId AND [Status] = 3 AND DocKind = 3 AND IsInternalReversal = 0;
    IF @Reason IS NULL
        THROW 53403, N'Corecția se scrie numai pe o notă de credit validată a furnizorului.', 1;

    DECLARE @Input TABLE (LineId bigint NOT NULL PRIMARY KEY, AmountRon decimal(19,4) NOT NULL);
    INSERT INTO @Input (LineId, AmountRon)
    SELECT LineId, AmountRon FROM OPENJSON(@Lines) WITH (LineId bigint, AmountRon decimal(19,4));
    IF EXISTS (SELECT 1 FROM @Input AS x WHERE NOT EXISTS (SELECT 1 FROM purch.SupplierInvoiceLine AS l WHERE l.Id = x.LineId AND l.InvoiceId = @Id))
        THROW 53403, N'O linie a corecției nu este a notei de credit.', 1;
    IF @Reason <> 3 AND EXISTS (SELECT 1 FROM @Input AS x JOIN purch.SupplierInvoiceLine AS l ON l.Id = x.LineId WHERE l.NonStockAssetKind = 0)
        THROW 53403, N'Corecția se scrie numai pe nota de reducere de preț sau pe o linie de imobilizare.', 1;

    -- Liniile se cauta dupa cheie, ca scrierea sa nu astepte dupa liniile altor facturi.
    UPDATE l
    SET CostAdjustmentRon = x.AmountRon
    FROM @Input AS x
    INNER LOOP JOIN purch.SupplierInvoiceLine AS l WITH (FORCESEEK (PK_SupplierInvoiceLine (Id))) ON l.Id = x.LineId
    WHERE l.InvoiceId = @Id;
END;
