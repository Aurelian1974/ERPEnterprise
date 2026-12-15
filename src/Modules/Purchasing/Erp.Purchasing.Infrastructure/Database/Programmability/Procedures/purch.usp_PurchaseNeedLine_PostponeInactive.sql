CREATE OR ALTER PROCEDURE purch.usp_PurchaseNeedLine_PostponeInactive
    @ItemId int
AS
BEGIN
    -- SP-25, exceptie: unificare sau consumator de eveniment: lucreaza declarat pe toate firmele.
    -- Consumatorul ArticolModificat (02.04 A2 4.7 si 5.2): liniile necesarelor in ciorna cu o varianta dezactivata a articolului (sau cu articolul dezactivat) trec
    -- pe „Amanata”; achizitorul alege alta varianta. Nomenclatorul de articole e comun firmelor, deci se aplica tuturor. Idempotent: liniile amanate raman.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    UPDATE l SET [Action] = 3
    FROM purch.PurchaseNeedLine AS l
    JOIN purch.PurchaseNeed AS n ON n.Id = l.NeedId AND n.[Status] = 1
    JOIN core.ItemVariant AS v ON v.Id = l.ItemVariantId
    JOIN core.Item AS i ON i.Id = v.ItemId
    WHERE v.ItemId = @ItemId AND (v.IsActive = 0 OR i.IsActive = 0) AND l.[Action] <> 3;

    SELECT @@ROWCOUNT AS Postponed;
END;
