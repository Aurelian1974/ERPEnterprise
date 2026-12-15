CREATE OR ALTER PROCEDURE purch.usp_SupplierItem_DeactivateForPartner
    @PartnerId int,
    @ActorId   int
AS
BEGIN
    -- SP-25, exceptie: unificare sau consumator de eveniment: lucreaza declarat pe toate firmele.
    -- Consumatorul PartenerModificat (02.04, A1 5.2): partenerul care nu mai e furnizor activ isi pierde randurile active de catalog;
    -- listele de preturi vin cu A1.3. Idempotent. Intoarce numarul de randuri dezactivate.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    UPDATE s
    SET IsActive = 0, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @ActorId
    FROM purch.SupplierItem AS s
    JOIN core.Partner AS p ON p.Id = s.PartnerId
    WHERE s.PartnerId = @PartnerId AND s.IsActive = 1 AND (p.IsSupplier = 0 OR p.IsActive = 0);

    SELECT @@ROWCOUNT AS Deactivated;
END;
