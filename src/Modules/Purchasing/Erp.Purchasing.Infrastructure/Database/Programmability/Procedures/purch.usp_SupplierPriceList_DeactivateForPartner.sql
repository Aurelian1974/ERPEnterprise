CREATE OR ALTER PROCEDURE purch.usp_SupplierPriceList_DeactivateForPartner
    @PartnerId int,
    @ActorId   int
AS
BEGIN
    -- SP-25, exceptie: unificare sau consumator de eveniment: lucreaza declarat pe toate firmele.
    -- Consumatorul PartenerModificat (02.04, A1 4.5 si 5.2): partenerul care nu mai e furnizor activ isi pierde listele de preturi active. Cele care
    -- au inceput inainte de azi se inchid ieri (starea 3), ca preturile lor sa ramana pentru datele vechi; cele care incep azi sau mai tarziu revin la ciorna.
    -- Idempotent. Intoarce numarul de liste atinse.
    -- SQL-16c, exceptie: filtrul pe toate firmele se scrie cu c.Id + 0, nu cu Id: cu Id simplu, SQL Server elimina core.Company din plan (cheia straina e
    -- de incredere) si parcurge tot indexul pe (CompanyId, PartnerId, Status) (R253). Filtrul nu alege nimic: da indexului prima coloana.
    -- Cifrele (SP-29): lista de preturi (Status) 1 ciorna, 2 activa, 3 expirata.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Yesterday date = DATEADD(DAY, -1, CAST(SYSDATETIMEOFFSET() AT TIME ZONE N'GTB Standard Time' AS date));
    DECLARE @Touched int = 0;

    UPDATE h
    SET Status = 3, ValidTo = CASE WHEN h.ValidTo IS NULL OR h.ValidTo > @Yesterday THEN @Yesterday ELSE h.ValidTo END, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @ActorId
    FROM purch.SupplierPriceList AS h
    JOIN core.Partner AS p ON p.Id = h.PartnerId
    WHERE h.CompanyId IN (SELECT c.Id + 0 FROM core.Company AS c) AND h.PartnerId = @PartnerId AND h.Status = 2 AND (p.IsSupplier = 0 OR p.IsActive = 0) AND h.ValidFrom <= @Yesterday;
    SET @Touched += @@ROWCOUNT;

    UPDATE h
    SET Status = 1, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @ActorId
    FROM purch.SupplierPriceList AS h
    JOIN core.Partner AS p ON p.Id = h.PartnerId
    WHERE h.CompanyId IN (SELECT c.Id + 0 FROM core.Company AS c) AND h.PartnerId = @PartnerId AND h.Status = 2 AND (p.IsSupplier = 0 OR p.IsActive = 0) AND h.ValidFrom > @Yesterday;
    SET @Touched += @@ROWCOUNT;

    SELECT @Touched AS Deactivated;
END;
