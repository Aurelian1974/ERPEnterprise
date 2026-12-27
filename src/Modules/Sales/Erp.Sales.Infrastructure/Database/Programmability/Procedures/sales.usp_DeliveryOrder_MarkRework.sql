CREATE OR ALTER PROCEDURE sales.usp_DeliveryOrder_MarkRework
    @CompanyId int,
    @PickIds   core.BigIdList READONLY,
    @UserId    int
AS
BEGIN
    -- Marcheaza „de refacut” (NeedsRework) dispozitiile firmei cu alegerile date, ramase fara marfa (02.03, V4 3.1; RezervareNeacoperita, S5 5.1).
    -- Dispozitiile neatinse: cele deja marcate si cele care nu mai sunt la depozit. Intoarce identificatorii celor marcate acum.
    -- Cifrele (SP-29): dispozitia (Status) 3 lansata, 5 in pregatire, 6 pregatita.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    UPDATE o SET NeedsRework = 1, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    OUTPUT inserted.Id
    FROM sales.DeliveryOrder AS o
    WHERE o.CompanyId = @CompanyId AND o.[Status] IN (3, 5, 6) AND o.NeedsRework = 0
      AND EXISTS (SELECT 1 FROM sales.DeliveryOrderPick AS k JOIN sales.DeliveryOrderLine AS l ON l.Id = k.LineId
                  WHERE l.DeliveryOrderId = o.Id AND k.Id IN (SELECT Id FROM @PickIds));
END;
