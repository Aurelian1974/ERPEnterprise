CREATE OR ALTER PROCEDURE sales.usp_DeliveryNote_Lock
    @CompanyId int,
    @Ids       core.BigIdList READONLY
AS
BEGIN
    -- Blocheaza avizele firmei din @Ids pana la sfarsitul tranzactiei aplicatiei (V4 3.9, SP-16): valoarea unei parti (stornare, factura) depinde de cat a
    -- iesit deja din linie, deci se citeste abia dupa blocare. E aceeasi blocare pe care o iau confirmarea, stornarea si receptia returului
    -- (sales.usp_DeliveryNote_Confirm, _Reverse, _ValidateReversal, sales.usp_Return_Receive). Ordinea in tranzactie: intai seria de numere, apoi avizele,
    -- cate unul, dupa cheie (LOOP, FORCESEEK) si in ordinea Id-ului, ca doua documente cu aceleasi avize sa nu se astepte unul pe altul.
    -- Fara tranzactie, blocarile s-ar elibera pe loc si cititorul s-ar crede protejat: apelul e refuzat (52368, SP-03).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @@TRANCOUNT = 0
        THROW 52368, N'sales.usp_DeliveryNote_Lock se apelează doar în tranzacția documentului.', 1;

    DECLARE @Locked TABLE (Id bigint NOT NULL PRIMARY KEY);
    INSERT INTO @Locked (Id)
    SELECT d.Id
    FROM @Ids AS x
    INNER LOOP JOIN sales.SalesDeliveryNote AS d WITH (UPDLOCK, HOLDLOCK, ROWLOCK, FORCESEEK (PK_SalesDeliveryNote (Id))) ON d.Id = x.Id
    WHERE d.CompanyId = @CompanyId
    ORDER BY d.Id
    OPTION (MAXDOP 1);
END;
