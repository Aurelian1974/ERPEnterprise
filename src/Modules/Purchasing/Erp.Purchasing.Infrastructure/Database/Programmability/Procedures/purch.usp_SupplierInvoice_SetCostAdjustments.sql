CREATE OR ALTER PROCEDURE purch.usp_SupplierInvoice_SetCostAdjustments
    @CompanyId int,
    @Id        bigint,
    @Lines     nvarchar(max)
AS
BEGIN
    -- Corectia de cost a marfii, pe liniile unei note de reducere de pret la validarea ei (02.04, A5 4.11; R212). @Lines = JSON {LineId, AmountRon}, calculat de handler.
    -- Se scrie numai pe nota de reducere validata a firmei; altfel, sau pentru o linie care nu e a ei: 53403. Fara tranzactie: 50028.
    -- Cifrele: [Status] 3 = validata; DocKind 3 = nota de credit; CreditReason 3 = reducere de pret.
    -- SP-07, exceptie: @Lines e JSON, ca la celelalte proceduri ale facturii (purch.usp_SupplierInvoice_Save); forma listelor structurate se hotaraste la R201.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @@TRANCOUNT = 0
        THROW 50028, N'Procedura de scriere se apelează într-o tranzacție deschisă.', 1;

    IF NOT EXISTS (SELECT 1 FROM purch.SupplierInvoice WITH (UPDLOCK, HOLDLOCK)
                   WHERE Id = @Id AND CompanyId = @CompanyId AND [Status] = 3 AND DocKind = 3 AND CreditReason = 3)
        THROW 53403, N'Corecția de cost se scrie numai pe nota de reducere de preț validată.', 1;

    DECLARE @Input TABLE (LineId bigint NOT NULL PRIMARY KEY, AmountRon decimal(19,4) NOT NULL);
    INSERT INTO @Input (LineId, AmountRon)
    SELECT LineId, AmountRon FROM OPENJSON(@Lines) WITH (LineId bigint, AmountRon decimal(19,4));
    IF EXISTS (SELECT 1 FROM @Input AS x WHERE NOT EXISTS (SELECT 1 FROM purch.SupplierInvoiceLine AS l WHERE l.Id = x.LineId AND l.InvoiceId = @Id))
        THROW 53403, N'O linie a corecției de cost nu este a notei de reducere.', 1;

    -- Liniile se cauta dupa cheie, ca scrierea sa nu astepte dupa liniile altor facturi.
    UPDATE l
    SET CostAdjustmentRon = x.AmountRon
    FROM @Input AS x
    INNER LOOP JOIN purch.SupplierInvoiceLine AS l WITH (FORCESEEK (PK_SupplierInvoiceLine (Id))) ON l.Id = x.LineId
    WHERE l.InvoiceId = @Id;
END;
