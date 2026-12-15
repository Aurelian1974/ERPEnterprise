CREATE OR ALTER PROCEDURE inv.usp_Reservation_Get
    @CompanyId int,
    @Id        bigint
AS
BEGIN
    -- Fisa rezervarii (02.05, S5 3.2; macheta s5-02): rezervarea, apoi jurnalul ei (cine, ce, de ce), cu rezervarea legata la preluare.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    EXEC inv.usp_Reservation_List @CompanyId = @CompanyId, @Id = @Id, @OpenOnly = 0;

    SELECT g.Id, g.CreatedAt, g.Action, g.QtyDelta, g.QtyReserved, g.QtyWaiting, g.QtyConsumed, g.Status, g.RelatedReservationId, g.SourceDocumentType,
        g.SourceDocumentId, g.Reason, u.DisplayName AS UserName
    FROM inv.ReservationLog AS g
    JOIN inv.Reservation AS r ON r.Id = g.ReservationId AND r.CompanyId = @CompanyId
    LEFT JOIN core.[User] AS u ON u.Id = g.CreatedBy
    WHERE g.ReservationId = @Id
    ORDER BY g.Id;
END;
