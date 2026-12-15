CREATE OR ALTER PROCEDURE sales.usp_Return_NoteState
    @CompanyId       int,
    @DeliveryNoteId  bigint,
    @ExcludeReturnId bigint = NULL
AS
BEGIN
    -- Ce s-a returnat deja de pe un aviz (02.03, V6 regula 3), fara returul dat si fara cele anulate: pe linie si pe lotul avizului. Returul neprimit
    -- inca tine cantitatea anuntata, cel primit pe cea primita.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT rl.DeliveryNoteLineId AS Id, SUM(CASE WHEN r.[Status] IN (1, 2) THEN rl.QtyAnnounced ELSE rl.QtyReceived END) AS ReturnedQtyBase
    FROM sales.CustomerReturnLine AS rl JOIN sales.CustomerReturn AS r ON r.Id = rl.ReturnId
    WHERE r.CompanyId = @CompanyId AND r.DeliveryNoteId = @DeliveryNoteId AND r.[Status] <> 9 AND (@ExcludeReturnId IS NULL OR r.Id <> @ExcludeReturnId)
      AND rl.DeliveryNoteLineId IS NOT NULL
    GROUP BY rl.DeliveryNoteLineId;

    SELECT t.DeliveryNoteLotId AS Id, SUM(t.QtyBase) AS ReturnedQtyBase
    FROM sales.CustomerReturnLot AS t JOIN sales.CustomerReturnLine AS rl ON rl.Id = t.LineId JOIN sales.CustomerReturn AS r ON r.Id = rl.ReturnId
    WHERE r.CompanyId = @CompanyId AND r.DeliveryNoteId = @DeliveryNoteId AND r.[Status] <> 9 AND (@ExcludeReturnId IS NULL OR r.Id <> @ExcludeReturnId)
      AND t.DeliveryNoteLotId IS NOT NULL
    GROUP BY t.DeliveryNoteLotId;
END;
